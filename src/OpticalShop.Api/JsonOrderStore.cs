using System.Text.Json;
using OpticalShop.Domain;

namespace OpticalShop.Api;

/// <summary>
/// 极简订单存储：JSON 文件持久化（连锁门店演示用；生产可替换为数据库实现）。
/// 所有读改写都在同一把锁内完成；写入采用“临时文件 + 原子替换”，避免半截文件。
/// 可用环境变量 OPTICAL_DATA_DIR 覆盖数据目录。
/// </summary>
public sealed class JsonOrderStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _path;
    private List<OrderRecord> _orders;

    public JsonOrderStore()
    {
        var dir = Environment.GetEnvironmentVariable("OPTICAL_DATA_DIR");
        if (string.IsNullOrWhiteSpace(dir))
            dir = Path.Combine(AppContext.BaseDirectory, "App_Data");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "orders.json");
        _orders = Load();
    }

    public IReadOnlyList<OrderRecord> All()
    {
        lock (_gate)
        {
            return _orders.OrderByDescending(o => o.CreatedAt).ToList();
        }
    }

    public OrderRecord? Find(string id)
    {
        lock (_gate)
        {
            return _orders.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 在同一把锁内完成：幂等键去重 → 计算当日序号 → 分配订单号 → 插入 → 原子落盘。
    /// 并发下单时每个订单拿到唯一且连续的当日序号，不会再出现同号后缀。
    /// 若模板携带已存在的 IdempotencyKey，直接返回首单（重复提交幂等）。
    /// </summary>
    public OrderRecord AddWithDailySequence(DateTime now, OrderRecord template)
    {
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(template.IdempotencyKey))
            {
                var key = template.IdempotencyKey.Trim();
                var existing = _orders.FirstOrDefault(o =>
                    !string.IsNullOrWhiteSpace(o.IdempotencyKey) &&
                    string.Equals(o.IdempotencyKey!.Trim(), key, StringComparison.Ordinal));
                if (existing is not null) return existing;
            }

            var prefix = $"OPT{now:yyyyMMdd}-";
            var seq = NextSequenceOfDayLocked(prefix) + 1;
            var id = OrderFactory.NewOrderId(now, seq);

            var record = template with { Id = id };
            _orders.Add(record);
            Save();
            return record;
        }
    }

    /// <summary>下一个当日序号（用于订单号）；调用方必须持有 _gate。</summary>
    private int NextSequenceOfDayLocked(string prefix)
    {
        return _orders
            .Where(o => o.Id.StartsWith(prefix, StringComparison.Ordinal))
            .Select(o =>
            {
                var tail = o.Id[prefix.Length..];
                var dash = tail.IndexOf('-');
                if (dash >= 0) tail = tail[..dash];
                return int.TryParse(tail, out var n) ? n : 0;
            })
            .DefaultIfEmpty(0)
            .Max();
    }

    private List<OrderRecord> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new List<OrderRecord>();
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<List<OrderRecord>>(json, JsonOptions) ?? new List<OrderRecord>();
        }
        catch
        {
            // 文件损坏时备份现场，从空列表启动（避免反复解析同一坏文件）；
            // 生产环境应在此告警并进入只读/人工修复状态。
            try { File.Copy(_path, _path + ".corrupt-" + DateTime.Now.Ticks, overwrite: true); } catch { /* ignore */ }
            return new List<OrderRecord>();
        }
    }

    /// <summary>先写同目录临时文件再原子替换，保证 orders.json 不会出现截断写。</summary>
    private void Save()
    {
        var json = JsonSerializer.Serialize(_orders, JsonOptions);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _path, overwrite: true);
    }
}
