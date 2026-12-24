namespace FogFront.Rules;

/// <summary>NPCの判断に使う重み。自己対戦で調整する。</summary>
public sealed class Brain
{
    public static readonly UnitType[] Units = [UnitType.Infantry, UnitType.Engineer, UnitType.AntiTank, UnitType.Artillery, UnitType.MediumTank, UnitType.HeavyTank];
    public static readonly Card[] Cards = Enum.GetValues<Card>().Where(Data.ForSale).ToArray();
    // 部隊ごと：基本, 敵戦車, 敵対戦車砲, 敵歩兵系, 敵砲兵, 敵塹壕, 味方の同種, 味方の前衛
    public const int F = 8;
    public double[][] Unit;
    public double[] CardBase, CardDup;
    public double[] G;
    public enum P { EcoUntil, EcoShare, Alarm, Danger, Push, Fighter0, FighterGap, Bomber0, BomberGap, RaidHome, Decoy, TrenchBias, Land, FuelFirst, FuelRest, BombValue, MainNoise, GuardNoise, PlanRear, Doubt, Pad, DecoyPay, FeintCount, SkyHold, AttrBase, AttrHit, InfBase, InfHidden, CounterBias, KindNoise, LatePush }
    public double this[P p] => G[(int)p];
    public HashSet<PlanKind> BanKinds = []; public bool? OnlyGuard; // 検証用：使わない作戦の種類と、守り方の固定（true なら反撃だけ）
    public HashSet<UnitType> BanUnits = []; public HashSet<Card> BanCards = []; public HashSet<PlaneType> BanPlanes = [];
    public bool IgnoreEnemy;   // 検証用：敵の編成を見ずに部隊を選ぶ
    public bool NoDeduction; // 検証用：支出額からの推理をしない
    public bool NoFuel, NoTrench, NoRelieve, NoTransfer, NoReassign, NoPlan, NoRecon, NoStrike;
    public bool OnlyFeints;  // 検証用：主攻を出さず、囮の気配だけを見せる

    public Brain()
    {
        Unit =
        [
            [2, -1, 1, 0, 0, -1, -0.5, -0.3],
            [1.5, -1, 1, 0, 0, 1.5, -0.8, -0.2],
            [0, 2.5, 0, -0.5, 0, 0, -2, 0],
            [1, 0.3, 0.5, 0.5, 0, 0.5, -2, 0.7],
            [2.5, 0, -1, 0.8, 0.5, 1, -0.2, 0],
            [3.5, 0.3, -1, 0.8, 0.5, 1, -0.2, 0],
        ];
        CardBase = Cards.Select(c => c switch { Card.HeavyIndustry => 9.0, Card.Factory => 6, Card.Truck => 3, Card.Reorganize => 3.5, Card.Mobilize => 3.5, Card.LaborDraft or Card.PlannedEconomy or Card.TotalWar or Card.Offensive => 4, _ => 2.0 }).ToArray();
        CardDup = Cards.Select(c => Data.CoinValue(c) > 0 ? 0.3 : 2.5).ToArray();
        G = [5, 0.5, 6, 3, 2, 0, 1, 0, 0.5, 0, 0.5, 1, 1, 6, 2, 0.5, 1, 1, 0.1, 0.1, 0, 1, 1, 1, 0, 0.5, 0, 0.5, 0, 1, 8];
    }
    Brain(Brain o)
    {
        Unit = o.Unit.Select(r => (double[])r.Clone()).ToArray();
        CardBase = (double[])o.CardBase.Clone(); CardDup = (double[])o.CardDup.Clone(); G = (double[])o.G.Clone();
        BanKinds = [.. o.BanKinds]; OnlyGuard = o.OnlyGuard;
        BanUnits = [.. o.BanUnits]; BanCards = [.. o.BanCards]; BanPlanes = [.. o.BanPlanes];
        (NoDeduction, NoFuel, IgnoreEnemy, NoTrench, NoRelieve, NoTransfer, NoReassign, NoPlan, OnlyFeints, NoRecon, NoStrike) = (o.NoDeduction, o.NoFuel, o.IgnoreEnemy, o.NoTrench, o.NoRelieve, o.NoTransfer, o.NoReassign, o.NoPlan, o.OnlyFeints, o.NoRecon, o.NoStrike);
    }
    public Brain Clone() => new(this);
    IEnumerable<double[]> Rows => Unit.Append(CardBase).Append(CardDup).Append(G);

