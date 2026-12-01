using System.Text.Json.Serialization;
using Microsoft.Extensions.FileProviders;
using OpticalShop.Api;
using OpticalShop.Domain;

var builder = WebApplication.CreateBuilder(args);

// API 输出枚举一律用 camelCase 字符串（stock/custom、minus/plus、od/os 等），便于原生 JS 直接判断
builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
});

// 规格表：优先内容目录/Data，其次输出目录/Data（csproj 已配置复制），最后回退源码树。
var catalogPath = CatalogLoader.ResolveCatalogPath(contentRoot: builder.Environment.ContentRootPath);
var catalog = CatalogLoader.Load(catalogPath);
builder.Services.AddSingleton(catalog);
builder.Services.AddSingleton<JsonOrderStore>();

var app = builder.Build();

// 前端静态资源目录解析（兼容 dotnet run 与直接运行 bin 下 DLL 两种方式）。
var webRoot = ResolveWebRoot(builder.Environment.ContentRootPath);
if (webRoot is not null)
{
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = new PhysicalFileProvider(webRoot) });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(webRoot) });
}

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    service = "optical-ordering",
    time = DateTime.Now,
    catalogPath
}));

// 规格表：门店 / 膜层 / 镜框 / 镜片
app.MapGet("/api/catalog", (CatalogData c) => Results.Ok(new
{
    stores = c.Stores,
    coatings = c.Coatings,
    frames = c.Frames,
    lenses = c.Lenses,
    maxStockBlankDiameter = c.MaxStockBlankDiameter
}));

// 柱镜写法互换：输入一种写法，返回规范负柱表示与两种写法文本、等价性校验
app.MapPost("/api/convert", (ConvertRequest req) =>
{
    if (req is null) return Results.BadRequest(new { errors = new[] { "请求体为空" } });
    var notation = ParseNotation(req.Notation);
    if (req.Axis < 0 || req.Axis > 180)
        return Results.BadRequest(new { errors = new[] { $"轴位 {req.Axis} 必须在 0–180° 之间" } });

    var canonical = CylinderNotationMath.ToCanonical(req.Sphere, req.Cylinder, req.Axis, notation);
    var plus = CylinderNotationMath.ToPlus(canonical);
    var roundTrip = CylinderNotationMath.ToCanonical(
        plus.Sphere, plus.Cylinder, plus.Axis, CylNotation.Plus);
    var meridianDiff = CylinderNotationMath.MaxMeridianPowerDifference(canonical, roundTrip);

    return Results.Ok(new
    {
        input = new { req.Sphere, req.Cylinder, req.Axis, notation = notation.ToString().ToLowerInvariant() },
        canonicalMinus = new
        {
            sphere = canonical.Sphere,
            cylinder = canonical.Cylinder,
            axisCanonical = AxisMath.Normalize(canonical.Axis),
            axisDisplay = AxisMath.Display(canonical.Axis)
        },
        minusNotation = CylinderNotationMath.Format(canonical, CylNotation.Minus),
        plusNotation = CylinderNotationMath.Format(canonical, CylNotation.Plus),
        roundTripMeridianMaxDiffD = Math.Round(meridianDiff, 10),
        equivalent = meridianDiff < 1e-6
    });
});

// 报价：几何计算 + 全部镜片匹配（前端下单页实时调用）
app.MapPost("/api/quote", (OrderRequest req, CatalogData catalog) =>
{
    if (req is null) return Results.BadRequest(new { errors = new[] { "请求体为空" } });
    var quote = QuoteService.Quote(catalog, req);
    return Results.Ok(quote);
});

// 下单：服务端完整校验 + 重新匹配 + 重新计价 + 原子取号持久化（支持幂等键）
app.MapPost("/api/orders", (OrderRequest req, CatalogData catalog, JsonOrderStore store) =>
{
    if (req is null) return Results.BadRequest(new { errors = new[] { "请求体为空" } });

    var errors = OrderValidator.ValidateOrder(catalog, req, out var quote);
    if (errors.Count > 0)
        return Results.BadRequest(new { errors });

    // Id 先传空，由存储层在锁内分配当日序号并赋号
    var template = OrderFactory.Create(catalog, req, quote!, string.Empty);
    var saved = store.AddWithDailySequence(DateTime.Now, template);
    return Results.Created($"/api/orders/{saved.Id}", saved);
});

// 订单查询
app.MapGet("/api/orders", (JsonOrderStore store) => Results.Ok(store.All()));
app.MapGet("/api/orders/{id}", (string id, JsonOrderStore store) =>
    store.Find(id) is { } order ? Results.Ok(order) : Results.NotFound(new { errors = new[] { $"订单不存在: {id}" } }));

app.Run();

static CylNotation ParseNotation(string? text) => text?.Trim().ToLowerInvariant() switch
{
    "plus" or "positive" or "正" => CylNotation.Plus,
    _ => CylNotation.Minus
};

static string? ResolveWebRoot(string contentRoot)
{
    var candidates = new List<string?>
    {
        Path.Combine(contentRoot, "wwwroot"),
        Path.Combine(AppContext.BaseDirectory, "wwwroot")
    };

    var dir = AppContext.BaseDirectory;
    for (var i = 0; i < 8 && dir is not null; i++)
    {
        candidates.Add(Path.Combine(dir, "src", "OpticalShop.Api", "wwwroot"));
        candidates.Add(Path.Combine(dir, "wwwroot"));
        dir = Directory.GetParent(dir)?.FullName;
    }

    return candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && Directory.Exists(c));
}

/// <summary>/api/convert 请求体。</summary>
public sealed record ConvertRequest(double Sphere, double Cylinder, double Axis, string? Notation);
