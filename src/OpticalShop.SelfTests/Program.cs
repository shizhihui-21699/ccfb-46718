using OpticalShop.Domain;

// 零依赖自检：dotnet run --project src/OpticalShop.SelfTests
// 覆盖：正负柱镜互换完全等价、轴位 0/180 接缝、移心与毛坯直径、规格表匹配与下单计价。

var runner = new TestRunner();
var catalogPath = CatalogLoader.ResolveCatalogPath();
var catalog = CatalogLoader.Load(catalogPath);
runner.Check($"规格表加载成功（{catalog.Frames.Count} 镜框 / {catalog.Lenses.Count} 镜片，路径 {catalogPath}）",
    catalog.Frames.Count >= 8 && catalog.Lenses.Count >= 12);

// ---------- 1. 教科书级换算用例 ----------
{
    var m = CylinderNotationMath.ToCanonical(-3.00, -1.50, 10, CylNotation.Minus);
    var p = CylinderNotationMath.ToPlus(m);
    runner.Check("负柱 -3.00/-1.50×10 → 正柱 -4.50/+1.50×100",
        Approx(m.Sphere, -3.00) && Approx(m.Cylinder, -1.50) && Approx(m.Axis, 10) &&
        Approx(p.Sphere, -4.50) && Approx(p.Cylinder, 1.50) && Approx(p.Axis, 100),
        $"got plus=({p.Sphere},{p.Cylinder},{p.Axis})");

    var back = CylinderNotationMath.ToCanonical(-4.50, 1.50, 100, CylNotation.Plus);
    runner.Check("正柱 -4.50/+1.50×100 → 负柱 -3.00/-1.50×10",
        Approx(back.Sphere, -3.00) && Approx(back.Cylinder, -1.50) && Approx(back.Axis, 10),
        $"got ({back.Sphere},{back.Cylinder},{back.Axis})");

    runner.Check("单据字符串：负柱写法",
        CylinderNotationMath.Format(m, CylNotation.Minus) == "-3.00 / -1.50 × 10",
        CylinderNotationMath.Format(m, CylNotation.Minus));
    runner.Check("单据字符串：正柱写法",
        CylinderNotationMath.Format(m, CylNotation.Plus) == "-4.50 / +1.50 × 100",
        CylinderNotationMath.Format(m, CylNotation.Plus));
}

// ---------- 2. 轴位 0/180 接缝 ----------
{
    runner.Check("轴位归一化：180→0、0→0、190→10、-90→90、270→90",
        AxisMath.Normalize(180) == 0 && AxisMath.Normalize(0) == 0 &&
        Approx(AxisMath.Normalize(190), 10) && Approx(AxisMath.Normalize(-90), 90) &&
        Approx(AxisMath.Normalize(270), 90));

    runner.Check("轴位圆环距离：179 与 1 相差 2°（跨 0/180）",
        Approx(AxisMath.CircularDistance(179, 1), 2) &&
        Approx(AxisMath.CircularDistance(180, 0), 0) &&
        Approx(AxisMath.CircularDistance(0, 179), 1));

    // 负柱 0.00 / -2.00 × 180 ≡ 正柱 -2.00 / +2.00 × 90
    var m180 = CylinderNotationMath.ToCanonical(0, -2, 180, CylNotation.Minus);
    var p180 = CylinderNotationMath.ToPlus(m180);
    runner.Check("轴位 180 的负柱处方 → 正柱轴位 90（不错到 270/其它）",
        Approx(p180.Axis, 90) && Approx(p180.Sphere, -2) && Approx(p180.Cylinder, 2),
        $"plus axis={p180.Axis}");

    var back180 = CylinderNotationMath.ToCanonical(-2, 2, 90, CylNotation.Plus);
    runner.Check("正柱 ×90 回转 → 规范轴位 0，显示为 180",
        Approx(back180.Axis, 0) && AxisMath.Display(back180.Axis) == 180,
        $"canonical={back180.Axis}, display={AxisMath.Display(back180.Axis)}");

    // 接缝两侧：179+90=269→89；1+90=91
    var a179 = CylinderNotationMath.ToPlus(CylinderNotationMath.ToCanonical(-1, -1, 179, CylNotation.Minus));
    var a1 = CylinderNotationMath.ToPlus(CylinderNotationMath.ToCanonical(-1, -1, 1, CylNotation.Minus));
    runner.Check("轴位 179 换算后为 89；轴位 1 换算后为 91",
        Approx(a179.Axis, 89) && Approx(a1.Axis, 91),
        $"179->{a179.Axis}, 1->{a1.Axis}");

    runner.Check("轴位显示格式：规范 0 显示 180，90 显示 90，179 显示 179",
        AxisMath.Format(AxisMath.Display(0)) == "180" &&
        AxisMath.Format(AxisMath.Display(90)) == "90" &&
        AxisMath.Format(AxisMath.Display(179)) == "179");
}

