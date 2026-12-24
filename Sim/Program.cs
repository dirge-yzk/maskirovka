using System.Diagnostics;
using FogFront.Rules;

// 使い方は README.md を参照
string mode = args.ElementAtOrDefault(0) ?? "report";
// 比較用：nodecoy は囮を、noplan は作戦を、nofeint は気配を、nobarrage は砲兵の先制射撃を、nodugin は塹壕の砲撃軽減と対戦車砲の体力を、nosky は空の戦線を、noflak は対空射撃を、nocover は塹壕の対地軽減を、nokinds は作戦の種類を、nojudge は期限と決戦期を、旧ルールに戻す
Config Fresh() => new() { LastingDecoys = !args.Contains("nodecoy"), PlanInterval = args.Contains("noplan") ? 0 : new Config().PlanInterval, Feints = !args.Contains("nofeint"), ArtilleryFirst = !args.Contains("nobarrage"), DugIn = !args.Contains("nodugin"), SkyLane = !args.Contains("nosky"), AntiAir = !args.Contains("noflak"), BombCover = !args.Contains("nocover"), PlanKinds = !args.Contains("nokinds"),
    JudgeTurn = args.Contains("nojudge") ? 0 : int.TryParse(args.FirstOrDefault(a => a.StartsWith("judge="))?[6..], out int judge) ? judge : new Config().JudgeTurn };

static Result Play(Brain a, Brain b, int seed, Config c)
{
    var g = new Game(c, seed);
    Npc[] npc = [new(a, seed * 7 + 1), new(b, seed * 7 + 2)];
    Nation? first = null; int caps = 0;
    var made = new Dictionary<string, int>();
    void Count(string k) => made[k] = made.GetValueOrDefault(k) + 1;
    // 首都寸前：どれかの戦線で、残りが首都の1マスだけになった
    Nation? brink = null; int brinkTurn = 0; bool two = false;
    g.Captured += (s, li) =>
    {
        caps++; first ??= s;
        var foe = Game.Other(s);
        if (g.Lanes[li].Owned(foe) == 1 && brink == null) { brink = foe; brinkTurn = g.Turn; }
        if (brink == foe && g.Lanes.Count(l => l.Owned(foe) <= 1) >= 2) two = true;
    };
    g.Bombed += (_, z) => Count(z == Zone.Battlefield ? "*戦場爆撃" : "*本国空襲");
    while (!g.Over)
    {
        var act = npc[(int)g.Current].Decide(PlayerView.Of(g, g.Current));
        if (act is Produce p) Count(p.Type.ToString());
        if (act is ProducePlane q) Count(q.Type.ToString());
        if (act is BuyCard x) Count("$" + x.Card);
        if (act is DigTrench) Count("*塹壕");
        if (act is FuelPush) Count("*燃料投入");
        if (act is Produce { Overpay: > 0, Type: not UnitType.Decoy }) Count("*本物に上乗せ");
        if (act is PlayCard { Card: Card.Offensive }) Count("*攻勢");
        if (act is Relieve) Count("*交代");
        if (act is Guard gu) Count("*" + Names.OfGuard(gu.Counter));
        if (act is Recon) Count("*偵察");
        if (act is EndTurn) Count($"*空{Math.Abs(g.Sky(Nation.Germany))}段階");
        if (act is Transfer) Count("*転進");
        if (act is Plan { Main: < 0 }) Count("*主攻なし");
        g.Apply(act);
    }
    foreach (var e in g.Log)
        if (e is { Kind: EventKind.GameWon, Amount: 1 }) Count("*領土判定");
        else if (e.Kind is EventKind.MainAttack or EventKind.MainAttackRead) Count($"*{Names.Of((PlanKind)e.Amount)}{(e.Kind == EventKind.MainAttack ? "成功" : "失敗")}");
    foreach (var e in g.Log)
        if (e.Kind is EventKind.MainAttack or EventKind.MainAttackRead or EventKind.DecoyExposed) Count("*" + e.Kind switch { EventKind.MainAttack => "主攻成功", EventKind.MainAttackRead => "主攻を読まれた", _ => e.Amount == Data.LureDraw ? "囮が予備を誘った" : e.Amount > 0 ? "囮が暴かれた" : "囮が空振り" });
    return new(g.Winner, g.Turn, first, caps, made, brink, brinkTurn, two);
}