    public Brain Mutate(Random r, double scale = 1)
    {
        var b = Clone();
        var rows = b.Rows.ToArray();
        int k = 3 + r.Next(10);
        for (int i = 0; i < k; i++)
        {
            var row = rows[r.Next(rows.Length)]; int j = r.Next(row.Length);
            double n = Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
            row[j] += n * scale * (row == b.G && j == (int)P.EcoShare ? 0.2 : row == b.G && j == (int)P.EcoUntil ? 3 : 1);
        }
        return b;
    }
    public string Save() => string.Join("\n", Rows.Select(r => string.Join(",", r.Select(x => x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)))));
    static readonly Lazy<Brain> _default = new(() =>
    {
        using var s = typeof(Brain).Assembly.GetManifestResourceStream("npc_weights.txt")!;
        using var r = new StreamReader(s);
        return Load(r.ReadToEnd());
    });
    /// <summary>自己対戦で鍛えた重み（npc_weights.txt を組み込んだもの）。</summary>
    public static Brain Default => _default.Value.Clone();

    public static Brain Load(string text)
    {
        var b = new Brain();
        foreach (var (row, line) in b.Rows.Zip(text.Trim().Split('\n')))
        {
            var xs = line.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (xs.Length > row.Length) throw new FormatException("重みの数が合いません");
            xs.CopyTo(row, 0);
        }
        return b;
    }
}

/// <summary>PlayerView だけを見て動くNPC。伏せカードの中身は、公開された支出額から推理する。</summary>
public sealed class Npc(Brain w, int seed)
{
    readonly Random _rng = new(seed);
    int _turn = -1;
    bool _ecoFirst;
    readonly int[] _scanned = [-1, -1, -1]; // このターンに解読した戦線の、直前の敵の数。減っていれば囮がいた
    int _mainTurn = -1, _main = -1;  // このターンの主攻
    int[] _others = [];              // 主攻以外の戦線。攻めやすい順

    public GameAction Decide(PlayerView v)
    {
        var need = v.Lanes.Select(l => Need(v, l)).ToArray();
        if (_turn != v.Turn)
        {
            _turn = v.Turn;
            Array.Fill(_scanned, -1);
            _ecoFirst = (v.Turn <= w[Brain.P.EcoUntil] || _rng.NextDouble() < w[Brain.P.EcoShare]) && need.Max() <= w[Brain.P.Alarm];
        }
        return Scout(v) ?? Play(v, need) ?? Defend(v) ?? Bomb(v) ?? Feint(v) ?? Swap(v) ?? Shift(v, need) ?? Reassign(v)
            ?? (_ecoFirst ? Invest(v) ?? Military(v, need) : Military(v, need) ?? Invest(v))
            ?? Fuel(v, w[Brain.P.FuelRest]) ?? Bluff(v, need) ?? Plot(v) ?? new EndTurn();
    }

    static double Gumbel(Random r) => -Math.Log(-Math.Log(Math.Clamp(r.NextDouble(), 1e-9, 1 - 1e-9)));

    /// <summary>主攻の有望さ。mine なら自分が、そうでなければ敵が攻める側。</summary>
    double Assault(PlayerView v, LaneView l, bool mine)
    {
        UnitType? Front(int i) => l.Cells[i].Unit is { } u ? Guess(v, u) : null;
        var (atk, def) = mine ? (Front(l.MyFront), Front(l.EnemyFront)) : (Front(l.EnemyFront), Front(l.MyFront));
        if (mine && atk != null && def is { } shelled && Barrage(v, l)) return Data.Attack(atk.Value, null) + 0.5 + Data.Cost(shelled) / 8.0 + 0.5 * l.MyOwned + w[Brain.P.PlanRear] * Mine(l).Sum(Data.Cost);
        double hit = atk is not { } a ? 0 : def == UnitType.AntiTank && Data.IsTank(a) ? -3 : Data.Attack(a, def) * (def is { } d ? 0.5 + Data.Cost(d) / 8.0 : 1);
        return hit + 0.5 * (mine ? l.MyOwned : l.EnemyOwned) + w[Brain.P.PlanRear] * (mine ? Mine(l).Sum(Data.Cost) : EnemyCost(v, l));
    }
    /// <summary>味方の砲兵が、敵の前線部隊を先に倒せるか。</summary>
    static bool Barrage(PlayerView v, LaneView l)
    {
        int b = l.MyFront - l.Dir;
        return v.ArtilleryFirst && b >= 0 && b < l.Cells.Length && l.Cells[b] is { Mine: true, Unit.Type: UnitType.Artillery }
            && l.Cells[l.EnemyFront].Unit is { Type: { } foe } e && e.Hp <= Data.Attack(UnitType.Artillery, foe) - (v.DugIn && l.Cells[l.EnemyFront].Trench ? Data.TrenchCover : 0);
    }
    static int EnemyCount(LaneView l) => l.Cells.Count(c => !c.Mine && c.Unit != null);

