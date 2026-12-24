using FogFront.Rules;

// 端末でNPCと対戦する簡易版。画面を作るときの見本も兼ねる。
// 使い方: Play [独|ソ] [乱数の種] [--auto]（--auto は人の側も自動で動かす動作確認用）
var side = args.Contains("ソ") ? Nation.Soviet : Nation.Germany;
int seed = args.Select(a => int.TryParse(a, out int s) ? s : (int?)null).FirstOrDefault(x => x != null) ?? Random.Shared.Next();
bool auto = args.Contains("--auto");
var match = new Match(side, seed);
var pilot = new Npc(Brain.Default, seed + 1);
int read = 0;

Console.WriteLine($"あなたは{Names.Of(side)}です（種 {seed}）。番号で行動を選びます。");
while (!match.Game.Over)
{
    while (match.StepNpc()) { }
    ShowEvents();
    if (match.Game.Over) break;
    var legal = match.LegalActions();
    if (!auto || match.Game.History.LastOrDefault() is EndTurn) Board();
    GameAction act;
    if (auto) act = pilot.Decide(match.View);
    else
    {
        for (int i = 0; i < legal.Count; i++) Console.WriteLine($"  {i,3}: {Text(legal[i])}");
        Console.Write("> ");
        var line = Console.ReadLine();
        if (line == null) return;
        if (!int.TryParse(line, out int n) || n < 0 || n >= legal.Count) { Console.WriteLine("一覧の番号を入力してください"); continue; }
        act = legal[n];
        if (act is Produce { } made && match.WhyNot(made with { Overpay = 1 }) == null)
        {
            Console.Write($"上乗せ額（0〜{Data.MaxBluff}、空欄なら0）> ");
            if (int.TryParse(Console.ReadLine(), out int extra)) act = made with { Overpay = extra };
        }
        if (act is Plan { Main: >= 0 } plan && match.WhyNot(plan with { Stake = 1 }) == null)
        {
            Console.Write($"賭け金（0〜{match.View.MaxStake}、空欄なら0）> ");
            if (int.TryParse(Console.ReadLine(), out int stake)) act = plan with { Stake = stake };
        }
    }
    if (match.Try(act) is { } why) Console.WriteLine("できません: " + why);
    ShowEvents();
}
Console.WriteLine(match.Game.Winner is { } w ? $"{match.Game.Turn}ターン目、{Names.Of(w)}の勝利" : "決着がつきませんでした");

void Board()
{
    var v = match.View;
    Console.WriteLine($"\n── {v.Turn}ターン  コイン {v.Coins}  行動 {v.Actions}  人的資源 {v.Manpower}（敵 {v.EnemyManpower}）");
    for (int i = 0; i < Data.Lanes; i++)
    {
        var l = v.Lanes[i];
        var cells = l.Cells.Select((c, k) =>
        {
            var owner = c.Mine ? v.Me : Game.Other(v.Me);
            string u = c.Unit == null ? "・" : c.Unit.Type is { } t ? $"{Names.Of(t, owner)}{c.Unit.Hp}" : "？";
            return (k == Math.Max(l.MyFront, l.EnemyFront) ? "｜ " : "") + u + $"[{c.Durability}{(c.Trench ? "塹" : "")}]";
        });
        Console.WriteLine($"{Names.Lane(i)}: {string.Join(" ", cells)}");
    }
    Console.WriteLine("航空: 自軍 " + string.Join("、", v.MyPlanes.Select(p => $"{Names.Of(p.Type!.Value, v.Me)}（{Names.Of(p.Zone)}{(p.Zone == Zone.Battlefield ? "・" + Names.Lane(p.Lane) : "")}）")) + " / 敵 " + string.Join("、", v.EnemyPlanes.GroupBy(p => p.Zone).Select(g => $"{Names.Of(g.Key)}に{g.Count()}機")));
    if (v.Dogfights) Console.WriteLine($"制空権: 自軍 {Signs(v.MySuperiority)} / 敵 {Signs(v.EnemySuperiority)}");
    if (v.EnemyReports.Count > 0) Console.WriteLine($"敵の前の番の生産: {v.EnemyReports[^1].Units}体、合計{v.EnemyReports[^1].Coins}コイン");
    if (v.CanDeploy) Console.WriteLine("開戦: 伏せた工兵、対戦車砲、中戦車の戦線を選び直せます。敵も同じ3体を伏せています");
    if (v.CanPlan) Console.WriteLine("作戦ターン: 主攻の戦線を伏せて選べます。主攻と囮の戦線には、同じ気配が出ます");
    string Signs(bool[] s) => string.Join("、", Enumerable.Range(0, Data.Lanes).Where(i => s[i]).Select(Names.Lane)) is { Length: > 0 } t ? t : "なし";
    if (v.EnemySigns.Any(x => x)) Console.WriteLine($"敵の主攻の気配: {Signs(v.EnemySigns)}（{(v.EnemyFakes.Any(x => x) ? $"{Signs(v.EnemyFakes)}は偽物と判明" : "囮かもしれません")}）  作戦費: {v.EnemyPlanCoins}  自分の予備: {(v.MyGuard < 0 ? "未定" : Names.Lane(v.MyGuard))}");
    if (v.MySigns.Any(x => x)) Console.WriteLine($"自分が見せている気配: {Signs(v.MySigns)}  本当の主攻: {(v.MyMain < 0 ? "なし" : Names.Lane(v.MyMain))}  賭け金: {v.MyStake}（敵に見える作戦費は{v.MyPlanCoins}）");
    Console.WriteLine("市場: " + string.Join("、", v.Market.Select(c => $"{Names.Of(c)}({Data.Price(c)})")));
    Console.WriteLine("手札: " + string.Join("、", v.Hand.Select(Names.Of)));
}