// a の勝率。先攻と国を入れ替えて公平にする。膠着は0.5勝
static double Rate(Brain a, Brain b, int n, int offset, Func<Config> c) => ParallelEnumerable.Range(0, n).Average(i =>
{
    var me = (Nation)(i % 2);
    var k = c(); k.First = (Nation)(i / 2 % 2);
    // see が付いた検証では、a 側だけ見える
    if (k.SeesThroughFog[0]) k.SeesThroughFog = [me == Nation.Germany, me == Nation.Soviet];
    if (k.SeesPlans[0]) k.SeesPlans = [me == Nation.Germany, me == Nation.Soviet];
    var r = me == Nation.Germany ? Play(a, b, offset + i, k) : Play(b, a, offset + i, k);
    return r.Winner == null ? 0.5 : r.Winner == me ? 1 : 0;
});

if (mode == "train")
{
    double seconds = double.Parse(args[1]); string path = args[2];
    var best = args.Length > 3 && File.Exists(args[3]) ? Brain.Load(File.ReadAllText(args[3])) : new Brain();
    var pool = args.Skip(3).Where(File.Exists).Select(f => Brain.Load(File.ReadAllText(f))).Append(new()).ToList();
    bool see = args.Contains("see"), blind = args.Contains("blind"), ground = args.Contains("ground"), solo = ground || args.Contains("solo"), air = !args.Contains("noair");
    bool combos = !args.Contains("nocombo"), offensive = !args.Contains("nooff");
    bool plans = args.Contains("plans"); // see と合わせると、作戦も見える
    Func<Config> cfg = () => { var c = Fresh(); (c.Air, c.Combos, c.Offensive, c.SeesThroughFog, c.SeesPlans) = (air, combos, offensive, [see, see], [see && plans, see && plans]); return c; };
    var fixedFoe = best;
    if (ground) { best = best.Clone(); best.BanPlanes = [PlaneType.Fighter, PlaneType.Bomber]; } // 空を捨てた側が、どこまで対抗できるか
    if (blind) { best = best.Clone(); best.IgnoreEnemy = true; }
    var rng = new Random(see ? 5 : 4); var sw = Stopwatch.StartNew(); int step = 0, ok = 0, off = 1_000_000;
    // see の学習では、霧の中で戦う元の重みを相手に固定する
    double Eval(Brain x, int n, int o) => see || blind || solo ? Rate(x, fixedFoe, n, o, cfg)
        : 0.4 * Rate(x, best, n * 4 / 10, o, cfg) + 0.6 * pool.TakeLast(6).Average(p => Rate(x, p, n * 6 / 10 / Math.Min(6, pool.Count), o, cfg));
    while (sw.Elapsed.TotalSeconds < seconds)
    {
        step++; off += 2000;
        var cand = best.Mutate(rng, step % 3 == 0 ? 2 : 1);
        if (Eval(cand, 160, off) - Eval(best, 160, off) < 0.03) continue;
        if (Eval(cand, 800, off + 500) - Eval(best, 800, off + 500) < 0.015) continue;
        best = cand; ok++; if (ok % 3 == 0) pool.Add(best);
    }
    if (see || blind || solo) Console.WriteLine($"{(see ? "透視" : blind ? "敵編成無視" : ground ? "空を使わず" : "条件そのまま")}で鍛え直した側の、元のNPCへの勝率 {Rate(best, fixedFoe, 2000, 90_000_000, cfg):P1}");
    File.WriteAllText(path, best.Save());
    Console.WriteLine($"{step} 回試行 {ok} 回改善 / 初期NPCへの勝率 {Rate(best, new(), 1000, 0, () => new() { Air = air, Combos = combos, Offensive = offensive }):P1}");
    return;
}