    /// <summary>作戦ターンの初めに主攻を決め、ほかの戦線に囮を用意する。</summary>
    GameAction? Feint(PlayerView v)
    {
        if (!v.CanPlan || w.NoPlan) return null;
        if (_mainTurn != v.Turn)
        {
            _mainTurn = v.Turn;
            double[] s = v.Lanes.Select(l => Assault(v, l, true) + Math.Max(0, w[Brain.P.MainNoise]) * Gumbel(_rng) - (v.Feints && Mine(l).Contains(UnitType.Decoy) ? 1 : 0)).ToArray();
            _main = ArgMax(s);
            _others = Enumerable.Range(0, Data.Lanes).Where(i => i != _main).OrderByDescending(i => s[i]).ToArray();
        }
        if (!v.Feints || w[Brain.P.Decoy] <= 0 || w.BanUnits.Contains(UnitType.Decoy) || v.Coins < 1) return null;
        if (v.Lanes[_main].Cells[v.Lanes[_main].MyFront].Unit == null) return null;
        int have = _others.Count(i => Mine(v.Lanes[i]).Contains(UnitType.Decoy));
        if (have >= Math.Round(w[Brain.P.FeintCount])) return null;
        foreach (int i in _others) if (PlaceDecoy(v, i) is { } a) return a;
        return null;
    }

    /// <summary>手番の終わりに作戦を伏せる。ほかの戦線に気配を出せないなら、見抜かれるだけなので攻めない。</summary>
    GameAction? Plot(PlayerView v) => !v.CanPlan || w.NoPlan ? null
        : new Plan(!w.OnlyFeints && (!v.Feints || _others.Any(i => Mine(v.Lanes[i]).Contains(UnitType.Decoy))) ? _main : -1, PickKind(v, v.Lanes[_main]));

    /// <summary>気配のある戦線から、敵の主攻を読む。</summary>
    GameAction? Defend(PlayerView v)
    {
        if (!v.CanGuard || w.NoPlan || !v.EnemySigns.Any(x => x)) return null;
        if (v.EnemyMain >= 0) return new Guard(v.EnemyMain, v.PlanKinds && v.EnemyKind != PlanKind.Assault);
        int lane = Enumerable.Range(0, Data.Lanes).Where(i => v.EnemySigns[i]).MaxBy(i =>
            Assault(v, v.Lanes[i], false) + Math.Max(0, w[Brain.P.GuardNoise]) * Gumbel(_rng)
            // 囮がいるとわかった戦線の気配は、偽物の見込みが高い
            - (v.Feints && (v.Lanes[i].Cells.Any(c => !c.Mine && c.Unit?.Type == UnitType.Decoy) || EnemyCount(v.Lanes[i]) < _scanned[i]) ? 20 : 0));
        return new Guard(lane, PickCounter(v, v.Lanes[lane]));
    }

    /// <summary>作戦の種類ごとの見込み（強襲、消耗、浸透）。mine なら自分が、そうでなければ敵が攻める側。</summary>
    double[] KindScores(PlayerView v, LaneView l, bool mine)
    {
        var lead = l.Cells[mine ? l.EnemyFront : l.MyFront].Unit;
        var foe = lead == null ? (UnitType?)null : Guess(v, lead);
        int hidden = l.Cells.Count(c => c.Mine != mine && c.Unit is { Revealed: false });
        double rear = mine ? l.MyOwned : l.EnemyOwned;
        double assault = Assault(v, l, mine) - 0.5 * rear - w[Brain.P.PlanRear] * (mine ? Mine(l).Sum(Data.Cost) : EnemyCost(v, l));
        double attrition = foe is { } f ? w[Brain.P.AttrBase] + w[Brain.P.AttrHit] * Data.Cost(f) * Math.Min(1, (double)Data.AttritionDamage / Math.Max(1, lead!.Hp)) : -5;
        return [assault, attrition, w[Brain.P.InfBase] + w[Brain.P.InfHidden] * hidden];
    }

    PlanKind PickKind(PlayerView v, LaneView l)
    {
        if (!v.PlanKinds) return PlanKind.Assault;
        var s = KindScores(v, l, true);
        for (int k = 0; k < s.Length; k++) s[k] = w.BanKinds.Contains((PlanKind)k) ? double.MinValue : s[k] + Math.Max(0, w[Brain.P.KindNoise]) * Gumbel(_rng);
        return (PlanKind)ArgMax(s);
    }

    /// <summary>予備ではなく反撃を選ぶか。強襲より、消耗か浸透が来そうなら選ぶ。</summary>
    bool PickCounter(PlayerView v, LaneView l)
    {
        if (!v.PlanKinds) return false;
        if (w.OnlyGuard is { } fix) return fix;
        var s = KindScores(v, l, false);
        return Math.Max(s[1], s[2]) - s[0] + w[Brain.P.CounterBias] + Math.Max(0, w[Brain.P.KindNoise]) * (Gumbel(_rng) - Gumbel(_rng)) > 0;
    }

    GameAction? PlaceDecoy(PlayerView v, int i)
    {
        var l = v.Lanes[i];
        if (!Slot(v, i, out bool rail, decoy: true) || Mine(l).Contains(UnitType.Decoy) || !v.Feints && l.Cells[l.MyFront].Unit == null || (rail ? l.RailLanding : l.Landing) == l.MyFront) return null;
        return new Produce(UnitType.Decoy, i, rail, Overpay: Math.Clamp((int)Math.Round(w[Brain.P.DecoyPay]), 0, Math.Min(Data.MaxBluff, v.Coins - 1)));
    }