// ---------- 3. 大批量互换等价性（含子午线功率独立预言机） ----------
{
    var rnd = new Random(20261202);
    var axes = new[] { 0, 1, 2, 89, 90, 91, 100, 178, 179, 180 };
    var spheres = new[] { -8.0, -4.5, -3.25, -3.0, -1.5, 0.0, 1.25, 2.75, 5.0 };
    var cylMags = new[] { 0.0, 0.25, 0.5, 1.5, 2.0, 3.25, 6.0 };

    var cases = 0;
    foreach (var s in spheres)
    foreach (var c in cylMags)
    foreach (var a in axes)
    {
        // 以负柱写法录入，换算出正柱写法的“字面数值”，再把正柱字面量喂回规范函数
        var minusCanon = CylinderNotationMath.ToCanonical(s, -c, a, CylNotation.Minus);
        var plusLiteral = CylinderNotationMath.ToPlus(minusCanon);
        var reCanon = CylinderNotationMath.ToCanonical(
            plusLiteral.Sphere, plusLiteral.Cylinder, plusLiteral.Axis, CylNotation.Plus);

        var eq = CylinderNotationMath.AreEquivalentWritten(
            s, -c, a, CylNotation.Minus,
            plusLiteral.Sphere, plusLiteral.Cylinder, plusLiteral.Axis, CylNotation.Plus);
        var meridianDiff = CylinderNotationMath.MaxMeridianPowerDifference(minusCanon, reCanon);

        if (!eq || meridianDiff > 1e-8 ||
            Math.Abs(reCanon.Sphere - minusCanon.Sphere) > 1e-8 ||
            Math.Abs(reCanon.Cylinder - minusCanon.Cylinder) > 1e-8 ||
            AxisMath.CircularDistance(reCanon.Axis, minusCanon.Axis) > 1e-8)
        {
            runner.Check($"互换等价 case s={s} c={c} a={a}", false,
                $"eq={eq} meridianDiff={meridianDiff:E2} re=({reCanon.Sphere},{reCanon.Cylinder},{reCanon.Axis})");
            continue;
        }
        cases++;
    }
    runner.Check($"全网格 {cases} 组正负柱互换全部完全等价（数值+轴位+180条子午线功率）", cases == spheres.Length * cylMags.Length * axes.Length);

    // 随机 300 组（轴位整数、0.25D 步进）
    var randomFail = 0;
    for (var i = 0; i < 300; i++)
    {
        var s = Math.Round((rnd.Next(-80, 81)) / 4.0, 2);
        var c = Math.Round(rnd.Next(0, 24) / 4.0, 2);
        var a = rnd.Next(0, 181);
        var mc = CylinderNotationMath.ToCanonical(s, -c, a, CylNotation.Minus);
        var pl = CylinderNotationMath.ToPlus(mc);
        var rc = CylinderNotationMath.ToCanonical(pl.Sphere, pl.Cylinder, pl.Axis, CylNotation.Plus);
        if (CylinderNotationMath.MaxMeridianPowerDifference(mc, rc) > 1e-8) randomFail++;
    }
    runner.Check("随机 300 组往返换算子午线功率差均 < 1e-8D", randomFail == 0, $"fail={randomFail}");
}