if (mode == "why")
{
    // ターンごとの優劣（勝者の値 / 敗者の値）と、首都寸前になった瞬間の優劣
    int m = int.Parse(args[1]);
    foreach (var f in args.Skip(2)) foreach (bool air in new[] { true, false })
    {
        var b = Brain.Load(File.ReadAllText(f));
        var rows = ParallelEnumerable.Range(0, m).Select(i =>
        {
            var g = new Game(new Config { First = (Nation)(i % 2), Air = air }, i);
            Npc[] npc = [new(b, i * 7 + 1), new(b, i * 7 + 2)];
            var log = new List<(int t, double[] g, double[] s)>(); Nation? brink = null; double[]? bg = null, bs = null; int bt = 0;
            double[] Snap(Nation x)
            {
                var p = g.Players[(int)x]; var all = p.AllCards.ToArray();
                return [g.Lanes.Sum(l => l.Cells.Where((c, j) => l.Owns(x, j) && c.Unit != null).Sum(c => Data.Cost(c.Unit!.Type))),
                    5.0 * all.Sum(Data.CoinValue) / all.Length, p.Planes.Count(q => q.Type == PlaneType.Fighter), p.Planes.Count(q => q.Type == PlaneType.Bomber), g.Lanes.Sum(l => l.Owned(x))];
            }
            g.Captured += (x, li) => { var foe = Game.Other(x); if (brink == null && g.Lanes[li].Owned(foe) == 1) { brink = foe; bt = g.Turn; bg = Snap(Nation.Germany); bs = Snap(Nation.Soviet); } };
            int last = 0;
            while (!g.Over)
            {
                if (g.Turn != last) { last = g.Turn; log.Add((last, Snap(Nation.Germany), Snap(Nation.Soviet))); }
                g.Apply(npc[(int)g.Current].Decide(PlayerView.Of(g, g.Current)));
            }
            return (g.Winner, log, brink, bg, bs, bt);
        }).Where(x => x.Winner != null).ToArray();
        Console.WriteLine($"{Path.GetFileName(f)} 航空{(air ? "有" : "無")}  列: 盤面の部隊額, 平均収入, 戦闘機, 爆撃機, 領土（勝者/敗者）");
        string Row(IEnumerable<(double[] w, double[] l)> xs) { var a = xs.ToArray(); return a.Length == 0 ? "-" : string.Join("  ", Enumerable.Range(0, 5).Select(k => $"{a.Average(x => x.w[k]),5:F1}/{a.Average(x => x.l[k]),-5:F1}")) + $" ({a.Length})"; }
        foreach (int t in new[] { 5, 10, 15, 20, 25, 30 })
            Console.WriteLine($"  T{t,2}  " + Row(rows.Where(r => r.log.Count >= t).Select(r => r.Winner == Nation.Germany ? (r.log[t - 1].g, r.log[t - 1].s) : (r.log[t - 1].s, r.log[t - 1].g))));
        var bk = rows.Where(r => r.brink != null).ToArray();
        Console.WriteLine($"  寸前(平均T{bk.Average(r => r.bt):F0}, 逆転{100 * bk.Average(r => r.Winner == r.brink ? 1.0 : 0):F1}%) 攻め手/守り手 " + Row(bk.Select(r => r.brink == Nation.Soviet ? (r.bg!, r.bs!) : (r.bs!, r.bg!))));
    }
    return;
}
if (mode == "sweep")
{
    int m = int.Parse(args[1]);
    var brains = args.Skip(2).Select(f => Brain.Load(File.ReadAllText(f))).ToArray();
    foreach (int dur in new[] { 4, 5 }) foreach (int man in new[] { 30, 45, 60, 80 })
    {
        var line = $"耐久{dur} 人的資源{man}";
        foreach (var b in brains)
        {
            var r = ParallelEnumerable.Range(0, m).Select(i => Play(b, b, i, new Config { First = (Nation)(i % 2), Durability = dur, Manpower = [man, man] })).ToArray();
            var bk = r.Where(x => x.Brink != null && x.Winner != null).ToArray();
            line += $" | 逆転{100 * bk.Average(x => x.Winner == x.Brink ? 1.0 : 0),3:F0}% 先制圧{100 * r.Average(x => x.First == x.Winner ? 1.0 : 0),3:F0}% 独{100 * r.Average(x => x.Winner == Nation.Germany ? 1.0 : 0),3:F0}% 膠着{100 * r.Average(x => x.Winner == null ? 1.0 : 0),3:F0}% 中央{r.Select(x => x.Turn).Order().ElementAt(m / 2),3}T";
        }
        Console.WriteLine(line);
    }
    return;
}
if (mode == "arena")
{
    int m = int.Parse(args[1]);
    var bs = args.Skip(2).Select(f => (n: Path.GetFileNameWithoutExtension(f), b: Brain.Load(File.ReadAllText(f)))).ToArray();
    foreach (var a in bs) Console.WriteLine($"{a.n,-8}" + string.Join(" ", bs.Select(b => a.n == b.n ? "    -" : $"{100 * Rate(a.b, b.b, m, 7_000_000, () => new()),5:F0}")));
    return;
}