    /// <summary>攻勢に向く戦線。一方的に撃たれる組み合わせは避け、敵の首都に近い戦線を優先する。</summary>
    static (double s, int i) Strike(PlayerView v, bool fuel = false)
    {
        (double s, int i) best = (0, -1);
        for (int i = 0; i < Data.Lanes; i++)
        {
            if (fuel && v.Fueled[i]) continue;
            var l = v.Lanes[i];
            if (l.Cells[l.MyFront].Unit is not { Type: { } me }) continue;
            var foe = l.Cells[l.EnemyFront].Unit?.Type;
            if (Barrage(v, l) && Data.Attack(me, null) > 0) // 砲兵が道を開け、前線の部隊はマスを攻撃する
            {
                double b = Data.Attack(me, null) + 0.5 + Data.Cost(foe!.Value) / 8.0 + 0.5 * l.MyOwned;
                if (b > best.s) best = (b, i);
                continue;
            }
            if (foe == UnitType.AntiTank && Data.IsTank(me)) continue;
            double s = Data.Attack(me, foe) * (foe is { } f ? 0.5 + Data.Cost(f) / 8.0 : 1) + 0.5 * l.MyOwned;
            if (Data.Attack(me, foe) > 0 && s > best.s) best = (s, i);
        }
        return best;
    }

    GameAction? Fuel(PlayerView v, double threshold)
    {
        if (w.NoFuel || v.FuelCost <= 0 || v.Coins < v.FuelCost) return null;
        var (s, i) = Strike(v, true);
        return i >= 0 && (s > threshold || MustAttack(v)) ? new FuelPush(i) : null;
    }
    static int Hidden(PlayerView v) => Enumerable.Range(0, Data.Lanes).MaxBy(i => v.Lanes[i].Cells.Count(c => !c.Mine && c.Unit is { Type: null }));
    static int ArgMax(double[] xs) => Array.IndexOf(xs, xs.Max());

    PlayCard Decode(PlayerView v)
    {
        int i = Suspect(v);
        _scanned[i] = Math.Max(_scanned[i], EnemyCount(v.Lanes[i]));
        return new PlayCard(Card.Decrypt, Lane: i);
    }

    /// <summary>調べる戦線。敵の気配があれば、その中で伏せカードの多い戦線を選ぶ。</summary>
    static int Suspect(PlayerView v)
    {
        var lanes = Enumerable.Range(0, Data.Lanes).Where(i => v.Feints && v.CanGuard && v.EnemySigns[i]).ToArray();
        return lanes.Length > 1 ? lanes.MaxBy(i => v.Lanes[i].Cells.Count(c => !c.Mine && c.Unit is { Type: null })) : Hidden(v);
    }

    GameAction? Scout(PlayerView v)
    {
        if (!v.CanRecon || w.NoRecon) return null;
        int i = Enumerable.Range(0, Data.Lanes).Where(k => !v.Feints || !v.EnemySigns[k])
            // 対地攻撃の前に、すぐ後ろの対戦車砲を確かめたい戦線を優先する
            .OrderByDescending(k => v.CanStrike && FlakRisk(v, v.Lanes[k]) is > 0 and < 1 ? BombWorth(v, k) : 0)
            .ThenByDescending(k => v.Lanes[k].Cells.Count(c => !c.Mine && c.Unit is { Revealed: false })).FirstOrDefault(-1);
        if (i < 0) return null;
        // 透視の検証では Type が常に見えるので、公開済みかどうかで判断する
        if (!v.Lanes[i].Cells.Any(c => !c.Mine && c.Unit is { Revealed: false })) return null;
        return new Recon(i);
    }

    GameAction? Bomb(PlayerView v)
    {
        if (!v.CanStrike || w.NoStrike) return null;
        double Worth(int k)
        {
            double risk = FlakRisk(v, v.Lanes[k]);
            return (1 - risk) * BombWorth(v, k) - risk * Data.Cost(PlaneType.Bomber);
        }
        int i = Enumerable.Range(0, Data.Lanes).MaxBy(Worth);
        return Worth(i) > 0 ? new AirStrike(i) : null;
    }

    /// <summary>対地攻撃で爆撃機が撃墜される見込み。すぐ後ろの伏せカードは、対戦車砲かもしれない。</summary>
    static double FlakRisk(PlayerView v, LaneView l)
    {
        if (!v.AntiAir) return 0;
        int back = l.EnemyFront + l.Dir;
        var rear = back >= 0 && back < l.Cells.Length ? l.Cells[back].Unit : null;
        return l.Cells[l.EnemyFront].Unit?.Type == UnitType.AntiTank || rear?.Type == UnitType.AntiTank ? 1 : rear is { Type: null } ? 0.25 : 0;
    }

