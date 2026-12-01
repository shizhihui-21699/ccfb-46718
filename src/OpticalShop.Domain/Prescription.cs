namespace OpticalShop.Domain;

/// <summary>眼别：OD = 右眼（oculus dexter），OS = 左眼（oculus sinister）。</summary>
public enum EyeSide
{
    OD = 0,
    OS = 1
}

/// <summary>
/// 柱镜书写法。
/// Minus = 负柱镜写法（国内验光单最常见）：球镜 S / 负柱 C × 轴位 A，例如 -3.00 / -1.50 × 10。
/// Plus  = 正柱镜写法：球镜 S' / 正柱 C' × 轴位 A'，例如 -4.50 / +1.50 × 100。
/// 两种写法描述的是同一块镜片，必须严格等价。
/// </summary>
public enum CylNotation
{
    Minus = 0,
    Plus = 1
}

/// <summary>棱镜基底方向（棱镜度 Prism Diopter，Δ）。</summary>
public enum PrismBase
{
    None = 0,
    Up = 1,    // 基底朝上 BU
    Down = 2,  // 基底朝下 BD
    In = 3,    // 基底朝内 BI（朝向鼻梁）
    Out = 4    // 基底朝外 BO（朝向太阳穴）
}

/// <summary>镜片类别：Stock = 库存片（成品/库存毛坯规格），Custom = 定制片（车房按处方定制）。</summary>
public enum LensCategory
{
    Stock = 0,
    Custom = 1
}

/// <summary>
/// 一只眼的原始验光录入（原样保留验光师选择的书写法与录入数值）。
/// 柱镜 Cylinder 为带符号数值：Minus 写法下应 ≤ 0，Plus 写法下应 ≥ 0。
/// </summary>
public sealed record EyeRxInput(
    string Eye,
    double Sphere,
    double Cylinder,
    double Axis,
    double PrismDiopters = 0,
    string PrismBase = "None",
    double? FittingHeightMm = null);

/// <summary>瞳距与瞳高录入。总瞳距必填；单眼瞳距可选，缺省时按 Total/2 对称分配。</summary>
public sealed record PdInput(
    double TotalMm,
    double? RightMm = null,
    double? LeftMm = null,
    double? RightFittingHeightMm = null,
    double? LeftFittingHeightMm = null);

/// <summary>下单请求（报价与下单共用；报价时 LensId/CoatingId 可空）。</summary>
public sealed record OrderRequest(
    string? CustomerName,
    string? CustomerPhone,
    string? StoreId,
    string? Optometrist,
    /// <summary>双眼当前录入采用的柱镜写法："minus"（负柱镜）或 "plus"（正柱镜）。</summary>
    string? Notation,
    PdInput Pd,
    EyeRxInput RightEye,
    EyeRxInput LeftEye,
    string FrameId,
    string? LensId = null,
    string? CoatingId = null,
    string? Remark = null,
    /// <summary>客户端幂等键（同一下单意图的重试保持不变）。</summary>
    string? IdempotencyKey = null)
{
    public CylNotation ParsedNotation => Notation?.Trim().ToLowerInvariant() switch
    {
        "plus" or "positive" or "正" => CylNotation.Plus,
        _ => CylNotation.Minus
    };
}