// ---------- 4. 移心量与毛坯直径 ----------
{
    var f1 = catalog.FindFrame("F-001")!; // 52□18 B38 ED58
    var g = OpticsCalc.ComputeEye("OD", f1, 32, null);
    runner.Check("F-001 + PD64(单眼32)：eH=3mm，D_req=58+2×3=64mm",
        Approx(g.FrameCenterHalfDistanceMm, 35) && Approx(g.HorizontalDecentrationMm, 3) &&
        Approx(g.RequiredBlankDiameterMm, 64),
        $"eH={g.HorizontalDecentrationMm} D={g.RequiredBlankDiameterMm}");

    var g60 = OpticsCalc.ComputeEye("OD", f1, 30, null);
    runner.Check("F-001 + PD60(单眼30)：eH=5，D_req=68mm",
        Approx(g60.HorizontalDecentrationMm, 5) && Approx(g60.RequiredBlankDiameterMm, 68),
        $"D={g60.RequiredBlankDiameterMm}");

    var f4 = catalog.FindFrame("F-004")!; // 56□16 ED66
    var gBig = OpticsCalc.ComputeEye("OD", f4, 29, null); // 总PD58
    runner.Check("F-004 大框 + PD58(单眼29)：eH=7，D_req=66+14=80mm（超过库存最大 Ø75）",
        Approx(gBig.HorizontalDecentrationMm, 7) && Approx(gBig.RequiredBlankDiameterMm, 80),
        $"eH={gBig.HorizontalDecentrationMm} D={gBig.RequiredBlankDiameterMm}");

    var f8 = catalog.FindFrame("F-008")!; // 46□15 ED52
    var gKid = OpticsCalc.ComputeEye("OD", f8, 24, null); // 儿童PD48
    runner.Check("F-008 儿童框 + PD48(单眼24)：eH=6.5，D_req=65mm（恰好等于 Ø65 库存毛坯）",
        Approx(gKid.HorizontalDecentrationMm, 6.5) && Approx(gKid.RequiredBlankDiameterMm, 65),
        $"D={gKid.RequiredBlankDiameterMm}");

    var gPh = OpticsCalc.ComputeEye("OD", f1, 32, 20); // 瞳高20，B/2=19 → eV=1
    runner.Check("瞳高 20mm（B38）：eV=+1，D_req=58+2√10≈64.32mm",
        Approx(gPh.VerticalDecentrationMm, 1) && Approx(gPh.RequiredBlankDiameterMm, 64.32, 0.01),
        $"eV={gPh.VerticalDecentrationMm} D={gPh.RequiredBlankDiameterMm}");

    var pdMono = new PdInput(64, RightMm: 30, LeftMm: 34);
    var both = OpticsCalc.ComputeBoth(pdMono, f1);
    runner.Check("显式单眼瞳距 R30/L34：右眼 D=68，左眼 D=60",
        Approx(both[0].RequiredBlankDiameterMm, 68) && Approx(both[1].RequiredBlankDiameterMm, 60),
        $"R={both[0].RequiredBlankDiameterMm} L={both[1].RequiredBlankDiameterMm}");
}

// ---------- 5. 真实规格表匹配 + 两种写法结果一致（端到端） ----------
OrderRequest MakeRequest(string notation, double rS, double rC, double rA, double lS, double lC, double lA,
    string frameId = "F-001", double pdTotal = 64, double? pdR = null, double? pdL = null,
    double prismR = 0, double prismL = 0, string baseR = "None", string baseL = "None")
    => new("测试顾客", "13800000000", "S001", "王验光师", notation,
        new PdInput(pdTotal, pdR, pdL),
        new EyeRxInput("OD", rS, rC, rA, prismR, baseR),
        new EyeRxInput("OS", lS, lC, lA, prismL, baseL),
        frameId, "L-S156-65", "C-AR");