    GameAction? Play(PlayerView v, double[] need)
    {
        if (v.Actions == 0 || v.HasSpent) return null;
        bool Has(Card c) => v.Hand.Contains(c);
        // 行動回数を減らさないカードから使う
        if (Has(Card.LaborDraft)) return new PlayCard(Card.LaborDraft);
        if (Has(Card.PlannedEconomy)) return new PlayCard(Card.PlannedEconomy);
        if (v.Combos && Has(Card.Rail)) return new PlayCard(Card.Rail);
        if (v.Combos && Has(Card.Decrypt)) return Decode(v);
        if (Has(Card.Offensive) && Strike(v).i is var lane && lane >= 0) return new PlayCard(Card.Offensive, Lane: lane);
        // 行動が2回以上あるなら、総力戦は最後に回す
        bool last = v.Actions == 1 || v.Hand.Count(Data.IsAction) == 1;
        if (last && Has(Card.TotalWar)) return new PlayCard(Card.TotalWar);
        if (v.Actions > 1 && Has(Card.Mobilize)) return new PlayCard(Card.Mobilize);
        if (Has(Card.Reorganize))
        {
            (Card, Card)[] upgrades = [(Card.Factory, Card.HeavyIndustry), (Card.Truck, Card.Factory), (Card.Coin1, Card.Truck)];
            if (v.Hand.Any(Data.IsBlank)) return new PlayCard(Card.Reorganize, Trash: v.Hand.First(Data.IsBlank), Gain: Card.Truck);
            foreach (var (from, to) in upgrades)
                if (Has(from) && (to == Card.Truck || v.Market.Contains(to))) return new PlayCard(Card.Reorganize, Trash: from, Gain: to);
        }
        int worst = ArgMax(need);
        if (Has(Card.Fortify))
        {
            int i = Enumerable.Range(0, Data.Lanes).MinBy(i => v.Lanes[i].Cells[v.Lanes[i].MyFront].Durability);
            if (v.Lanes[i].Cells[v.Lanes[i].MyFront].Durability <= 2) return new PlayCard(Card.Fortify, Lane: i);
        }
        if (Has(Card.Mobilize)) return new PlayCard(Card.Mobilize);
        if (Has(Card.Requisition)) return new PlayCard(Card.Requisition);
        if (v.Hand.FirstOrDefault(Data.IsBlank) is var blank && Data.IsBlank(blank)) return new PlayCard(blank);
        if (Has(Card.Decrypt))
            return Decode(v);
        if (Has(Card.WarProduction)) return new PlayCard(Card.WarProduction);
        if (Has(Card.Rail)) return new PlayCard(Card.Rail);
        return Has(Card.Fortify) ? new PlayCard(Card.Fortify, Lane: worst) : null;
    }

    GameAction? Invest(PlayerView v)
    {
        (double s, Card? c) best = (0, null);
        for (int i = 0; i < Brain.Cards.Length; i++)
        {
            var c = Brain.Cards[i];
            if (w.BanCards.Contains(c) || v.Coins < Data.Price(c) || c != Card.Truck && !v.Market.Contains(c)) continue;
            double s = w.CardBase[i] - w.CardDup[i] * v.MyDeck.Count(x => x == c);
            if (s > best.s) best = (s, c);
        }
        return best.c is { } card ? new BuyCard(card) : null;
    }

    UnitType Guess(PlayerView v, UnitView u)
    {
        if (u.Type is { } t) return t;
        if (w.NoDeduction) return UnitType.Infantry;
        var r = v.EnemyReports.FirstOrDefault(r => r.Turn == u.BornTurn);
        double avg = r.Units == 0 ? 2 : (double)r.Coins / r.Units;
        return avg >= 6.5 ? UnitType.HeavyTank : avg >= 4.5 ? UnitType.MediumTank : avg >= 3.5 ? UnitType.AntiTank : avg >= 2.75 ? UnitType.Engineer : UnitType.Infantry;
    }

    List<UnitType> Enemies(PlayerView v, LaneView l) => l.Cells.Where(c => !c.Mine && c.Unit != null).Select(c => Guess(v, c.Unit!)).ToList();
    static List<UnitType> Mine(LaneView l) => l.Cells.Where(c => c.Mine && c.Unit != null).Select(c => c.Unit!.Type!.Value).ToList();

    /// <summary>敵部隊の推定額。伏せカードは、囮や上乗せの可能性の分だけ割り引く。</summary>
    double EnemyCost(PlayerView v, LaneView l) => l.Cells.Where(c => !c.Mine && c.Unit != null)
        .Sum(c => Data.Cost(Guess(v, c.Unit!)) * (v.LastingDecoys && c.Unit!.Type == null ? 1 - Math.Clamp(w[Brain.P.Doubt], 0, 1) : 1));

    double Need(PlayerView v, LaneView l) =>
        EnemyCost(v, l) - Mine(l).Sum(Data.Cost) + 2.0 * (l.EnemyOwned - l.MyOwned);

