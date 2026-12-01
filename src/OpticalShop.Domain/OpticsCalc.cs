namespace OpticalShop.Domain;

/// <summary>
/// 镜框规格（单位 mm）。规格表由本店自拟（见 Data/catalog.json）。
/// A    = 镜圈水平宽度（方框尺寸，如 52）
/// Bridge = 鼻梁宽度 DBL（如 18）
/// B    = 镜圈垂直高度
/// Ed   = 有效直径 Effective Diameter：镜圈形状上最远两点间的最大直径（毛坯计算基准）
/// </summary>
public sealed record FrameSpec(
    string Id,
    string Brand,
    string Model,
    string Shape,
    double A,
    double Bridge,
    double B,
    double Ed,
    decimal Price,
    string Color,
    string? Note = null);

/// <summary>单眼的移心与毛坯计算结果。</summary>
public sealed record EyeGeometry(
    string Eye,
    double MonocularPdMm,
    double? FittingHeightMm,
    /// <summary>镜圈几何中心到鼻梁中线的距离 = (A + DBL) / 2。</summary>
    double FrameCenterHalfDistanceMm,
    /// <summary>水平移心量 eH = (A+DBL)/2 − 单眼瞳距；正值=光心相对镜圈中心向鼻侧移。</summary>
    double HorizontalDecentrationMm,
    /// <summary>垂直移心量 eV = 瞳高(自镜圈下缘) − B/2；正值=光心在镜圈中心上方。未录瞳高为 0。</summary>
    double VerticalDecentrationMm,
    /// <summary>移心矢量模长 sqrt(eH² + eV²)。</summary>
    double DecentrationMagnitudeMm,
    /// <summary>所需毛坯直径 = ED + 2 × 移心矢量模长（本店采用的 ED 移心公式，无瞳高时退化为经典 ED+2|eH|）。</summary>
    double RequiredBlankDiameterMm);

/// <summary>
/// 配镜几何计算。
///
/// 链条：镜框尺寸 A/DBL/B/ED + 瞳距(+瞳高)
///   → 镜架几何中心距 FCD = A + DBL
///   → 单眼水平移心 eH = FCD/2 − 单眼瞳距
///   → 垂直移心 eV = 瞳高 − B/2
///   → 所需毛坯直径 D_req = ED + 2·sqrt(eH² + eV²)
/// 与镜片规格表中的 BlankDiameterMm 比较：D_req 超过某规格毛坯直径则该库存片不可用；
/// 超过全部库存片最大毛坯规格即必须转定制片。
/// </summary>
public static class OpticsCalc
{
    /// <summary>镜架几何中心距（两镜圈几何中心间距）= A + DBL。</summary>
    public static double FrameCenterDistance(FrameSpec f) => f.A + f.Bridge;

    /// <summary>由总瞳距推导缺省单眼瞳距（对称分配）。</summary>
    public static double DefaultMonocularPd(double totalPd) => totalPd / 2.0;

    public static EyeGeometry ComputeEye(string eye, FrameSpec frame, double monocularPd, double? fittingHeight)
    {
        var fch = (frame.A + frame.Bridge) / 2.0;
        var eH = fch - monocularPd;
        var eV = fittingHeight is null ? 0.0 : fittingHeight.Value - frame.B / 2.0;
        var mag = Math.Sqrt((eH * eH) + (eV * eV));
        var required = frame.Ed + 2.0 * mag;

        return new EyeGeometry(
            eye,
            Math.Round(monocularPd, 2),
            fittingHeight,
            Math.Round(fch, 2),
            Math.Round(eH, 2),
            Math.Round(eV, 2),
            Math.Round(mag, 2),
            Math.Round(required, 2));
    }

    /// <summary>计算双眼几何；单眼瞳距缺省时按总瞳距对半分。</summary>
    public static IReadOnlyList<EyeGeometry> ComputeBoth(PdInput pd, FrameSpec frame)
    {
        var pdR = pd.RightMm ?? DefaultMonocularPd(pd.TotalMm);
        var pdL = pd.LeftMm ?? DefaultMonocularPd(pd.TotalMm);
        return new[]
        {
            ComputeEye("OD", frame, pdR, pd.RightFittingHeightMm),
            ComputeEye("OS", frame, pdL, pd.LeftFittingHeightMm)
        };
    }

    /// <summary>把毫米数向上取到 0.1mm，用于向顾客/工单展示“至少需要”的毛坯规格。</summary>
    public static double CeilToTenth(double mm) => Math.Ceiling(mm * 10.0 - 1e-9) / 10.0;
}
