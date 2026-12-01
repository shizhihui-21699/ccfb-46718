using System.Globalization;

namespace OpticalShop.Domain;

/// <summary>
/// 规范球柱镜：统一采用【负柱镜写法】内部表示。
/// Cylinder 恒 ≤ 0；Axis 为规范轴位，落在 [0,180)，其中 0 与 180 是同一条水平子午线。
/// </summary>
public sealed record SpheroCyl(double Sphere, double Cylinder, double Axis)
{
    /// <summary>轴位方向（柱镜轴）上的主子午面度数 = S。</summary>
    public double PowerOnAxisMeridian => Sphere;

    /// <summary>与轴位垂直的主子午面度数 = S + C（负柱下为更负的那条）。</summary>
    public double PowerOnPowerMeridian => Sphere + Cylinder;
}

/// <summary>轴位工具：轴位以 180° 为周期，0° 与 180° 完全等价（都是水平子午线）。</summary>
public static class AxisMath
{
    /// <summary>把任意角度规范化到 [0,180)。180 → 0，-90 → 90，190 → 10。</summary>
    public static double Normalize(double degrees)
    {
        var m = degrees % 180.0;
        if (m < 0) m += 180.0;
        return m;
    }

    /// <summary>行业书写习惯的轴位显示值：规范值 0 显示为 180（水平轴），其余原样。</summary>
    public static double Display(double canonicalAxis)
        => Normalize(canonicalAxis) == 0.0 ? 180.0 : Normalize(canonicalAxis);

    /// <summary>
    /// 轴位在 180° 圆环上的最短夹角（度）。
    /// 例如 179 与 1 相差 2°（跨过 0/180 接缝），而不是 178°。
    /// </summary>
    public static double CircularDistance(double a, double b)
    {
        var d = Math.Abs(Normalize(a) - Normalize(b));
        return Math.Min(d, 180.0 - d);
    }