    /// <summary>敵の前線部隊との損得。敵が先に攻撃する前提で見積もる。</summary>
    static double Duel(UnitType me, int hp, bool trench, UnitType foe, int foeHp)
    {
        if (foe == UnitType.Artillery) return Data.Attack(me, foe);
        double hit = foe == UnitType.Infantry && trench && Data.IsFoot(me) ? 0 : Data.Attack(foe, me);
        double give = Data.Attack(me, foe);
        if (me == UnitType.AntiTank && Data.IsTank(foe)) { foeHp -= Data.Attack(me, foe); if (foeHp <= 0) return Data.Cost(foe); }
        if (foeHp <= 0) return 0;
        double loss = Math.Min(1, hit / hp) * Data.Cost(me);
        return (hit >= hp ? 0 : Math.Min(1, give / foeHp) * Data.Cost(foe)) - loss;
    }

    GameAction? Swap(PlayerView v)
    {
        if (v.Transferred || w.NoRelieve || w.IgnoreEnemy) return null;
        (double gain, int lane) best = (1.5, -1);
        for (int i = 0; i < Data.Lanes; i++)
        {
            var l = v.Lanes[i]; int b = l.MyFront - l.Dir;
            if (b < 0 || b >= l.Cells.Length || !l.Cells[b].Mine) continue;
            if (l.Cells[l.MyFront].Unit is not { } f || l.Cells[b].Unit is not { } r || l.Cells[l.EnemyFront].Unit is not { Type: { } foe } e) continue;
            if (r.Type is UnitType.Artillery or UnitType.Decoy) continue;
            bool t = l.Cells[l.MyFront].Trench;
            double gain = Duel(r.Type!.Value, r.Hp, t, foe, e.Hp) - Duel(f.Type!.Value, f.Hp, t, foe, e.Hp);
            if (gain > best.gain) best = (gain, i);
        }
        return best.lane < 0 ? null : new Relieve(best.lane);
    }

    GameAction? Shift(PlayerView v, double[] need)
    {
        if (v.Transferred || w.NoTransfer) return null;
        (double gain, Transfer? t) best = (3, null);
        for (int a = 0; a < Data.Lanes; a++)
            foreach (int b in new[] { a - 1, a + 1 })
            {
                if (b < 0 || b >= Data.Lanes) continue;
                for (int i = 0; i < v.Lanes[a].Cells.Length; i++)
                {
                    var c = v.Lanes[a].Cells[i]; var to = v.Lanes[b].Cells[i];
                    if (!c.Mine || c.Unit is not { Revealed: false } || !to.Mine || to.Unit != null) continue;
                    var u = c.Unit.Type!.Value;
                    if (u == UnitType.Decoy) continue;
                    double gain = 0.5 * (need[b] - need[a] - 2 * Data.Cost(u)) + Fit(v, v.Lanes[b], u, false) - Fit(v, v.Lanes[a], u, true);
                    if (gain > best.gain) best = (gain, new Transfer(a, i, b));
                }
            }
        return best.t;
    }

    /// <summary>期限が近いのに領土で勝っていないので、マスを削れる部隊で攻めるしかない。</summary>
    static bool MustAttack(PlayerView v) => v.Finale && v.Lead <= 0;

    double Fit(PlayerView v, LaneView l, UnitType u, bool alreadyThere)
    {
        int k = Array.IndexOf(Brain.Units, u);
        if (k < 0) return 0;
        var foes = w.IgnoreEnemy ? [] : Enemies(v, l); var mine = Mine(l);
        var row = w.Unit[k];
        double[] f = [1, foes.Count(Data.IsTank), foes.Count(x => x == UnitType.AntiTank), foes.Count(Data.IsFoot), foes.Count(x => x == UnitType.Artillery),
            !w.IgnoreEnemy && l.Cells[l.EnemyFront].Trench ? 1 : 0, mine.Count(x => x == u) - (alreadyThere ? 1 : 0), mine.Count(x => x != UnitType.Artillery && x != UnitType.Decoy)];
        double s = 0;
        for (int i = 0; i < Brain.F; i++) s += row[i] * f[i];
        if (MustAttack(v)) s += w[Brain.P.LatePush] * Data.Attack(u, null) / 3.0;
        return s;
    }

    static int Planes(PlaneView[] ps, Zone z, PlaneType t) => ps.Count(p => p.Zone == z && p.Type == t);
    /// <summary>機種不明の敵機は、戦闘機の可能性が高いとみなす。</summary>
    static double EnemyFighters(PlayerView v, Zone z) => v.EnemyPlanes.Count(p => p.Zone == z && p.Type != PlaneType.Bomber) * 0.8;

    /// <summary>爆撃1回で得られる見込み。倒せる高価な敵と、味方の戦車を止めている対戦車砲を優先する。</summary>
    static double BombWorth(PlayerView v, int i)
    {
        var l = v.Lanes[i];
        if (l.EnemyOwned <= 1 || l.Cells[l.EnemyFront].Unit is not { Type: { } t } u) return 0;
        double s = Data.Cost(t) * Math.Min(1, (double)(Data.BombDamage - (v.SkyLane && v.BombCover && l.Cells[l.EnemyFront].Trench ? Data.TrenchCover : 0)) / u.Hp);
        return s + (t == UnitType.AntiTank && l.Cells[l.MyFront].Unit?.Type is { } me && Data.IsTank(me) ? 4 : 0);
    }