if (mode == "length")
{
    // 重みとカード構成ごとに、試合の長さと実際の収入を比べる
    int m = int.Parse(args[1]);
    foreach (var arg in args.Skip(2)) foreach (int fuel in new[] { 0, 10 }) foreach (double scale in new[] { 1, 1.5, 2 })
    {
        var b = Brain.Load(File.ReadAllText(arg)); int used = 0;
        var r = ParallelEnumerable.Range(0, m).Select(i =>
        {
            var g = new Game(new Config { First = (Nation)(i % 2), FuelCost = fuel, IncomeScale = scale }, i);
            Npc[] npc = [new(b, i * 7 + 1), new(b, i * 7 + 2)];
            var income = new double[4]; int dry = 0; Nation? brink = null;
            g.Captured += (s, li) => { if (brink == null && g.Lanes[li].Owned(Game.Other(s)) == 1) brink = Game.Other(s); };
            while (!g.Over)
            {
                var p = g.Players[(int)g.Current];
                var act = npc[(int)g.Current].Decide(PlayerView.Of(g, g.Current));
                if (act is FuelPush) Interlocked.Increment(ref used);
                if (act is EndTurn && g.Turn % 10 == 0 && g.Turn <= 40) income[g.Turn / 10 - 1] += (p.Coins + p.Spent) / 2.0;
                if (dry == 0 && g.Players.Any(q => q.Manpower == 0)) dry = g.Turn;
                g.Apply(act);
            }
            return (g.Winner, g.Turn, income, dry, brink);
        }).ToArray();
        var t = r.Select(x => x.Turn).Order().ToArray(); var bk = r.Where(x => x.brink != null && x.Winner != null).ToArray();
        Console.WriteLine($"{Path.GetFileName(arg)} 燃料{fuel} 収入x{scale:F1} ターン {t[m / 10]}/{t[m / 2]}/{t[m * 9 / 10]} 膠着 {r.Average(x => x.Winner == null ? 100.0 : 0):F1}% 独 {r.Average(x => x.Winner == Nation.Germany ? 100.0 : 0):F0}% 逆転 {bk.Average(x => x.Winner == x.brink ? 100.0 : 0):F0}% 収入T10-40 {string.Join("/", Enumerable.Range(0, 4).Select(k => r.Where(x => x.Turn > 10 * (k + 1)).Select(x => x.income[k]).DefaultIfEmpty().Average().ToString("F1")))} 人的資源枯渇 T{r.Where(x => x.dry > 0).Select(x => x.dry).DefaultIfEmpty().Average():F0}（{r.Average(x => x.dry > 0 ? 100.0 : 0):F0}%） 燃料投入{used / (double)m:F1}回");
    }
    return;
}
if (mode == "fog")
{
    // 見えない情報の価値：囮と作戦の有無ごとに、片方だけが見えるときの勝率と、囮を使う側の勝率
    int m = int.Parse(args[1]);
    foreach (var f in args.Skip(2)) foreach (var (decoy, plan, feint) in new[] { (false, false, false), (true, true, false), (true, true, true) })
    {
        var a = Brain.Load(File.ReadAllText(f)); var noDecoy = a.Clone(); noDecoy.BanUnits.Add(UnitType.Decoy);
        double R(Brain x, bool units, bool plans) => 100 * Rate(x, a, m, 50_000, () => new() { LastingDecoys = decoy, PlanInterval = plan ? new Config().PlanInterval : 0, Feints = feint, SeesThroughFog = [units, units], SeesPlans = [plans, plans] });
        Console.WriteLine($"{Path.GetFileName(f)} 囮{(decoy ? "新" : "旧")} 作戦{(plan ? "有" : "無")} 気配{(feint ? "有" : "無")}: 条件そのまま {R(a, false, false):F1}% 伏せカードが見える {R(a, true, false):F1}%" + (plan ? $" 作戦が見える {R(a, false, true):F1}%" : "") + $" 囮を使わない {R(noDecoy, false, false):F1}%");
    }
    Console.WriteLine($"誤差±{100 / Math.Sqrt(m):F1}");
    return;
}
if (mode == "fighter")
{
    int m = int.Parse(args[1]); var a = Brain.Load(File.ReadAllText(args[2]));
    var noF = a.Clone(); noF.BanPlanes.Add(PlaneType.Fighter);
    var noB = a.Clone(); noB.BanPlanes.Add(PlaneType.Bomber);
    var noAir = a.Clone(); noAir.BanPlanes = [PlaneType.Fighter, PlaneType.Bomber];
    Console.WriteLine($"戦闘機なし vs 通常 {Rate(noF, a, m, 0, () => new()):P1}");
    Console.WriteLine($"戦闘機なし vs 爆撃機なし {Rate(noF, noB, m, 0, () => new()):P1}");
    Console.WriteLine($"戦闘機なし vs 航空なし {Rate(noF, noAir, m, 0, () => new()):P1}");
    return;
}