var minusReq = MakeRequest("minus", -3.00, -1.50, 10, -2.75, -1.25, 175);
var plusReq = MakeRequest("plus", -4.50, 1.50, 100, -4.00, 1.25, 85); // 与 minusReq 完全等价的正柱写法

var qMinus = QuoteService.Quote(catalog, minusReq);
var qPlus = QuoteService.Quote(catalog, plusReq);
runner.Check("默认处方报价无校验错误", qMinus.Errors.Count == 0, string.Join(" | ", qMinus.Errors));
runner.Check("默认场景所需毛坯最大 64mm，路由 stock",
    Approx(qMinus.RequiredBlankMax, 64) && qMinus.Routing == "stock",
    $"Dmax={qMinus.RequiredBlankMax} routing={qMinus.Routing}");

var orderableMinus = qMinus.Matches.Where(m => m.Orderable).Select(m => m.Lens.Id).OrderBy(x => x).ToList();
var orderablePlus = qPlus.Matches.Where(m => m.Orderable).Select(m => m.Lens.Id).OrderBy(x => x).ToList();
runner.Check("同一处方两种柱镜写法 → 可下单镜片集合完全相同",
    orderableMinus.SequenceEqual(orderablePlus),
    $"minus=[{string.Join(",", orderableMinus)}] plus=[{string.Join(",", orderablePlus)}]");
runner.Check("两种写法的规范处方文本一致（负柱文本）",
    qMinus.Eyes[0].MinusText == qPlus.Eyes[0].MinusText &&
    qMinus.Eyes[0].PlusText == qPlus.Eyes[0].PlusText,
    $"M: {qMinus.Eyes[0].MinusText} / {qMinus.Eyes[0].PlusText}；P: {qPlus.Eyes[0].MinusText} / {qPlus.Eyes[0].PlusText}");

var m65 = qMinus.Matches.First(m => m.Lens.Id == "L-S156-65");
runner.Check("L-S156-65（Ø65）对 64mm 需求可下单", m65.Orderable, string.Join("；", m65.RejectReasons));
var m150 = qMinus.Matches.First(m => m.Lens.Id == "L-S150-65");
runner.Check("L-S150-65（Ø65，度数范围 -8..+6）可下单", m150.Orderable, string.Join("；", m150.RejectReasons));

// 大框 + 小瞳距 → 80mm > 库存最大 75 → 定制
var bigReq = MakeRequest("minus", -3, -1.5, 10, -2.75, -1.25, 175, frameId: "F-004", pdTotal: 58);
var qBig = QuoteService.Quote(catalog, bigReq);
runner.Check("F-004+PD58 所需 80mm，路由 custom 且提示含“超过库存片最大毛坯”",
    Approx(qBig.RequiredBlankMax, 80) && qBig.Routing == "custom" &&
    qBig.RoutingMessage.Contains("超过库存片最大毛坯"), qBig.RoutingMessage);
runner.Check("该场景下所有库存片均因毛坯不足不可下单",
    qBig.Matches.Where(m => m.Lens.Category == LensCategory.Stock).All(m => !m.Orderable && !m.BlankFitsRight));
var c80 = qBig.Matches.First(m => m.Lens.Id == "L-C156-80");
runner.Check("定制片 L-C156-80（Ø80）恰好覆盖 80mm 需求且可下单", c80.Orderable, string.Join("；", c80.RejectReasons));
var c85 = qBig.Matches.First(m => m.Lens.Id == "L-C167-85");
runner.Check("定制片 L-C167-85（Ø85）可下单", c85.Orderable);

// 棱镜 → 库存片全部不支持，定制片可下单
var prismReq = MakeRequest("minus", -3, -1.5, 10, -2.75, -1.25, 175,
    prismR: 2, prismL: 2, baseR: "In", baseL: "In");
var qPrism = QuoteService.Quote(catalog, prismReq);
runner.Check("含 2Δ 棱镜：所有库存片被拒且原因提及棱镜",
    qPrism.Matches.Where(m => m.Lens.Category == LensCategory.Stock).All(m => !m.Orderable &&
        m.RejectReasons.Any(r => r.Contains("棱镜"))));