    int BombLane(PlayerView v) => Enumerable.Range(0, Data.Lanes)
        .MaxBy(i => 2 * BombWorth(v, i) + 3 * _rng.NextDouble() + v.Lanes[i].MyOwned + (v.MyPlanes.Any(p => p.Type == PlaneType.Bomber && p.Zone == Zone.Battlefield && p.Lane == i) ? -4 : 0));

    /// <summary>守る戦線。前線の高価な部隊を優先し、読まれないように揺らぎを混ぜる。</summary>
    int GuardLane(PlayerView v) => Enumerable.Range(0, Data.Lanes).MaxBy(i =>
        (v.Lanes[i].Cells[v.Lanes[i].MyFront].Unit?.Type is { } t && v.Lanes[i].MyOwned > 1 ? Data.Cost(t) : 0) + 3 * _rng.NextDouble()
        - 6 * v.MyPlanes.Count(p => p.Type == PlaneType.Fighter && p.Zone == Zone.Battlefield && p.Lane == i));

    double Gap(PlayerView v, Zone z) => v.EnemyPlanes.Count(p => p.Zone == z) - Planes(v.MyPlanes, z, PlaneType.Fighter);

    Zone FighterZone(PlayerView v)
    {
        Zone home = Data.Home(v.Me), foe = Data.Home(Game.Other(v.Me));
        double Value(Zone z) => Gap(v, z) + (z == Zone.Battlefield ? 0.5 : z == home ? 0.2 : Planes(v.MyPlanes, foe, PlaneType.Bomber) > 0 ? 0.3 : -5);
        return Enum.GetValues<Zone>().MaxBy(Value);
    }

    GameAction? Reassign(PlayerView v)
    {
        if (!v.Air || v.SkyLane || v.PlaneMoved || w.NoReassign) return null;
        var best = FighterZone(v);
        for (int i = 0; i < v.MyPlanes.Length; i++)
        {
            var p = v.MyPlanes[i];
            if (p.Type == PlaneType.Fighter && p.Zone != best && Gap(v, best) - Gap(v, p.Zone) >= 2) return new MovePlane(i, best, best == Zone.Battlefield ? GuardLane(v) : 0);
            if (p.Type == PlaneType.Bomber && p.Zone == Zone.Battlefield && v.Lanes[p.Lane].Cells[v.Lanes[p.Lane].EnemyFront].Unit == null)
            {
                int lane = BombLane(v);
                if (lane != p.Lane && v.Lanes[lane].Cells[v.Lanes[lane].EnemyFront].Unit != null) return new MovePlane(i, Zone.Battlefield, lane);
            }
        }
        return null;
    }

    GameAction? Air(PlayerView v)
    {
        if (!v.Air || v.PlaneBuilt || v.MyPlanes.Length >= Data.MaxPlanes) return null;
        if (v.SkyLane)
        {
            int mine = v.MyPlanes.Count(p => p.Type == PlaneType.Fighter), bombers = v.MyPlanes.Length - mine;
            double f = w[Brain.P.Fighter0] + w[Brain.P.FighterGap] * (v.EnemyPlanes.Length - mine) + w[Brain.P.SkyHold] * (mine == 0 ? Data.MaxSky - v.Sky : 0);
            double b = w[Brain.P.Bomber0] - w[Brain.P.BomberGap] * (Data.StrikeSky - v.Sky) + w[Brain.P.BombValue] * (Enumerable.Range(0, Data.Lanes).Max(i => (1 - FlakRisk(v, v.Lanes[i])) * BombWorth(v, i)) - Data.Cost(PlaneType.Bomber)) - 6 * bombers;
            bool okF = v.Coins >= v.FighterCost && !w.BanPlanes.Contains(PlaneType.Fighter) && f > w[Brain.P.Land];
            bool okB = v.Coins >= Data.Cost(PlaneType.Bomber) && !w.BanPlanes.Contains(PlaneType.Bomber) && b > w[Brain.P.Land];
            if (okB && (!okF || b >= f)) return new ProducePlane(PlaneType.Bomber, Zone.Battlefield);
            return okF ? new ProducePlane(PlaneType.Fighter, Zone.Battlefield) : null;
        }
        var fz = FighterZone(v);
        Zone foeHome = Data.Home(Game.Other(v.Me));
        bool raid = w[Brain.P.RaidHome] + _rng.NextDouble() - 0.5 > 0 && Planes(v.MyPlanes, foeHome, PlaneType.Bomber) == 0;
        var bz = raid ? foeHome : Zone.Battlefield;
        double fighter = w[Brain.P.Fighter0] + w[Brain.P.FighterGap] * Gap(v, fz);
        double bomber = w[Brain.P.Bomber0] - w[Brain.P.BomberGap] * (EnemyFighters(v, bz) - Planes(v.MyPlanes, bz, PlaneType.Fighter)) - Planes(v.MyPlanes, bz, PlaneType.Bomber);
        bomber += w[Brain.P.BombValue] * (raid ? 2 : BombWorth(v, BombLane(v)) - Data.Cost(PlaneType.Bomber));
        bool cf = v.Coins >= Data.Cost(PlaneType.Fighter) && !w.BanPlanes.Contains(PlaneType.Fighter) && fighter > w[Brain.P.Land];
        bool cb = v.Coins >= Data.Cost(PlaneType.Bomber) && !w.BanPlanes.Contains(PlaneType.Bomber) && bomber > w[Brain.P.Land];
        if (cb && (!cf || bomber >= fighter)) return new ProducePlane(PlaneType.Bomber, bz, BombLane(v));
        return cf ? new ProducePlane(PlaneType.Fighter, fz, fz == Zone.Battlefield ? GuardLane(v) : 0) : null;
    }

