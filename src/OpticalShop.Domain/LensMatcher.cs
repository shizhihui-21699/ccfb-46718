namespace OpticalShop.Domain;

/// <summary>一只眼规范化后的处方 + 几何结果，供报价与订单快照使用。</summary>
public sealed record CanonicalEye(
    string Eye,
    EyeRxInput Input,
    SpheroCyl CanonicalMinus,
    string MinusText,
    string PlusText,
    PrismBase PrismBase,
    EyeGeometry Geometry);

/// <summary>单个镜片规格对本单的匹配结果。</summary>
public sealed record LensMatch(
    LensSpec Lens,
    bool Orderable,
    IReadOnlyList<string> RejectReasons,
    bool BlankFitsRight,
    bool BlankFitsLeft,
    bool PowerFitsRight,
    bool PowerFitsLeft,
    bool CylinderFits,
    bool PrismFits,
    bool StockAvailable)
{
    /// <summary>用于列表排序：可下单优先；库存片优先于定制片；同组按价格升序。</summary>
    public int SortGroup => !Orderable ? 2 : Lens.Category == LensCategory.Stock ? 0 : 1;
}

/// <summary>报价结果：几何需求、路由建议、全部镜片的匹配明细。</summary>
public sealed record QuoteResult(
    bool OpticalValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    CylNotation Notation,
    FrameSpec? Frame,
    IReadOnlyList<CanonicalEye> Eyes,
    IReadOnlyList<EyeGeometry> Geometry,
    double RequiredBlankMax,
    double MaxStockBlank,
    /// <summary>"stock" = 有可下单库存片；"custom" = 必须走定制片（或至少定制片更覆盖）。</summary>
    string Routing,
    string RoutingMessage,
    IReadOnlyList<LensMatch> Matches);

/// <summary>报价/匹配服务：把处方 + 镜框 + 规格表转成“能下单的镜片”列表。</summary>
public static class QuoteService
{
    private const double Eps = 1e-9;

    public static QuoteResult Quote(CatalogData catalog, OrderRequest req)
    {
        var errors = OrderValidator.ValidateOptical(req);
        var warnings = BuildPdWarnings(req);
        var notation = req.ParsedNotation;
        var frame = catalog.FindFrame(req.FrameId);
        if (frame is null && !string.IsNullOrWhiteSpace(req.FrameId))
            errors.Add($"镜框不存在: {req.FrameId}");

        var eyes = new List<CanonicalEye>();
        var geometry = new List<EyeGeometry>();
        var requiredMax = 0.0;

        if (frame is not null && req.Pd is not null)
        {
            geometry = OpticsCalc.ComputeBoth(req.Pd, frame).ToList();
            requiredMax = Math.Max(geometry[0].RequiredBlankDiameterMm, geometry[1].RequiredBlankDiameterMm);

            eyes.Add(BuildEye("OD", req.RightEye, notation, geometry[0]));
            eyes.Add(BuildEye("OS", req.LeftEye, notation, geometry[1]));
        }

        List<LensMatch> matches;
        if (frame is null || eyes.Count != 2)
        {
            matches = new List<LensMatch>();
        }
        else
        {
            matches = catalog.Lenses
                .Select(l => MatchLens(l, eyes[0], eyes[1]))
                .OrderBy(m => m.SortGroup)
                .ThenBy(m => m.Lens.PricePerPair)
                .ThenBy(m => m.Lens.Id)
                .ToList();
        }

        var maxStockBlank = catalog.MaxStockBlankDiameter;
        var stockOrderable = matches.Any(m => m.Lens.Category == LensCategory.Stock && m.Orderable);
        var routing = stockOrderable ? "stock" : "custom";
        var routingMessage = BuildRoutingMessage(requiredMax, maxStockBlank, matches, frame is not null);

        return new QuoteResult(
            OpticalValid: errors.Count == 0,
            Errors: errors,
            Warnings: warnings,
            Notation: notation,
            Frame: frame,
            Eyes: eyes,
            Geometry: geometry,
            RequiredBlankMax: Math.Round(requiredMax, 2),
            MaxStockBlank: maxStockBlank,
            Routing: routing,
            RoutingMessage: routingMessage,
            Matches: matches);
    }

    private static CanonicalEye BuildEye(string eye, EyeRxInput? input, CylNotation notation, EyeGeometry geometry)
    {
        var rx = input ?? new EyeRxInput(eye, 0, 0, 0);
        var canonical = CylinderNotationMath.ToCanonical(rx.Sphere, rx.Cylinder, rx.Axis, notation);
        var baseDir = CylinderNotationMath.ParsePrismBase(rx.PrismBase);
        return new CanonicalEye(
            eye,
            rx,
            canonical,
            CylinderNotationMath.Format(canonical, CylNotation.Minus),
            CylinderNotationMath.Format(canonical, CylNotation.Plus),
            baseDir,
            geometry);
    }

    private static List<string> BuildPdWarnings(OrderRequest req)
    {
        var w = new List<string>();
        if (req.Pd is null) return w;
        if (req.Pd.RightMm is null || req.Pd.LeftMm is null)
            w.Add("未录入单眼瞳距，已按总瞳距对半分配（左右各 " +
                  $"{OpticsCalc.DefaultMonocularPd(req.Pd.TotalMm):0.##}mm）计算移心");
        if (req.RightEye?.FittingHeightMm is null || req.LeftEye?.FittingHeightMm is null)
            w.Add("未录入瞳高，垂直移心按 0（瞳孔位于镜圈垂直中心）计算；配渐进片建议录入瞳高");
        return w;
    }