    /// <summary>格式化轴位：整数度不带小数，非整数保留两位。</summary>
    public static string Format(double axisDisplayValue)
    {
        var a = Math.Round(axisDisplayValue, 2, MidpointRounding.AwayFromZero);
        return a == Math.Floor(a)
            ? ((int)a).ToString(CultureInfo.InvariantCulture)
            : a.ToString("0.##", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// 正负柱镜写法互换（核心等价逻辑）。
///
/// 设负柱写法为 (S, C, A)，其中 C ≤ 0；换成正柱写法：
///   S⁺ = S + C
///   C⁺ = −C        （&gt; 0）
///   A⁺ = (A + 90) mod 180
/// 反向（正柱 → 负柱）：
///   S⁻ = S⁺ + C⁺
///   C⁻ = −C⁺
///   A⁻ = (A⁺ − 90) mod 180
///
/// 轴位按 180° 取模，因此 A=180(≡0) 时 +90 得 90；A=179 时 +90 得 89；
/// A=1 时 +90 得 91，0/180 接缝两侧不会错位。
/// </summary>
public static class CylinderNotationMath
{
    public const double Tolerance = 1e-6;

    /// <summary>把验光师录入的任意一种写法转换为规范负柱镜表示。</summary>
    public static SpheroCyl ToCanonical(double sphere, double cylinder, double axis, CylNotation notation)
    {
        var s = Round2(sphere);
        var c = Round2(cylinder);
        var a = AxisMath.Normalize(axis);

        if (notation == CylNotation.Minus)
        {
            // 负柱写法原样即规范形式（调用方应保证 C ≤ 0）。
            return new SpheroCyl(s, c, a);
        }

        // 正柱 → 负柱：S⁻ = S⁺ + C⁺；C⁻ = −C⁺；A⁻ = A⁺ − 90。
        return new SpheroCyl(
            Round2(s + c),
            Round2(-c),
            AxisMath.Normalize(a - 90.0));
    }

    /// <summary>规范负柱镜 → 正柱镜写法（数值与轴位均为正柱形式）。</summary>
    public static SpheroCyl ToPlus(SpheroCyl minus)
        => new(
            Round2(minus.Sphere + minus.Cylinder),
            Round2(-minus.Cylinder),
            AxisMath.Normalize(minus.Axis + 90.0));

    /// <summary>规范负柱镜 → 用于单据显示的负柱写法（轴位 0 显示为 180）。</summary>
    public static SpheroCyl ToMinusDisplay(SpheroCyl canonicalMinus)
        => canonicalMinus with { Axis = AxisMath.Display(canonicalMinus.Axis) };

    /// <summary>
    /// 校验两种【写法】描述的镜片是否完全等价：各自规范化为负柱后，
    /// 球镜、柱镜数值一致，轴位在 180° 圆环上重合。
    /// </summary>
    public static bool AreEquivalentWritten(
        double sphereA, double cylinderA, double axisA, CylNotation notationA,
        double sphereB, double cylinderB, double axisB, CylNotation notationB,
        double tol = 1e-6)
    {
        var ca = ToCanonical(sphereA, cylinderA, axisA, notationA);
        var cb = ToCanonical(sphereB, cylinderB, axisB, notationB);
        return Math.Abs(ca.Sphere - cb.Sphere) <= tol
            && Math.Abs(ca.Cylinder - cb.Cylinder) <= tol
            && AxisMath.CircularDistance(ca.Axis, cb.Axis) <= tol;
    }

    /// <summary>
    /// 子午线功率预言机：球柱镜在角度 θ（相对水平 180° 子午线的角度）方向上的屈光力。
    /// P(θ) = S + C·sin²(θ − A)。两种写法若等价，任意 θ 的功率必须相同。
    /// 供测试与前端自检做独立于换算公式的交叉验证。
    /// </summary>
    public static double PowerAtMeridian(SpheroCyl p, double thetaDegrees)
    {
        var rad = (thetaDegrees - p.Axis) * Math.PI / 180.0;
        return p.Sphere + p.Cylinder * Math.Sin(rad) * Math.Sin(rad);
    }

    /// <summary>逐度（0..179）比较两个规范处方的子午线功率，返回最大绝对差（D）。</summary>
    public static double MaxMeridianPowerDifference(SpheroCyl a, SpheroCyl b)
    {
        var max = 0.0;
        for (var theta = 0; theta < 180; theta++)
        {
            var d = Math.Abs(PowerAtMeridian(a, theta) - PowerAtMeridian(b, theta));
            if (d > max) max = d;
        }
        return max;
    }

    /// <summary>格式化为验光单风格字符串，例如 "-3.00 / -1.50 × 10" 或 "-4.50 / +1.50 × 100"。</summary>
    public static string Format(SpheroCyl rx, CylNotation notation)
    {
        if (notation == CylNotation.Plus)
        {
            var plus = ToPlus(rx);
            return $"{FormatSigned(plus.Sphere)} / {FormatSigned(plus.Cylinder)} × {AxisMath.Format(AxisMath.Display(plus.Axis))}";
        }

        var minus = ToMinusDisplay(rx);
        return $"{FormatSigned(minus.Sphere)} / {FormatSigned(minus.Cylinder)} × {AxisMath.Format(minus.Axis)}";
    }

    /// <summary>带符号、两位小数的度数格式：-3.00 / +1.50 / 0.00。</summary>
    public static string FormatSigned(double diopters)
    {
        var v = Round2(diopters);
        if (Math.Abs(v) < 0.0005) return "0.00";
        return (v > 0 ? "+" : "-") + Math.Abs(v).ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>柱镜度数大小（绝对值）的两位小数格式，如 1.50。</summary>
    public static string FormatMagnitude(double diopters)
        => Math.Abs(Round2(diopters)).ToString("0.00", CultureInfo.InvariantCulture);

    public static double Round2(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static PrismBase ParsePrismBase(string? text) => text?.Trim() switch
    {
        "Up" or "BU" or "上" => PrismBase.Up,
        "Down" or "BD" or "下" => PrismBase.Down,
        "In" or "BI" or "内" => PrismBase.In,
        "Out" or "BO" or "外" => PrismBase.Out,
        _ => PrismBase.None
    };

    public static string PrismBaseCode(PrismBase b) => b switch
    {
        PrismBase.Up => "BU",
        PrismBase.Down => "BD",
        PrismBase.In => "BI",
        PrismBase.Out => "BO",
        _ => "—"
    };

    public static string PrismBaseChinese(PrismBase b) => b switch
    {
        PrismBase.Up => "基底朝上",
        PrismBase.Down => "基底朝下",
        PrismBase.In => "基底朝内",
        PrismBase.Out => "基底朝外",
        _ => "无"
    };
}
