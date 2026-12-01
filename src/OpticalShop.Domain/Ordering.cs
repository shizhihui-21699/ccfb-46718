namespace OpticalShop.Domain;

/// <summary>订单中的处方快照（两种写法文本都留存，便于门店核对）。</summary>
public sealed record OrderEyeSnapshot(
    string Eye,
    double SphereEntered,
    double CylinderEntered,
    double AxisEntered,
    string NotationUsed,
    double PrismDiopters,
    string PrismBaseCode,
    string PrismBaseChinese,
    string CanonicalMinusText,
    string EquivalentPlusText,
    double MonocularPdMm,
    double HorizontalDecentrationMm,
    double RequiredBlankDiameterMm,
    double? FittingHeightMm = null,
    double VerticalDecentrationMm = 0);

/// <summary>订单记录（持久化到 App_Data/orders.json）。</summary>
public sealed record OrderRecord(
    string Id,
    DateTime CreatedAt,
    string Status,
    string? StoreId,
    string StoreName,
    string CustomerName,
    string? CustomerPhone,
    string? Optometrist,
    string? Remark,
    string Notation,
    PdInput Pd,
    IReadOnlyList<OrderEyeSnapshot> Eyes,
    string FrameId,
    string FrameName,
    string FrameSpecText,
    string LensId,
    string LensName,
    string LensCategory,
    string? CoatingId,
    string CoatingName,
    decimal FramePrice,
    decimal LensPrice,
    decimal CoatingPrice,
    decimal TotalPrice,
    double RequiredBlankMax,
    /// <summary>客户端生成的幂等键；相同键的重复提交返回同一订单。</summary>
    string? IdempotencyKey = null);

/// <summary>订单工厂：校验通过后由服务端依据规格表重新计算价格与快照。</summary>
public static class OrderFactory
{
    public static OrderRecord Create(CatalogData catalog, OrderRequest req, QuoteResult quote, string orderId)
    {
        var frame = catalog.FindFrame(req.FrameId)
            ?? throw new ArgumentException($"镜框不存在: {req.FrameId}");
        var lens = catalog.FindLens(req.LensId!)
            ?? throw new ArgumentException($"镜片不存在: {req.LensId}");
        var coating = catalog.FindCoating(req.CoatingId) ?? catalog.Coatings[0];
        var store = catalog.FindStore(req.StoreId);

        var eyeSnapshots = quote.Eyes.Select(e => new OrderEyeSnapshot(
            e.Eye,
            e.Input.Sphere,
            e.Input.Cylinder,
            e.Input.Axis,
            quote.Notation == CylNotation.Minus ? "负柱镜" : "正柱镜",
            e.Input.PrismDiopters,
            CylinderNotationMath.PrismBaseCode(e.PrismBase),
            CylinderNotationMath.PrismBaseChinese(e.PrismBase),
            e.MinusText,
            e.PlusText,
            e.Geometry.MonocularPdMm,
            e.Geometry.HorizontalDecentrationMm,
            e.Geometry.RequiredBlankDiameterMm,
            e.Geometry.FittingHeightMm,
            e.Geometry.VerticalDecentrationMm)).ToList();

        var frameSpecText = $"{frame.Brand} {frame.Model} {frame.A:0.#}□{frame.Bridge:0.#} " +
                            $"B{frame.B:0.#} ED{frame.Ed:0.#} {frame.Color}";

        return new OrderRecord(
            Id: orderId,
            CreatedAt: DateTime.Now,
            Status: "已下单（待加工）",
            StoreId: store?.Id,
            StoreName: store?.Name ?? "未指定门店",
            CustomerName: req.CustomerName!.Trim(),
            CustomerPhone: string.IsNullOrWhiteSpace(req.CustomerPhone) ? null : req.CustomerPhone.Trim(),
            Optometrist: string.IsNullOrWhiteSpace(req.Optometrist) ? null : req.Optometrist.Trim(),
            Remark: string.IsNullOrWhiteSpace(req.Remark) ? null : req.Remark.Trim(),
            Notation: quote.Notation == CylNotation.Minus ? "minus" : "plus",
            Pd: req.Pd,
            Eyes: eyeSnapshots,
            FrameId: frame.Id,
            FrameName: $"{frame.Brand} {frame.Model}",
            FrameSpecText: frameSpecText,
            LensId: lens.Id,
            LensName: lens.Name,
            LensCategory: lens.Category == LensCategory.Stock ? "库存片" : "定制片",
            CoatingId: coating.Id,
            CoatingName: coating.Name,
            FramePrice: frame.Price,
            LensPrice: lens.PricePerPair,
            CoatingPrice: coating.ExtraPricePerPair,
            TotalPrice: frame.Price + lens.PricePerPair + coating.ExtraPricePerPair,
            RequiredBlankMax: quote.RequiredBlankMax,
            IdempotencyKey: string.IsNullOrWhiteSpace(req.IdempotencyKey) ? null : req.IdempotencyKey.Trim());
    }

    /// <summary>生成订单号：OPT + yyyyMMdd + - + 当日序号（由存储层保证序号唯一）。</summary>
    public static string NewOrderId(DateTime now, int seqOfDay)
        => $"OPT{now:yyyyMMdd}-{seqOfDay:D4}";
}