int n = int.Parse(args[1]);
var w = Brain.Load(File.ReadAllText(args[2]));
string Pct(double x) => $"{100 * x:F1}%";
foreach (var f in new[] { Nation.Germany, Nation.Soviet })
{
    var r = ParallelEnumerable.Range(0, n).Select(i => { var c = Fresh(); c.First = f; return Play(w, w, i, c); }).ToArray();
    var t = r.Where(x => x.Winner != null).Select(x => x.Turn).Order().ToArray();
    Console.WriteLine($"先攻{(f == Nation.Germany ? "独" : "ソ")}: 独 {Pct(r.Average(x => x.Winner == Nation.Germany ? 1.0 : 0))} ソ {Pct(r.Average(x => x.Winner == Nation.Soviet ? 1.0 : 0))} 膠着 {Pct(r.Average(x => x.Winner == null ? 1.0 : 0))} ターン(10/50/90%) {t[t.Length / 10]}/{t[t.Length / 2]}/{t[t.Length * 9 / 10]} 制圧 {r.Average(x => x.Caps):F0}回 先に制圧した側の勝率 {Pct(r.Where(x => x.Winner != null).Average(x => x.First == x.Winner ? 1.0 : 0))}");
    var bk = r.Where(x => x.Brink != null && x.Winner != null).ToArray();
    string Back(IEnumerable<Result> xs) { var a = xs.ToArray(); return a.Length == 0 ? "-" : $"{Pct(a.Average(x => x.Winner == x.Brink ? 1.0 : 0))}（{a.Length}戦）"; }
    if (bk.Length > 0) Console.WriteLine($"  首都寸前からの逆転率 {Back(bk)} / 1戦線だけ {Back(bk.Where(x => !x.BrinkTwo))} / 2戦線以上 {Back(bk.Where(x => x.BrinkTwo))} / 寸前から決着まで中央値 {bk.Select(x => x.Turn - x.BrinkTurn).Order().ElementAt(bk.Length / 2)}ターン");
    if (f == Nation.Germany) Console.WriteLine("  1戦あたり " + string.Join(" ", r.SelectMany(x => x.Made).GroupBy(x => x.Key).OrderByDescending(x => x.Sum(y => y.Value)).Select(x => $"{x.Key}:{x.Sum(y => y.Value) / (double)n:F1}")));
}
void V(string name, Action<Brain> change, bool see = false, bool plans = false)
{
    var b = w.Clone(); change(b);
    Console.WriteLine($"  {name,-16} {Pct(Rate(b, w, n, 50_000, () => { var c = Fresh(); c.SeesThroughFog = [see, see]; c.SeesPlans = [plans, plans]; return c; }))}");
}
Console.WriteLine($"== 片方だけ条件を変えたときの、その側の勝率（50%なら影響なし、誤差±{100 / Math.Sqrt(n):F1}）");
V("変更なし", _ => { });
V("霧を透視", _ => { }, true);
V("敵の作戦を透視", _ => { }, plans: true);
V("作戦を使わない", b => b.NoPlan = true);
V("囮だけで攻めない", b => b.OnlyFeints = true);
V("作戦を完全に乱数", b => b.G[(int)Brain.P.MainNoise] = b.G[(int)Brain.P.GuardNoise] = b.G[(int)Brain.P.KindNoise] = 1000);
V("作戦の種類だけ乱数", b => b.G[(int)Brain.P.KindNoise] = 1000);
foreach (var k in Enum.GetValues<PlanKind>())
{
    V($"{Names.Of(k)}だけ", b => b.BanKinds = Enum.GetValues<PlanKind>().Where(x => x != k).ToHashSet());
    V($"{Names.Of(k)}なし", b => b.BanKinds = [k]);
}
V("予備だけ", b => b.OnlyGuard = false);
V("反撃だけ", b => b.OnlyGuard = true);
V("作戦を揺らさない", b => b.G[(int)Brain.P.MainNoise] = b.G[(int)Brain.P.GuardNoise] = 0);
V("推理を禁止", b => b.NoDeduction = true);
V("敵編成を無視", b => b.IgnoreEnemy = true);
V("終盤も普段どおり", b => b.G[(int)Brain.P.LatePush] = 0);
V("燃料投入禁止", b => b.NoFuel = true);
V("塹壕禁止", b => b.NoTrench = true);
V("交代禁止", b => b.NoRelieve = true);
V("転進禁止", b => b.NoTransfer = true);
V("転属禁止", b => b.NoReassign = true);
V("偵察禁止", b => b.NoRecon = true);
V("対地攻撃禁止", b => b.NoStrike = true);
foreach (var u in Enum.GetValues<UnitType>()) V($"{u}禁止", b => b.BanUnits.Add(u));
foreach (var p in Enum.GetValues<PlaneType>()) V($"{p}禁止", b => b.BanPlanes.Add(p));
V("航空全禁止", b => b.BanPlanes = [PlaneType.Fighter, PlaneType.Bomber]);
foreach (var c in Brain.Cards) V($"${c}禁止", b => b.BanCards.Add(c));
V("爆撃機を多用", b => b.G[(int)Brain.P.Bomber0] = 6);
V("本国空襲を多用", b => { b.G[(int)Brain.P.Bomber0] = 6; b.G[(int)Brain.P.RaidHome] = 5; });
V("戦闘機を多用", b => b.G[(int)Brain.P.Fighter0] = 6);
V("囮を多用", b => b.G[(int)Brain.P.Decoy] = 1);
foreach (var (u, k) in Brain.Units.Select((u, k) => (u, k))) V($"{u}を多用", b => b.Unit[k][0] += 3);
V("毎ターン軍事優先", b => { b.G[0] = 0; b.G[1] = 0; });
V("経済一辺倒", b => { b.G[0] = 25; b.G[1] = 0.9; b.G[2] = 1000; });

record Result(Nation? Winner, int Turn, Nation? First, int Caps, Dictionary<string, int> Made, Nation? Brink, int BrinkTurn, bool BrinkTwo);