    GameAction? Military(PlayerView v, double[] need)
    {
        if (!v.TrenchDug && !w.NoTrench && v.Coins >= Data.TrenchCost)
            for (int i = 0; i < Data.Lanes; i++)
            {
                var l = v.Lanes[i];
                if (l.Cells[l.MyFront] is { Trench: false, Unit.Type: UnitType.Infantry or UnitType.Engineer }
                    && l.Cells[l.EnemyFront].Unit?.Type == UnitType.Infantry && w[Brain.P.TrenchBias] > 0)
                    return new DigTrench(i, l.MyFront);
                if (v.ArtilleryFirst && v.DugIn && l.Cells[l.MyFront] is { Trench: false, Unit: { Type: UnitType.AntiTank, Hp: 3 } } && w[Brain.P.TrenchBias] > 0)
                    return new DigTrench(i, l.MyFront); // 砲撃に1発耐えさせる
            }

        if ((Fuel(v, w[Brain.P.FuelFirst]) ?? Air(v)) is { } first) return first;

        if (!v.CanRecruit) return null;
        bool danger = need.Max() > w[Brain.P.Danger];
        foreach (int i in Enumerable.Range(0, Data.Lanes).OrderByDescending(i => danger ? need[i] : v.Lanes[i].MyOwned * w[Brain.P.Push] - need[i] * 0.5 + _rng.NextDouble()))
        {
            var l = v.Lanes[i];
            if (!Slot(v, i, out bool rail)) continue;
            int off = v.DiscountReady ? Data.WarProductionDiscount : 0;
            var pick = Brain.Units.Where(u => !w.BanUnits.Contains(u) && Math.Max(1, Data.Cost(u) - off) <= v.Coins)
                .Select(u => (u: (UnitType?)u, s: Fit(v, l, u, false) + _rng.NextDouble() * 0.5)).DefaultIfEmpty((null, 0)).MaxBy(x => x.s);
            if (pick.u is { } t && pick.s > -3)
            {
                int left = v.Coins - Math.Max(1, Data.Cost(t) - off);
                int pad = v.LastingDecoys && w[Brain.P.Pad] > 0 && _rng.NextDouble() < w[Brain.P.Pad] ? Math.Clamp(left, 0, 3) : 0; // 本物を高く見せる
                return new Produce(t, i, rail, v.DiscountReady, pad);
            }
        }
        return null;
    }

    static bool Slot(PlayerView v, int i, out bool rail, bool decoy = false)
    {
        var l = v.Lanes[i];
        rail = false;
        if ((decoy && v.Feints ? v.DecoyInLane : v.ProducedInLane)[i]) return false;
        rail = v.RailReady && l.RailLanding >= 0;
        return rail || l.Landing >= 0;
    }

    /// <summary>余ったコインで囮を出し、高価な部隊に見せかける。</summary>
    GameAction? Bluff(PlayerView v, double[] need)
    {
        if (v.Coins < 1 || w[Brain.P.Decoy] <= 0 || w.BanUnits.Contains(UnitType.Decoy) || v.Turn < 3) return null;
        if (v.LastingDecoys)
        {
            // 前線に本物がいて、まだ囮のない戦線に置く。どこに置くかは読まれないよう揺らす
            foreach (int i in Enumerable.Range(0, Data.Lanes).OrderBy(_ => _rng.Next()))
                if (PlaceDecoy(v, i) is { } a) return a;
            return null;
        }
        foreach (int i in Enumerable.Range(0, Data.Lanes).OrderBy(i => need[i]))
            if (Slot(v, i, out _) && v.Lanes[i].Landing >= 0 && Mine(v.Lanes[i]).Count <= 1 && v.Lanes[i].Landing != v.Lanes[i].MyFront)
                return new Produce(UnitType.Decoy, i, Overpay: Math.Min(Data.MaxBluff, v.Coins - 1));
        return null;
    }
}
