using System.Text.RegularExpressions;

namespace OpticalShop.Domain;

/// <summary>处方与下单数据校验。错误信息为中文，可直接展示给验光师。</summary>
public static partial class OrderValidator
{
    public const double MinSphere = -20.0;
    public const double MaxSphere = 20.0;
    public const double MaxCylinder = 20.0;
    public const double MaxPrism = 20.0;
    public const double MinTotalPd = 30.0;
    public const double MaxTotalPd = 90.0;
    public const double MinMonoPd = 15.0;
    public const double MaxMonoPd = 50.0;

    [GeneratedRegex(@"^[0-9+\-() ]{5,20}$")]
    private static partial Regex PhoneRegex();

    /// <summary>校验验光/几何相关字段（报价与下单都用）。返回错误列表；空列表表示通过。</summary>
    public static List<string> ValidateOptical(OrderRequest req)
    {
        var errors = new List<string>();
        var notation = req.ParsedNotation;

        if (req.Pd is null)
        {
            errors.Add("缺少瞳距数据");
            return errors;
        }

        if (req.Pd.TotalMm < MinTotalPd || req.Pd.TotalMm > MaxTotalPd)
            errors.Add($"总瞳距 {req.Pd.TotalMm:0.##}mm 超出合理范围（{MinTotalPd:0}–{MaxTotalPd:0}mm）");

        if (req.Pd.RightMm is { } pr && (pr < MinMonoPd || pr > MaxMonoPd))
            errors.Add($"右眼单眼瞳距 {pr:0.##}mm 超出合理范围（{MinMonoPd:0}–{MaxMonoPd:0}mm）");
        if (req.Pd.LeftMm is { } pl && (pl < MinMonoPd || pl > MaxMonoPd))
            errors.Add($"左眼单眼瞳距 {pl:0.##}mm 超出合理范围（{MinMonoPd:0}–{MaxMonoPd:0}mm）");

        if (req.Pd.RightMm is { } pr2 && req.Pd.LeftMm is { } pl2 &&
            Math.Abs((pr2 + pl2) - req.Pd.TotalMm) > 1.5)
            errors.Add($"单眼瞳距之和 {pr2 + pl2:0.##}mm 与总瞳距 {req.Pd.TotalMm:0.##}mm 相差超过 1.5mm，请核对");

        ValidateEye(errors, "右眼 OD", req.RightEye, notation);
        ValidateEye(errors, "左眼 OS", req.LeftEye, notation);

        if (string.IsNullOrWhiteSpace(req.FrameId))
            errors.Add("请选择镜框");

        return errors;
    }

    private static void ValidateEye(List<string> errors, string label, EyeRxInput? eye, CylNotation notation)
    {
        if (eye is null)
        {
            errors.Add($"缺少{label}验光数据");
            return;
        }

        if (eye.Sphere < MinSphere || eye.Sphere > MaxSphere)
            errors.Add($"{label}球镜 {eye.Sphere:0.##}D 超出范围（{MinSphere:0}..+{MaxSphere:0}D）");
        if (Math.Abs(eye.Cylinder) > MaxCylinder)
            errors.Add($"{label}柱镜 {eye.Cylinder:0.##}D 超出范围（|C|≤{MaxCylinder:0}D）");
        if (eye.Axis < 0 || eye.Axis > 180)
            errors.Add($"{label}轴位 {eye.Axis:0.##}° 必须在 0–180° 之间（0° 与 180° 等价）");
        if (eye.PrismDiopters < 0 || eye.PrismDiopters > MaxPrism)
            errors.Add($"{label}棱镜度 {eye.PrismDiopters:0.##}Δ 超出范围（0–{MaxPrism:0}Δ）");

        // 书写法符号一致性：负柱写法柱镜应为负（或 0），正柱写法应为正（或 0）。
        if (notation == CylNotation.Minus && eye.Cylinder > 0.001)
            errors.Add($"{label}当前是【负柱镜写法】，柱镜应填负值（如 -1.50）；若手边是正柱处方，请切换到正柱镜写法");
        if (notation == CylNotation.Plus && eye.Cylinder < -0.001)
            errors.Add($"{label}当前是【正柱镜写法】，柱镜应填正值（如 +1.50）；若手边是负柱处方，请切换到负柱镜写法");

        var baseDir = CylinderNotationMath.ParsePrismBase(eye.PrismBase);
        if (eye.PrismDiopters > 0.001 && baseDir == PrismBase.None)
            errors.Add($"{label}录入了棱镜度但未选择基底方向（BU/BD/BI/BO）");
    }

    /// <summary>下单前的完整校验：验光 + 顾客 + 门店 + 所选镜片/膜层确实可下单。</summary>
    public static List<string> ValidateOrder(CatalogData catalog, OrderRequest req, out QuoteResult? quote)
    {
        var errors = ValidateOptical(req);
        quote = QuoteService.Quote(catalog, req);
        errors.AddRange(quote.Errors.Where(e => !errors.Contains(e)));

        if (string.IsNullOrWhiteSpace(req.CustomerName))
            errors.Add("请填写顾客姓名（散客可填“散客”）");
        if (!string.IsNullOrWhiteSpace(req.CustomerPhone) && !PhoneRegex().IsMatch(req.CustomerPhone.Trim()))
            errors.Add("联系电话格式不正确（5–20 位数字，可含 + - 空格括号）");
        if (!string.IsNullOrWhiteSpace(req.StoreId) && catalog.FindStore(req.StoreId) is null)
            errors.Add($"门店不存在: {req.StoreId}");

        var frame = catalog.FindFrame(req.FrameId);
        if (!string.IsNullOrWhiteSpace(req.FrameId) && frame is null)
            errors.Add($"镜框不存在: {req.FrameId}");

        if (frame is not null)
        {
            if (string.IsNullOrWhiteSpace(req.LensId))
                errors.Add("请选择镜片");
            else
            {
                var lens = catalog.FindLens(req.LensId);
                if (lens is null)
                    errors.Add($"镜片规格不存在: {req.LensId}");
                else
                {
                    var match = quote.Matches.FirstOrDefault(m => m.Lens.Id == lens.Id);
                    if (match is null)
                        errors.Add($"镜片 {lens.Name} 不在可匹配列表中");
                    else if (!match.Orderable)
                        errors.Add($"镜片 {lens.Name} 当前不能下单：{string.Join("；", match.RejectReasons)}");
                }
            }

            var coating = catalog.FindCoating(req.CoatingId);
            if (coating is null)
                errors.Add($"膜层选项不存在: {req.CoatingId}");
        }
        else if (!string.IsNullOrWhiteSpace(req.FrameId))
        {
            // 镜框都不存在时，镜片/膜层的存在性仍单独校验，便于一次返回全部问题
            if (!string.IsNullOrWhiteSpace(req.LensId) && catalog.FindLens(req.LensId) is null)
                errors.Add($"镜片规格不存在: {req.LensId}");
            if (catalog.FindCoating(req.CoatingId) is null)
                errors.Add($"膜层选项不存在: {req.CoatingId}");
        }

        return errors.Distinct().ToList();
    }
}