runner.Check("含棱镜：L-C156-80（棱镜上限8Δ）可下单",
    qPrism.Matches.First(m => m.Lens.Id == "L-C156-80").Orderable);
runner.Check("棱镜基底方向正确解析为 BI（朝内）",
    qPrism.Eyes[0].PrismBase == PrismBase.In &&
    CylinderNotationMath.PrismBaseCode(qPrism.Eyes[0].PrismBase) == "BI");

// 高柱镜档位
var highCylReq = MakeRequest("minus", -2.00, -5.00, 20, -2.00, -5.00, 20);
var qHighCyl = QuoteService.Quote(catalog, highCylReq);
runner.Check("|C|=5D：L-S160-70（上限4D）不可下单，原因含柱镜",
    !qHighCyl.Matches.First(m => m.Lens.Id == "L-S160-70").Orderable &&
    qHighCyl.Matches.First(m => m.Lens.Id == "L-S160-70").RejectReasons.Any(r => r.Contains("柱镜")));
runner.Check("|C|=5D：L-S167-75（上限6D）可下单",
    qHighCyl.Matches.First(m => m.Lens.Id == "L-S167-75").Orderable,
    string.Join("；", qHighCyl.Matches.First(m => m.Lens.Id == "L-S167-75").RejectReasons));

// 主子午度超范围（-12 / -18）
var powerReq = MakeRequest("minus", -12.00, -6.00, 20, -12.00, -6.00, 20);
var qPower = QuoteService.Quote(catalog, powerReq);
runner.Check("主子午度 -18D：L-S167-75（下限-14）因度数超范围被拒",
    !qPower.Matches.First(m => m.Lens.Id == "L-S167-75").Orderable &&
    qPower.Matches.First(m => m.Lens.Id == "L-S167-75").RejectReasons.Any(r => r.Contains("度数")));
runner.Check("主子午度 -18D：L-S174-75（下限-20）可下单",
    qPower.Matches.First(m => m.Lens.Id == "L-S174-75").Orderable,
    string.Join("；", qPower.Matches.First(m => m.Lens.Id == "L-S174-75").RejectReasons));

// 毛坯边界精确相等
var kidReq = MakeRequest("minus", -1, -0.5, 5, -1, -0.5, 5, frameId: "F-008", pdTotal: 48);
var qKid = QuoteService.Quote(catalog, kidReq);
runner.Check("儿童框 65mm 需求 vs Ø65 毛坯：边界相等判定通过",
    qKid.Matches.First(m => m.Lens.Id == "L-S150-65").BlankFitsRight &&
    qKid.Matches.First(m => m.Lens.Id == "L-S150-65").Orderable);

// ---------- 6. 校验 ----------
{
    var badSign = MakeRequest("minus", -3, 1.5, 10, -3, -1, 10); // 负柱写法却填正柱值
    var errs = OrderValidator.ValidateOptical(badSign);
    runner.Check("负柱写法 + 正柱符号 → 校验报错并提示切换写法",
        errs.Any(e => e.Contains("负柱镜写法")), string.Join(" | ", errs));

    var badAxis = MakeRequest("minus", -3, -1, 200, -3, -1, 10);
    var errsAxis = OrderValidator.ValidateOptical(badAxis);
    runner.Check("轴位 200° → 校验报错", errsAxis.Any(e => e.Contains("轴位")));

    var axis0 = MakeRequest("minus", -3, -1, 0, -3, -1, 180);
    var errs0 = OrderValidator.ValidateOptical(axis0);
    runner.Check("轴位 0° 与 180° 均为合法输入（不报错）", errs0.Count == 0, string.Join(" | ", errs0));

    var prismNoBase = MakeRequest("minus", -3, -1, 10, -3, -1, 10, prismR: 1);
    var errsP = OrderValidator.ValidateOptical(prismNoBase);
    runner.Check("有棱镜度但无基底方向 → 报错", errsP.Any(e => e.Contains("基底方向")));

    var pdMismatch = MakeRequest("minus", -3, -1, 10, -3, -1, 10, pdTotal: 64, pdR: 30, pdL: 30);
    // 30+30=60 vs 64 差 4 → 错误
    var errsPd = OrderValidator.ValidateOptical(pdMismatch);
    runner.Check("单眼瞳距之和与总瞳距差 >1.5mm → 报错", errsPd.Any(e => e.Contains("瞳距")));
}