string Text(GameAction a) => a switch
{
    PlayCard p => $"使う {Names.Of(p.Card)}" + (p.Card is Card.Decrypt or Card.Fortify or Card.Offensive ? $" → {Names.Lane(p.Lane)}" : "") + (p.Trash is { } t ? $"（{Names.Of(t)}→{Names.Of(p.Gain!.Value)}）" : "") + $" … {Names.Describe(p.Card)}",
    BuyCard b => $"買う {Names.Of(b.Card)}({Data.Price(b.Card)}) … {Names.Describe(b.Card)}",
    Produce p => $"作る {Names.Of(p.Type, side)}〔{Names.Kind(p.Type)}〕({Data.Cost(p.Type)}) → {Names.Lane(p.Lane)}{(p.UseRail ? "（鉄道）" : "")}",
    ProducePlane p => $"作る {Names.Of(p.Type, side)}({Data.Cost(p.Type)}) → {Names.Of(p.Zone)}{(p.Zone == Zone.Battlefield ? "・" + Names.Lane(p.Lane) : "")}",
    MovePlane p => $"転属 {p.Index + 1}機目 → {Names.Of(p.Zone)}{(p.Zone == Zone.Battlefield ? "・" + Names.Lane(p.Lane) : "")}",
    DigTrench d => $"塹壕({Data.TrenchCost}) → {Names.Lane(d.Lane)}の左から{d.Cell + 1}マス目",
    Transfer t => $"転進 {Names.Lane(t.FromLane)}の左から{t.Cell + 1}マス目 → {Names.Lane(t.ToLane)}",
    Relieve r => $"交代 {Names.Lane(r.Lane)}の前線と後続",
    FuelPush f => $"燃料投入({match.View.FuelCost}) → {Names.Lane(f.Lane)}",
    Plan p => $"作戦 主攻 → {(p.Main < 0 ? "なし" : Names.Lane(p.Main))}",
    Guard g => $"予備 → {Names.Lane(g.Lane)}",
    Scout s => $"偵察({match.View.ScoutCost}) → {Names.Lane(s.Lane)}の左から{s.Cell + 1}マス目",
    Deploy d => $"配置 工兵 → {Names.Lane(d.EngineerLane)}、対戦車砲 → {Names.Lane(d.AntiTankLane)}、中戦車 → {Names.Lane(3 - d.EngineerLane - d.AntiTankLane)}",
    _ => "ターン終了"
};

void ShowEvents()
{
    var log = match.Game.Log;
    for (; read < log.Count; read++)
    {
        var e = log[read]; string s = Names.Of(e.Side), foe = Names.Of(Game.Other(e.Side));
        string? line = e.Kind switch
        {
            EventKind.CardPlayed => $"{s}が「{Names.Of(e.Card!.Value)}」を使用",
            EventKind.CardBought => $"{s}が「{Names.Of(e.Card!.Value)}」を獲得",
            EventKind.UnitKilled => $"{Names.Lane(e.Lane)}: {s}が{foe}の{Names.Kind(e.Unit!.Value)}を撃破",
            EventKind.CellCaptured => $"{Names.Lane(e.Lane)}: {s}が1マス制圧",
            EventKind.DecoyExposed => $"{Names.Lane(e.Lane)}: {s}の部隊は囮だった{(e.Amount > 0 ? $"（{s}は{e.Amount}枚引く）" : "")}",
            EventKind.AttackSign => $"{Names.Lane(e.Lane)}: {s}の主攻の気配",
            EventKind.MainAttack => $"{Names.Lane(e.Lane)}: {s}の主攻。もう一度動く{(e.Amount > 0 ? $"（賭け金{e.Amount}、さらに{e.Amount}回動き、賭け金も戻る）" : "")}",
            EventKind.MainAttackRead => $"{Names.Lane(e.Lane)}: {s}の予備が、{foe}の主攻を迎え撃つ{(e.Amount > 0 ? $"（賭け金{e.Amount}を奪う）" : "")}",
            EventKind.PlanFunded => $"{s}の作戦費は合計{e.Amount}コイン",
            EventKind.Scouted => $"{Names.Lane(e.Lane)}: {s}が{foe}の{Names.Kind(e.Unit!.Value)}を発見",
            EventKind.FuelPushed => $"{Names.Lane(e.Lane)}: {s}が燃料投入",
            EventKind.FightersLost => $"{Names.Of(e.Zone!.Value)}{(e.Lane >= 0 ? "・" + Names.Lane(e.Lane) : "")}: {s}が戦闘機を{e.Amount}機失う",
            EventKind.AirSuperiority => $"{Names.Lane(e.Lane)}: {s}が制空権を得た",
            EventKind.BomberShotDown => $"{Names.Of(e.Zone!.Value)}: {s}の爆撃機が撃墜された",
            EventKind.BombHit => $"{Names.Of(e.Zone!.Value)}: {s}の爆撃が成功",
            _ => null
        };
        if (line != null) Console.WriteLine("  ・" + line);
    }
}
