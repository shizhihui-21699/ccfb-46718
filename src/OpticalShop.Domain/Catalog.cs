using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpticalShop.Domain;

/// <summary>门店（连锁）。</summary>
public sealed record StoreInfo(string Id, string Name, string Address, string Phone);

/// <summary>膜层选项（按副加价）。</summary>
public sealed record CoatingOption(
    string Id,
    string Name,
    decimal ExtraPricePerPair,
    string Description);

/// <summary>
/// 镜片规格表（本店自拟）。
/// BlankDiameterMm     该规格镜片可用毛坯直径（mm）——决定能否覆盖移心后的所需毛坯。
/// PowerMinD/MaxD      支持的主子午面度数范围（D，负柱规范下 S 与 S+C 都必须落在此区间）。
/// CylinderMaxAbsD     支持的最大柱镜绝对值（D）。
/// PrismMaxD           支持的最大棱镜度（Δ/眼）；库存片通常为 0（棱镜须车房定制）。
/// PricePerPair        每副（双眼两片）价格，人民币元。
/// StockQty            库存数量（副）；定制片为 0，按单生产。
/// LeadTimeDays        交付周期（天），库存片为 0（当日/次日取）。
/// </summary>
public sealed record LensSpec(
    string Id,
    string Name,
    string Brand,
    LensCategory Category,
    double Index,
    string Material,
    string Design,
    double BlankDiameterMm,
    double PowerMinD,
    double PowerMaxD,
    double CylinderMaxAbsD,
    double PrismMaxD,
    decimal PricePerPair,
    int StockQty,
    int LeadTimeDays,
    string? Note = null);

/// <summary>目录根：门店 + 膜层 + 镜框 + 镜片规格表。</summary>
public sealed record CatalogData(
    IReadOnlyList<StoreInfo> Stores,
    IReadOnlyList<CoatingOption> Coatings,
    IReadOnlyList<FrameSpec> Frames,
    IReadOnlyList<LensSpec> Lenses)
{
    public FrameSpec? FindFrame(string id) => Frames.FirstOrDefault(f => f.Id == id);
    public LensSpec? FindLens(string id) => Lenses.FirstOrDefault(l => l.Id == id);
    public CoatingOption? FindCoating(string? id) =>
        string.IsNullOrEmpty(id) ? Coatings.FirstOrDefault(c => c.Id == "C-STD") : Coatings.FirstOrDefault(c => c.Id == id);
    public StoreInfo? FindStore(string? id) => Stores.FirstOrDefault(s => s.Id == id);

    /// <summary>全部库存片规格中的最大毛坯直径（mm）——超过它即判定必须转定制片。</summary>
    public double MaxStockBlankDiameter =>
        Lenses.Where(l => l.Category == LensCategory.Stock).Select(l => l.BlankDiameterMm).DefaultIfEmpty(0).Max();
}

/// <summary>从 catalog.json 加载规格表（System.Text.Json，camelCase 不敏感）。</summary>
public static class CatalogLoader
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    static CatalogLoader()
    {
        // catalog.json 中类别以枚举名书写（"Stock"/"Custom"）
        JsonOptions.Converters.Add(new JsonStringEnumConverter());
    }

    public static CatalogData Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"镜片/镜框规格表不存在: {path}");
        var json = File.ReadAllText(path);
        var catalog = JsonSerializer.Deserialize<CatalogData>(json, JsonOptions)
            ?? throw new InvalidDataException($"规格表反序列化为空: {path}");
        Validate(catalog);
        return catalog;
    }

    /// <summary>按常见位置查找 catalog.json：显式路径 → 内容目录/Data → 程序目录/Data → 仓库源码树。</summary>
    public static string ResolveCatalogPath(string? explicitPath = null, string? contentRoot = null)
    {
        var candidates = new List<string?>
        {
            explicitPath,
            contentRoot is null ? null : Path.Combine(contentRoot, "Data", "catalog.json"),
            Path.Combine(AppContext.BaseDirectory, "Data", "catalog.json")
        };

        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && dir is not null; i++)
        {
            candidates.Add(Path.Combine(dir, "src", "OpticalShop.Api", "Data", "catalog.json"));
            candidates.Add(Path.Combine(dir, "Data", "catalog.json"));
            dir = Directory.GetParent(dir)?.FullName;
        }

        foreach (var c in candidates)
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c!;

        throw new FileNotFoundException(
            "找不到 Data/catalog.json。已尝试: " + string.Join("; ", candidates.Where(c => !string.IsNullOrWhiteSpace(c))));
    }

    private static void Validate(CatalogData c)
    {
        if (c.Frames.Count == 0) throw new InvalidDataException("规格表中没有镜框数据");
        if (c.Lenses.Count == 0) throw new InvalidDataException("规格表中没有镜片数据");
        foreach (var l in c.Lenses)
        {
            if (l.BlankDiameterMm <= 0) throw new InvalidDataException($"镜片 {l.Id} 毛坯直径非法");
            if (l.PowerMinD >= l.PowerMaxD) throw new InvalidDataException($"镜片 {l.Id} 度数范围非法");
            if (l.CylinderMaxAbsD < 0 || l.PrismMaxD < 0) throw new InvalidDataException($"镜片 {l.Id} 柱镜/棱镜上限非法");
        }
    }
}