// ---------- 7. 下单工厂 + 计价（服务端重算，不信任前端） ----------
{
    var req = MakeRequest("minus", -3.00, -1.50, 10, -2.75, -1.25, 175);
    req = req with { CustomerName = "张小明", CustomerPhone = "13812345678", Optometrist = "李验光",
                     LensId = "L-S156-65", CoatingId = "C-AR", StoreId = "S002" };
    var errors = OrderValidator.ValidateOrder(catalog, req, out var quote);
    runner.Check("完整下单请求校验通过", errors.Count == 0, string.Join(" | ", errors));

    var order = OrderFactory.Create(catalog, req, quote!, "OPT20261202-0001");
    runner.Check("计价 = 镜框399 + 镜片260 + 绿膜120 = 779 元",
        order.TotalPrice == 779m && order.FramePrice == 399m && order.LensPrice == 260m && order.CoatingPrice == 120m,
        $"total={order.TotalPrice}");
    runner.Check("订单快照留存两种柱镜写法且等价",
        order.Eyes[0].CanonicalMinusText == "-3.00 / -1.50 × 10" &&
        order.Eyes[0].EquivalentPlusText == "-4.50 / +1.50 × 100",
        $"{order.Eyes[0].CanonicalMinusText} | {order.Eyes[0].EquivalentPlusText}");
    runner.Check("订单关联门店/镜片类别正确",
        order.StoreName == "万象城店" && order.LensCategory == "库存片" && order.LensId == "L-S156-65");

    // 大框超毛坯却仍选 Ø65 库存片 → ValidateOrder 必须拦截
    var bigFrameReq = MakeRequest("minus", -3, -1.5, 10, -2.75, -1.25, 175, frameId: "F-004", pdTotal: 58)
        with { CustomerName = "王五", LensId = "L-S156-65", CoatingId = "C-STD" };
    var bigErrors = OrderValidator.ValidateOrder(catalog, bigFrameReq, out _);
    runner.Check("大框超毛坯却选 Ø65 库存片下单 → 服务端拦截",
        bigErrors.Any(e => e.Contains("不能下单")), string.Join(" | ", bigErrors));

    var customOrderReq = bigFrameReq with { LensId = "L-C156-80", CoatingId = "C-BLUE" };
    var customErrors = OrderValidator.ValidateOrder(catalog, customOrderReq, out var q2);
    runner.Check("大框场景改选定制片 L-C156-80 + 防蓝光 → 通过", customErrors.Count == 0,
        string.Join(" | ", customErrors));
    var customOrder = OrderFactory.Create(catalog, customOrderReq, q2!, "OPT20261202-0002");
    runner.Check("定制单计价 = 镜框599 + 定制片480 + 防蓝光180 = 1259 元，类别=定制片",
        customOrder.TotalPrice == 1259m && customOrder.LensCategory == "定制片",
        $"total={customOrder.TotalPrice}");
}

// ---------- 汇总 ----------
runner.PrintSummary();
return runner.Failures == 0 ? 0 : 1;

static bool Approx(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;

sealed class TestRunner
{
    public int Failures { get; private set; }
    private int _passed;

    public void Check(string name, bool condition, string? detail = null)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"  ✓ {name}");
        }
        else
        {
            Failures++;
            Console.WriteLine($"  ✗ {name}" + (detail is null ? "" : $"  → {detail}"));
        }
    }

    public void PrintSummary() =>
        Console.WriteLine($"\n==== 自检结果：{_passed} 通过，{Failures} 失败 ====");
}