    private static string BuildRoutingMessage(double requiredMax, double maxStockBlank, IReadOnlyList<LensMatch> matches, bool hasFrame)
    {
        if (!hasFrame) return "请先选择镜框";
        var blankOverflow = requiredMax > maxStockBlank + 1e-6;
        var stockBlankBlocked = matches
            .Where(m => m.Lens.Category == LensCategory.Stock)
            .All(m => !m.BlankFitsRight || !m.BlankFitsLeft);

        if (blankOverflow || stockBlankBlocked)
            return $"双眼所需毛坯直径最大 {requiredMax:0.00}mm，超过库存片最大毛坯规格 Ø{maxStockBlank:0.##}mm" +
                   (blankOverflow ? "，按规则转定制片" : "（现有库存片毛坯均不满足），需转定制片");

        var stockBlockedByPower = matches
            .Where(m => m.Lens.Category == LensCategory.Stock)
            .Any(m => !m.Orderable && (m.PowerFitsRight == false || m.PowerFitsLeft == false ||
                                       !m.CylinderFits || !m.PrismFits));
        if (!matches.Any(m => m.Lens.Category == LensCategory.Stock && m.Orderable))
            return "毛坯尺寸虽在库存范围内，但处方度数/柱镜/棱镜超出库存片规格，需转定制片";

        if (stockBlockedByPower)
            return $"所需毛坯 {requiredMax:0.00}mm 在库存片 Ø{maxStockBlank:0.##}mm 规格内；部分高光度/带棱镜规格不可用，普通库存片可下单";
        return $"所需毛坯最大 {requiredMax:0.00}mm ≤ 库存片最大 Ø{maxStockBlank:0.##}mm，库存片可直接下单";
    }

    private static LensMatch MatchLens(LensSpec lens, CanonicalEye right, CanonicalEye left)
    {
        var reasons = new List<string>();

        var blankR = lens.BlankDiameterMm + Eps >= right.Geometry.RequiredBlankDiameterMm;
        var blankL = lens.BlankDiameterMm + Eps >= left.Geometry.RequiredBlankDiameterMm;
        if (!blankR)
            reasons.Add($"右眼所需毛坯 Ø{right.Geometry.RequiredBlankDiameterMm:0.##}mm ＞ 本规格 Ø{lens.BlankDiameterMm:0.##}mm");
        if (!blankL)
            reasons.Add($"左眼所需毛坯 Ø{left.Geometry.RequiredBlankDiameterMm:0.##}mm ＞ 本规格 Ø{lens.BlankDiameterMm:0.##}mm");

        var powerR = PowerFits(lens, right.CanonicalMinus, out var powerDetailR);
        var powerL = PowerFits(lens, left.CanonicalMinus, out var powerDetailL);
        if (!powerR) reasons.Add($"右眼度数 {powerDetailR} 超出支持范围 {lens.PowerMinD:0.##}..{lens.PowerMaxD:+0.##;-0.##}D");
        if (!powerL) reasons.Add($"左眼度数 {powerDetailL} 超出支持范围 {lens.PowerMinD:0.##}..{lens.PowerMaxD:+0.##;-0.##}D");

        var cylR = Math.Abs(right.CanonicalMinus.Cylinder);
        var cylL = Math.Abs(left.CanonicalMinus.Cylinder);
        var cylFits = cylR <= lens.CylinderMaxAbsD + Eps && cylL <= lens.CylinderMaxAbsD + Eps;
        if (!cylFits)
            reasons.Add($"柱镜 |C| 最大 {Math.Max(cylR, cylL):0.##}D ＞ 本规格上限 {lens.CylinderMaxAbsD:0.##}D");

        var prismR = right.Input.PrismDiopters;
        var prismL = left.Input.PrismDiopters;
        var prismFits = prismR <= lens.PrismMaxD + Eps && prismL <= lens.PrismMaxD + Eps;
        if (!prismFits)
        {
            var maxPrism = Math.Max(prismR, prismL);
            reasons.Add(lens.PrismMaxD <= 0
                ? $"棱镜 {maxPrism:0.##}Δ 超出库存片规格（库存片不做棱镜，需定制片）"
                : $"棱镜 {maxPrism:0.##}Δ ＞ 本规格上限 {lens.PrismMaxD:0.##}Δ");
        }

        var stockAvailable = lens.Category != LensCategory.Stock || lens.StockQty > 0;
        if (!stockAvailable) reasons.Add("门店库存数量为 0");

        var orderable = blankR && blankL && powerR && powerL && cylFits && prismFits && stockAvailable;
        return new LensMatch(
            lens, orderable, reasons,
            blankR, blankL, powerR, powerL, cylFits, prismFits, stockAvailable);
    }

    /// <summary>
    /// 度数匹配按规范负柱的两个主子午面度数（S 与 S+C）同时落在规格范围内，
    /// 这样无论验光师用哪种柱镜写法录入，匹配结果完全一致。
    /// </summary>
    private static bool PowerFits(LensSpec lens, SpheroCyl rx, out string detail)
    {
        var p1 = rx.Sphere;
        var p2 = rx.Sphere + rx.Cylinder;
        var lo = Math.Min(p1, p2);
        var hi = Math.Max(p1, p2);
        detail = $"主子午度 {lo:0.##}/{hi:0.##}D";
        return lo >= lens.PowerMinD - Eps && hi <= lens.PowerMaxD + Eps;
    }
}
