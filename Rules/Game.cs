namespace FogFront.Rules;

public sealed class PlayerState
{
    public List<Card> Draw = [], Hand = [], Discard = [], InPlay = []; // 使ったカードはターン終了まで場に残る（同じターンに引き直せない）
    public List<SpendReport> Reports = [];
    public List<Purchase> Purchases = [];
    public List<Aircraft> Planes = [];
    public int Spent, Bonus;
    public bool PlaneBuilt, PlaneMoved, ReconDone, StrikeDone, TrenchDug, Transferred, RailReady, DiscountReady;
    public bool[] ProducedInLane = new bool[Data.Lanes], DecoyInLane = new bool[Data.Lanes], Fueled = new bool[Data.Lanes];
    public int UnitCoins, UnitCount, Manpower;
    public int Actions = 1, ActionsPlayed; // 残りの行動回数と、このターンに使った枚数
    public double IncomeScale = 1;
    public bool LastLevy;
    public int Main = -1, Guard = -1; // 伏せた主攻と予備（-1 はなし）
    public PlanKind Kind; public bool Counter; // 伏せた作戦の種類と、予備ではなく反撃を選んだか
    public bool Planned, Pending;     // このターンに作戦を決めた、結果待ちの作戦がある
    public bool[] Signs = new bool[Data.Lanes]; // 相手に見える気配
    public bool CanRecruit => Manpower > 0 || !LastLevy;
    public int Coins => (int)(Hand.Sum(Data.CoinValue) * IncomeScale) + Bonus - Spent;
    public PlayerState Copy()
    {
        var c = (PlayerState)MemberwiseClone();
        c.Draw = [.. Draw]; c.Hand = [.. Hand]; c.Discard = [.. Discard]; c.InPlay = [.. InPlay];
        c.Reports = [.. Reports]; c.Purchases = [.. Purchases];
        c.Planes = Planes.Select(p => new Aircraft(p.Type, p.Zone, p.Lane) { Hp = p.Hp, Revealed = p.Revealed }).ToList();
        c.ProducedInLane = [.. ProducedInLane]; c.DecoyInLane = [.. DecoyInLane]; c.Fueled = [.. Fueled]; c.Signs = [.. Signs];
        return c;
    }
    public IEnumerable<Card> AllCards => Draw.Concat(Hand).Concat(Discard).Concat(InPlay);
}

public sealed class IllegalActionException(string m) : Exception(m);

public sealed class Game
{
    public Config Config { get; }
    public Lane[] Lanes { get; }
    public PlayerState[] Players { get; } = [new(), new()]; // 両者の全情報。画面には PlayerView を使う
    public List<Card> MarketDeck { get; }
    public List<Card> Market { get; } = [];
    public Nation Current { get; private set; }
    public int Turn { get; private set; } = 1;
    public Nation? Winner { get; private set; }
    public bool Stalemate { get; private set; }
    int _sky; // 制空権。正ならドイツ、負ならソ連が優勢
    public bool Over => Winner != null || Stalemate;
    public event Action<Nation, int>? Captured;               // 制圧した側、戦線
    public event Action<Nation, UnitType>? Killed;   // 倒した側、対象
    public event Action<Nation, Zone>? Bombed;
    /// <summary>公開された出来事の記録。画面は前回読んだ位置から後ろを演出に使う。</summary>
    public List<GameEvent> Log { get; } = [];
    /// <summary>適用済みの行動。Seed と Config があれば試合を再現できる。</summary>
    public List<GameAction> History { get; } = [];
    public int Seed { get; }
    readonly Random _rng;

    public Game(Config config, int seed)
    {
        Config = config;
        Seed = seed;
        _rng = new Random(seed);
        Lanes = Enumerable.Range(0, Data.Lanes).Select(_ => new Lane(config)).ToArray();
        MarketDeck = Data.MarketDeck(config.Combos, config.Offensive);
        Shuffle(MarketDeck);
        Refill();
        foreach (var s in new[] { Nation.Germany, Nation.Soviet })
        {
            var p = Players[(int)s];
            p.IncomeScale = config.IncomeScale;
            p.Manpower = config.Manpower[(int)s];
            p.Draw = Data.StartingDeck(s);
            Shuffle(p.Draw);
            DrawHand(p);
        }
        Current = config.First;
        Emit(Current, EventKind.TurnStarted);
    }

    void Emit(Nation s, EventKind k, int lane = -1, int cell = -1, UnitType? unit = null, Card? card = null, Zone? zone = null, int amount = 0) =>
        Log.Add(new GameEvent(Turn, s, k, lane, cell, unit, card, zone, amount));

    /// <summary>同じ乱数と行動から、今と同じ状態の別の試合を作る。</summary>
    public Game Replay()
    {
        var g = new Game(Config, Seed);
        foreach (var a in History) g.Apply(a);
        return g;
    }

    Game(Game o)
    {
        Config = o.Config; Seed = o.Seed;
        _rng = new Random(0); // 判定専用の写しなので、引く札は本物と一致しない
        Lanes = o.Lanes.Select(l => l.Copy(o.Config)).ToArray();
        Players = o.Players.Select(p => p.Copy()).ToArray();
        MarketDeck = [.. o.MarketDeck]; Market = [.. o.Market];
        _sky = o._sky;
        (Current, Turn, Winner, Stalemate) = (o.Current, o.Turn, o.Winner, o.Stalemate);
    }
    Game Copy() => new(this);

    /// <summary>この行動ができない理由。できるなら null。試合の状態は変えない。</summary>
    public string? WhyNot(GameAction action) => WhyNot([action])[0];

    /// <summary>複数の行動をまとめて判定する（1つずつ呼ぶより速い）。</summary>
    public string?[] WhyNot(IReadOnlyList<GameAction> actions)
    {
        var result = new string?[actions.Count];
        Game? copy = null;
        for (int i = 0; i < actions.Count; i++)
        {
            copy ??= Copy();
            try { copy.Apply(actions[i]); copy = null; }
            catch (IllegalActionException e) { result[i] = e.Message; }
        }
        return result;
    }

    public static Nation Other(Nation s) => s == Nation.Germany ? Nation.Soviet : Nation.Germany;

    public void Apply(GameAction action)
    {
        if (Over) throw new IllegalActionException("試合は終了しています");
        var p = Players[(int)Current];
        switch (action)
        {
            case PlayCard a: Play(p, a); break;
            case BuyCard a: Buy(p, a.Card); break;
            case Produce a: DoProduce(p, a); break;
            case ProducePlane a: DoProducePlane(p, a); break;
            case MovePlane a: DoMovePlane(p, a); break;
            case DigTrench a: Dig(p, a); break;
            case FuelPush a: DoFuel(p, a); break;
            case Relieve a: DoRelieve(p, a); break;
            case Transfer a: DoTransfer(p, a); break;
            case Plan a: DoPlan(p, a); break;
            case Guard a: DoGuard(p, a); break;
            case Recon a: DoRecon(p, a); break;
            case AirStrike a: DoAirStrike(p, a); break;
            case EndTurn: DoEndTurn(p); break;
            default: throw new IllegalActionException("不明な行動です");
        }
        History.Add(action);
    }

    int MaxDurability(Lane l, Cell c) => c == l.Cells[l.Capital(Nation.Germany)] || c == l.Cells[l.Capital(Nation.Soviet)] ? Config.CapitalDurability : Config.Durability;

    static void Need(bool ok, string why) { if (!ok) throw new IllegalActionException(why); }
    static void Pay(PlayerState p, int cost) { Need(p.Coins >= cost, "コインが足りません"); p.Spent += cost; }

    void Play(PlayerState p, PlayCard a)
    {
        Need(a.Lane >= 0 && a.Lane < Lanes.Length, "戦線の指定が不正です");
        Need(p.Actions > 0, "行動回数が残っていません");
        Need(p.Spent == 0, "行動カードは支出の前に使います");
        Need(Data.IsAction(a.Card) && p.Hand.Contains(a.Card), "使えないカードです");
        if (a.Card == Card.Reorganize)
        {
            Need(a.Trash is { } t && p.Hand.Count(c => c == t) > (t == Card.Reorganize ? 1 : 0), "破棄する札が手札にありません");
            Need(a.Gain is { } g && (g == Card.Truck || Market.Contains(g)) && Data.Price(g) <= Data.Worth(a.Trash!.Value) + Data.ReorganizeStep, "その札は得られません");
            p.Hand.Remove(a.Trash!.Value);
            if (a.Gain != Card.Truck) { Market.Remove(a.Gain!.Value); Refill(); }
            p.Discard.Add(a.Gain!.Value);
            Gained(p, a.Gain!.Value);
        }
        Emit(Current, EventKind.CardPlayed, card: a.Card);
        p.Actions--;
        p.ActionsPlayed++;
        p.Hand.Remove(a.Card);
        if (!Data.IsBlank(a.Card)) p.InPlay.Add(a.Card); // 何も生まない札はプレイすると消える
        if (a.Card == Card.Rail) { p.RailReady = true; DrawTo(p, p.Hand.Count + 1); }
        if (a.Card == Card.WarProduction) p.DiscountReady = true;
        if (a.Card == Card.Requisition) p.Bonus += Data.RequisitionCoins;
        if (a.Card == Card.LaborDraft) { p.Actions += 2; DrawTo(p, p.Hand.Count + 1); }
        if (a.Card == Card.PlannedEconomy) { p.Actions++; p.Bonus++; DrawTo(p, p.Hand.Count + 1); }
        if (a.Card == Card.TotalWar) p.Bonus += 2 + (p.ActionsPlayed - 1); // 先に使った行動カード1枚ごとに+1
        if (Config.Combos && (a.Card is Card.Rail or Card.Decrypt)) p.Actions++;
        if (a.Card == Card.Offensive) ResolveLane(Current, a.Lane); // その戦線をもう一度動かす
        if (a.Card == Card.Mobilize) DrawTo(p, p.Hand.Count + 3);
        if (a.Card == Card.Decrypt)
        {
            foreach (var c in Lanes[a.Lane].Cells.Where((_, i) => Lanes[a.Lane].Owns(Other(Current), i))) if (c.Unit != null) c.Unit.Revealed = true;
            DrawTo(p, p.Hand.Count + 2);
            RevealFronts();
        }
        if (a.Card == Card.Fortify)
        {
            var c = Lanes[a.Lane].Cells[Lanes[a.Lane].Front(Current)];
            c.Durability = Math.Min(MaxDurability(Lanes[a.Lane], c), c.Durability + Data.FortifyRepair);
            c.Trench = true;
            DrawTo(p, p.Hand.Count + 1);
        }
    }

    void Gained(PlayerState p, Card c)
    {
        p.Purchases.Add(new Purchase(Turn, c));
        Emit(Current, EventKind.CardBought, card: c);
    }

    void Buy(PlayerState p, Card c)
    {
        Need(c == Card.Truck || Market.Contains(c), "市場にありません");
        Pay(p, Data.Price(c));
        if (c != Card.Truck) { Market.Remove(c); Refill(); }
        p.Discard.Add(c);
        Gained(p, c);
    }

    void DoProduce(PlayerState p, Produce a)
    {
        Need(a.Lane >= 0 && a.Lane < Lanes.Length, "戦線の指定が不正です");
        var lane = Lanes[a.Lane];
        // 囮は本物とは別に、1戦線につき1ターン1体まで作れる
        var made = Config.Feints && a.Type == UnitType.Decoy ? p.DecoyInLane : p.ProducedInLane;
        Need(!made[a.Lane], "1戦線につき1ターン1体です");
        Need(!a.UseRail || p.RailReady, "鉄道輸送がありません");
        Need(!a.UseDiscount || p.DiscountReady, "戦時生産がありません");
        int pos = lane.Landing(Current, a.UseRail);
        Need(pos >= 0, "届け先が空いていません");
        Need(a.Type == UnitType.Decoy || p.CanRecruit, "人的資源が尽きた後は1ターン1体だけです");
        int cost = Math.Max(1, Data.Cost(a.Type) - (a.UseDiscount ? Data.WarProductionDiscount : 0));
        Need(a.Overpay == 0 || Config.LastingDecoys || a.Type == UnitType.Decoy, "上乗せは囮だけです");
        Need(a.Overpay >= 0 && a.Overpay <= Data.MaxBluff, $"上乗せは{Data.MaxBluff}コインまでです");
        cost += a.Overpay;
        Pay(p, cost);
        if (a.Type != UnitType.Decoy)
        {
            if (p.Manpower > 0) p.Manpower--; else p.LastLevy = true;
        }
        lane.Cells[pos].Unit = new Unit(a.Type, Turn);
        if (!Config.DugIn && a.Type == UnitType.AntiTank) lane.Cells[pos].Unit!.Hp = 1;
        made[a.Lane] = true;
        p.UnitCoins += cost;
        p.UnitCount++;
        RevealFronts();
    }

    void DoProducePlane(PlayerState p, ProducePlane a)
    {
        Need(Config.Air, "航空領域は無効です");
        Need(!p.PlaneBuilt, "航空機の生産は1ターン1機です");
        Need(p.Planes.Count < Data.MaxPlanes, "航空機は6機までです");
        Need(a.Lane >= 0 && a.Lane < Lanes.Length, "戦線の指定が不正です");
        Need(!Config.SkyLane || a.Zone == Zone.Battlefield && a.Lane == 0, "航空機は空の戦線へ送ります");
        Pay(p, PlaneCost(Current, a.Type));
        // 空の戦線では、戦闘機が爆撃機の前に入る
        int at = Config.SkyLane && a.Type == PlaneType.Fighter ? p.Planes.TakeWhile(x => x.Type == PlaneType.Fighter).Count() : p.Planes.Count;
        p.Planes.Insert(at, new Aircraft(a.Type, a.Zone, a.Lane));
        p.PlaneBuilt = true;
    }

    /// <summary>s から見た制空権の段階（負なら敵が優勢）。</summary>
    public int Sky(Nation s) => s == Nation.Germany ? _sky : -_sky;
    /// <summary>空で押されている側は、戦闘機を安く作れる。</summary>
    public int PlaneCost(Nation s, PlaneType t) => Data.Cost(t) - (Config.SkyLane && t == PlaneType.Fighter && Sky(s) < 0 ? Data.SkyDiscount : 0);

    void ShiftSky(Nation toward)
    {
        int next = Math.Clamp(_sky + (toward == Nation.Germany ? 1 : -1), -Data.MaxSky, Data.MaxSky);
        if (next == _sky) return;
        _sky = next;
        Emit(toward, EventKind.SkyShifted, amount: Sky(toward));
    }

    /// <summary>
    /// 空の戦線。双方に航空機がいれば、手番側の先頭が敵の先頭を攻撃し、撃墜すると制空権が1段階動く。
    /// 敵機がいなければ、戦闘機のいる側へ1段階動く。戦闘機のいない側の優勢は、1段階ずつ失われる。
    /// </summary>
    void SkyPhase(Nation s)
    {
        var me = Players[(int)s]; var foe = Players[1 - (int)s];
        bool fighter = me.Planes.Any(x => x.Type == PlaneType.Fighter);
        if (me.Planes.Count > 0 && foe.Planes.Count > 0)
        {
            Aircraft a = me.Planes[0], b = foe.Planes[0];
            a.Revealed = b.Revealed = true;
            b.Hp -= Data.Attack(a.Type);
            if (b.Hp > 0) return;
            foe.Planes.RemoveAt(0);
            Emit(Other(s), b.Type == PlaneType.Bomber ? EventKind.BomberShotDown : EventKind.FightersLost, zone: Zone.Battlefield, amount: 1);
            ShiftSky(s);
        }
        else if (fighter) ShiftSky(s);
        else if (Sky(s) > 0) ShiftSky(Other(s));
    }

    void DoRecon(PlayerState p, Recon a)
    {
        Need(Config.Air && Config.SkyLane, "空の戦線は無効です");
        Need(a.Lane >= 0 && a.Lane < Lanes.Length, "戦線の指定が不正です");
        Need(!p.ReconDone, "偵察は1ターン1回です");
        Need(Sky(Current) >= 1, "制空権がありません");
        var lane = Lanes[a.Lane]; var foe = Other(Current);
        Need(!Config.Feints || !Players[(int)foe].Signs[a.Lane], "気配が出ている戦線は、偽装が厳重で偵察できません"); // 主攻と囮の読み合いを守る
        int i = lane.Front(foe);
        while (lane.Owns(foe, i) && lane.Cells[i].Unit is not { Revealed: false }) i -= Lane.Dir(foe);
        Need(lane.Owns(foe, i), "その戦線に伏せカードがありません");
        lane.Cells[i].Unit!.Revealed = true;
        p.ReconDone = true;
        Emit(Current, EventKind.Recon, a.Lane);
        RevealFronts();
    }

    void DoAirStrike(PlayerState p, AirStrike a)
    {
        Need(Config.Air && Config.SkyLane, "空の戦線は無効です");
        Need(a.Lane >= 0 && a.Lane < Lanes.Length, "戦線の指定が不正です");
        Need(!p.StrikeDone, "対地攻撃は1ターン1回です");
        Need(Sky(Current) >= Data.StrikeSky, $"制空権が{Data.StrikeSky}段階必要です");
        var bomber = p.Planes.FirstOrDefault(x => x.Type == PlaneType.Bomber);
        Need(bomber != null, "爆撃機がいません");
        Need(HasTarget(Current, new Aircraft(PlaneType.Bomber, Zone.Battlefield, a.Lane)), "攻撃できる部隊がいません");
        bomber!.Revealed = true;
        p.StrikeDone = true;
        var lane = Lanes[a.Lane]; var foe = Other(Current);
        int front = lane.Front(foe);
        // 対空射撃：爆撃機は失われ、攻撃も届かない。伏せていた対戦車砲は公開される
        var gun = Config.AntiAir ? new[] { front, front - Lane.Dir(foe) }.Where(i => lane.Owns(foe, i)).Select(i => lane.Cells[i].Unit).FirstOrDefault(u => u?.Type == UnitType.AntiTank) : null;
        if (gun != null)
        {
            gun.Revealed = true;
            p.Planes.Remove(bomber);
            Emit(Current, EventKind.BomberShotDown, a.Lane, zone: Zone.Battlefield);
            return;
        }
        Emit(Current, EventKind.BombHit, a.Lane, zone: Zone.Battlefield);
        Damage(Current, lane, Data.BombDamage - (Config.BombCover && lane.Cells[front].Trench ? Data.TrenchCover : 0), ranged: true);
        Bombed?.Invoke(Current, Zone.Battlefield);
    }

    void DoMovePlane(PlayerState p, MovePlane a)
    {
        Need(!Config.SkyLane, "空の戦線では転属できません");
        Need(!p.PlaneMoved, "転属は1ターン1機です");
        Need(a.Index >= 0 && a.Index < p.Planes.Count && a.Lane >= 0 && a.Lane < Lanes.Length, "指定が不正です");
        (p.Planes[a.Index].Zone, p.Planes[a.Index].Lane) = (a.Zone, a.Lane);
        p.PlaneMoved = true;
    }

    void Dig(PlayerState p, DigTrench a)
    {
        Need(a.Lane >= 0 && a.Lane < Lanes.Length, "戦線の指定が不正です");
        var lane = Lanes[a.Lane];
        Need(!p.TrenchDug, "塹壕は1ターン1つです");
        Need(lane.Owns(Current, a.Cell) && !lane.Cells[a.Cell].Trench, "塹壕を掘れません");
        Pay(p, Data.TrenchCost);
        lane.Cells[a.Cell].Trench = true;
        Emit(Current, EventKind.TrenchDug, a.Lane, a.Cell);
        p.TrenchDug = true;
    }

    void DoTransfer(PlayerState p, Transfer a)
    {
        Need(a.FromLane >= 0 && a.FromLane < Lanes.Length && a.ToLane >= 0 && a.ToLane < Lanes.Length, "戦線の指定が不正です");
        var from = Lanes[a.FromLane]; var to = Lanes[a.ToLane];
        Need(!p.Transferred, "転進は1ターン1体です");
        Need(Math.Abs(a.FromLane - a.ToLane) == 1, "隣の戦線だけに移せます");
        Need(from.Owns(Current, a.Cell) && from.Cells[a.Cell].Unit is { Revealed: false }, "伏せた部隊だけ移せます");
        Need(to.Owns(Current, a.Cell) && to.Cells[a.Cell].Unit == null, "移動先が空いていません");
        to.Cells[a.Cell].Unit = from.Cells[a.Cell].Unit;
        from.Cells[a.Cell].Unit = null;
        p.Transferred = true;
        RevealFronts();
    }

    /// <summary>s が相手より多く持つ領土のマス数。期限を過ぎると、これで勝敗が決まる。</summary>
    public int Lead(Nation s) => Lanes.Sum(l => l.Owned(s) - l.Owned(Other(s)));
    /// <summary>期限が近く（または過ぎていて）、燃料投入が半額になる時期か。</summary>
    public bool Finale => Config.JudgeTurn > 0 && Turn > Config.JudgeTurn - Config.FinaleTurns;
    public int FuelCost => Finale ? Config.FuelCost / 2 : Config.FuelCost;

    void DoFuel(PlayerState p, FuelPush a)
    {
        Need(Config.FuelCost > 0, "燃料投入は無効です");
        Need(a.Lane >= 0 && a.Lane < Lanes.Length && !p.Fueled[a.Lane], "燃料投入は、各戦線1ターン1回です");
        Need(Lanes[a.Lane].Cells[Lanes[a.Lane].Front(Current)].Unit != null, "前線に部隊がいません");
        Pay(p, FuelCost);
        p.Fueled[a.Lane] = true;
        Emit(Current, EventKind.FuelPushed, a.Lane);
        ResolveLane(Current, a.Lane);
    }

    /// <summary>いま作戦を選べるターンか（選び終えたかは問わない）。</summary>
    public bool IsPlanTurn => Config.PlanInterval > 0 && Turn % Config.PlanInterval == 0;

    void DoPlan(PlayerState p, Plan a)
    {
        Need(Config.PlanInterval > 0, "作戦は無効です");
        Need(IsPlanTurn, $"作戦は{Config.PlanInterval}ターンごとです");
        Need(!p.Planned, "作戦はもう決めています");
        Need(a.Main >= -1 && a.Main < Lanes.Length, "戦線の指定が不正です");
        Need(Enum.IsDefined(a.Kind) && (Config.PlanKinds || a.Kind == PlanKind.Assault), "その種類の作戦は選べません");
        (p.Main, p.Kind, p.Planned, p.Pending) = (a.Main, a.Kind, true, true);
        for (int i = 0; i < Lanes.Length; i++)
        {
            p.Signs[i] = !Config.Feints || i == a.Main || DecoyCell(Current, i) != null;
            if (p.Signs[i]) Emit(Current, EventKind.AttackSign, i);
        }
    }

    void DoGuard(PlayerState p, Guard a)
    {
        Need(Players[1 - (int)Current].Pending, "敵の作戦がありません");
        Need(p.Guard < 0, "予備はもう決めています");
        Need(a.Lane >= 0 && a.Lane < Lanes.Length, "戦線の指定が不正です");
        Need(Config.PlanKinds || !a.Counter, "反撃は無効です");
        (p.Guard, p.Counter) = (a.Lane, a.Counter);
    }

    /// <summary>その戦線で、最も前線に近い自分の囮がいるマス。</summary>
    Cell? DecoyCell(Nation s, int li)
    {
        var l = Lanes[li];
        for (int i = l.Front(s); l.Owns(s, i); i -= Lane.Dir(s)) if (l.Cells[i].Unit?.Type == UnitType.Decoy) return l.Cells[i];
        return null;
    }

    void DoRelieve(PlayerState p, Relieve a)
    {
        Need(a.Lane >= 0 && a.Lane < Lanes.Length, "戦線の指定が不正です");
        var lane = Lanes[a.Lane];
        int f = lane.Front(Current), b = f - Lane.Dir(Current);
        Need(!p.Transferred, "転進・交代は合わせて1ターン1回です");
        Need(lane.Owns(Current, b) && lane.Cells[b].Unit != null && lane.Cells[f].Unit != null, "交代できる部隊がいません");
        (lane.Cells[f].Unit, lane.Cells[b].Unit) = (lane.Cells[b].Unit, lane.Cells[f].Unit);
        p.Transferred = true;
        RevealFronts();
    }

    void DoEndTurn(PlayerState p)
    {
        p.Reports.Add(new SpendReport(Turn, p.UnitCoins, p.UnitCount));
        p.Discard.AddRange(p.InPlay);
        p.InPlay.Clear();
        p.Discard.AddRange(p.Hand);
        p.Hand.Clear();
        DrawHand(p);
        p.Spent = p.Bonus = p.UnitCoins = p.UnitCount = 0;
        p.Planned = p.LastLevy = p.PlaneBuilt = p.PlaneMoved = p.ReconDone = p.StrikeDone = p.TrenchDug = p.Transferred = p.RailReady = p.DiscountReady = false;
        Array.Clear(p.ProducedInLane);
        Array.Clear(p.DecoyInLane);
        Array.Clear(p.Fueled);
        p.Actions = 1;
        p.ActionsPlayed = 0;
        Current = Other(Current);
        if (Current == Config.First)
        {
            Turn++;
            if (Config.JudgeTurn > 0 && Turn > Config.JudgeTurn && Lead(Nation.Germany) != 0)
            {
                Winner = Lead(Nation.Germany) > 0 ? Nation.Germany : Nation.Soviet;
                Emit(Winner.Value, EventKind.GameWon, amount: 1);
                return;
            }
            if (Turn > Config.MaxTurns) { Stalemate = true; return; }
        }
        Emit(Current, EventKind.TurnStarted);
        AutoResolve(Current);
    }

    /// <summary>手番側だけが動く：航空 → 戦線ごとに 制圧 → 前進 → 攻撃 → 突破。</summary>
    void AutoResolve(Nation s)
    {
        Players[(int)s].Bonus = Config.MobilizationCoins * Lanes.Sum(l => l.Owned(s) == 1 ? 2 : l.Owned(s) == 2 ? 1 : 0);
        if (Config.Air && Config.SkyLane) SkyPhase(s);
        else if (Config.Air) AirPhase(s);
        for (int li = 0; li < Lanes.Length && Winner == null; li++) ResolveLane(s, li);
        if (Winner == null) MainAttack(s);
        foreach (var l in Lanes) l.Pinned[(int)s] = false; // 足止めは自動処理の間だけ。攻勢や燃料投入なら動ける
    }

    /// <summary>前のターンに伏せた主攻の結果。偽の気配を出していた囮は、ここで役目を終えて消える。読まれなければその戦線がもう一度動き、読まれたら先頭の部隊が撃たれる。</summary>
    void MainAttack(Nation s)
    {
        var me = Players[(int)s]; var foe = Players[1 - (int)s];
        if (!me.Pending) return;
        int main = me.Main, guard = foe.Guard;
        // 予備は強襲を、反撃は消耗と浸透を止める
        var kind = me.Kind; bool stopped = main == guard && foe.Counter == (kind != PlanKind.Assault);
        me.Main = foe.Guard = -1;
        me.Pending = false;
        for (int i = 0; i < Lanes.Length; i++)
        {
            if (Config.Feints && me.Signs[i] && i != main && DecoyCell(s, i) is { } fake)
            {
                fake.Unit = null;
                int drawn = main >= 0 && i == guard ? Data.LureDraw : 0; // 攻めずに囮だけを出し続けても得はしない
                DrawTo(me, me.Hand.Count + drawn);
                Emit(s, EventKind.DecoyExposed, i, Array.IndexOf(Lanes[i].Cells, fake), UnitType.Decoy, amount: drawn);
            }
            me.Signs[i] = false;
        }
        if (main < 0) return;
        var lane = Lanes[main]; int front = lane.Front(s);
        if (!stopped)
        {
            Emit(s, EventKind.MainAttack, main, amount: (int)kind);
            if (kind == PlanKind.Assault) ResolveLane(s, main);
            else if (lane.Cells[front].Unit == null) return; // 先頭に部隊がいなければ、消耗と浸透は何も起こさない
            else if (kind == PlanKind.Attrition) Damage(s, lane, Data.AttritionDamage, ranged: true);
            else Infiltrate(s, lane);
            return;
        }
        Emit(Other(s), EventKind.MainAttackRead, main, amount: (int)kind);
        if (lane.Cells[front].Unit is not { } lead) return;
        lead.Hp -= Data.AmbushDamage;
        Emit(Other(s), EventKind.UnitDamaged, main, front, lead.Type, amount: Data.AmbushDamage);
        if (lead.Hp > 0) return;
        lane.Cells[front].Unit = null;
        Killed?.Invoke(Other(s), lead.Type);
        Emit(Other(s), EventKind.UnitKilled, main, front, lead.Type);
    }

    /// <summary>浸透：その戦線の敵の伏せカードをすべて公開し、敵の次の自動処理での前進を止める。</summary>
    void Infiltrate(Nation s, Lane lane)
    {
        var foe = Other(s);
        for (int i = 0; i < lane.Cells.Length; i++) if (lane.Owns(foe, i) && lane.Cells[i].Unit is { } u) u.Revealed = true;
        lane.Pinned[(int)foe] = true;
        RevealFronts();
    }

    void ResolveLane(Nation s, int li)
    {
        Capture(s, li);
        if (Winner != null) return;
        if (!Lanes[li].Pinned[(int)s]) Advance(s, Lanes[li], Config.LastingDecoys);
        RevealFronts();
        Fight(s, li);
        Capture(s, li); // 突破
        if (Winner == null) RevealFronts();
    }

    void Capture(Nation s, int li)
    {
        var lane = Lanes[li];
        var target = lane.Cells[lane.Front(Other(s))];
        if (lane.Cells[lane.Front(s)].Unit == null || target.Unit != null || target.Durability > 0) return;
        target.Durability = MaxDurability(lane, target);
        target.Trench = false;
        lane.Border += Lane.Dir(s);
        Captured?.Invoke(s, li);
        Emit(s, EventKind.CellCaptured, li, Array.IndexOf(lane.Cells, target));
        if (lane.Owned(Other(s)) == 0) { Winner = s; Emit(s, EventKind.GameWon); }
    }

    /// <summary>
    /// 航空機は1回の任務で失われる。爆撃機は標的があれば自動で出撃し、
    /// 護衛（爆撃機1機につき1機まで）は敵戦闘機と相打ち、残った敵戦闘機は爆撃機を1機ずつ道連れにする。
    /// </summary>
    void AirPhase(Nation s)
    {
        var me = Players[(int)s]; var foe = Players[1 - (int)s];
        // 戦場上空は戦線ごと、本国上空は全体で1つの空域として扱う
        foreach (var (z, lane) in new[] { (Zone.Battlefield, 0), (Zone.Battlefield, 1), (Zone.Battlefield, 2), (Data.Home(Other(s)), -1) })
        {
            bool Here(Aircraft x, PlaneType t) => x.Zone == z && x.Type == t && (lane < 0 || x.Lane == lane);
            var bombers = me.Planes.Where(x => Here(x, PlaneType.Bomber) && HasTarget(s, x)).ToList();
            if (z != Zone.Battlefield) bombers = bombers.Take(1).ToList(); // 本国への空襲は1ターン1回まで
            if (bombers.Count == 0) continue;
            var escorts = me.Planes.Where(x => Here(x, PlaneType.Fighter)).ToList();
            var guards = foe.Planes.Where(x => Here(x, PlaneType.Fighter)).ToList();
            int pairs = Math.Min(Math.Min(escorts.Count, guards.Count), bombers.Count);
            int shot = Math.Min(guards.Count - pairs, bombers.Count);
            if (pairs > 0) Emit(s, EventKind.FightersLost, lane, zone: z, amount: pairs);
            if (pairs + shot > 0) Emit(Other(s), EventKind.FightersLost, lane, zone: z, amount: pairs + shot);
            for (int k = 0; k < shot; k++) Emit(s, EventKind.BomberShotDown, lane, zone: z);
            foreach (var x in escorts.Take(pairs)) me.Planes.Remove(x);
            foreach (var x in guards.Take(pairs + shot)) foe.Planes.Remove(x);
            foreach (var x in bombers) me.Planes.Remove(x);
            foreach (var x in bombers.Skip(shot))
            {
                Emit(s, EventKind.BombHit, z == Zone.Battlefield ? x.Lane : -1, zone: z);
                if (z != Zone.Battlefield) foe.Discard.Add(Card.RaidDamage);
                else if (HasTarget(s, x)) Damage(s, Lanes[x.Lane], Data.BombDamage, ranged: true);
                Bombed?.Invoke(s, z);
            }
        }
    }

    bool HasTarget(Nation s, Aircraft b)
    {
        if (b.Zone != Zone.Battlefield) return true;
        var lane = Lanes[b.Lane]; var foe = Other(s);
        return lane.Cells[lane.Front(foe)].Unit != null && !(Config.CapitalFlak && lane.Owned(foe) == 1);
    }

    static void Advance(Nation s, Lane lane, bool lastingDecoys)
    {
        bool facingTank = lane.Cells[lane.Front(Other(s))].Unit is { } e && Data.IsTank(e.Type);
        int d = Lane.Dir(s), front = lane.Front(s);
        var moved = new HashSet<Unit>();
        for (int i = front - d; lane.Owns(s, i); i -= d)
        {
            var u = lane.Cells[i].Unit;
            if (u == null || moved.Contains(u)) continue;
            if (i + d == front && (u.Type == UnitType.Artillery || lastingDecoys && u.Type == UnitType.Decoy)) continue; // 砲兵と囮は前線に出ない
            var ahead = lane.Cells[i + d].Unit;
            if (ahead != null && (moved.Contains(ahead) || !CanOvertake(u, ahead, i + d == front ? null : lane.Cells[i + 2 * d].Unit, i + d == front, facingTank, lastingDecoys))) continue;
            lane.Cells[i + d].Unit = u;
            lane.Cells[i].Unit = ahead;
            moved.Add(u);
            if (ahead != null) moved.Add(ahead);
        }
    }

    /// <summary>戦車は戦車以外を追い越す。歩兵と工兵は、敵の前線が戦車でなければ対戦車砲を追い越す。砲兵は、その先へ進める部隊だけが追い越す。囮は、囮以外のすべてが追い越す。</summary>
    static bool CanOvertake(Unit u, Unit ahead, Unit? beyond, bool aheadIsFront, bool facingTank, bool lastingDecoys)
    {
        bool tank = Data.IsTank(u.Type);
        if (lastingDecoys && u.Type == UnitType.Decoy) return false;
        if (lastingDecoys && ahead.Type == UnitType.Decoy) return true;
        if (lastingDecoys && beyond?.Type == UnitType.Decoy) beyond = null; // その先の囮も追い越せる
        if (ahead.Type == UnitType.AntiTank && Data.IsFoot(u.Type)) return !facingTank;
        if (ahead.Type != UnitType.Artillery) return tank && !Data.IsTank(ahead.Type);
        if (u.Type == UnitType.Artillery) return false;
        return aheadIsFront || beyond == null || tank && !Data.IsTank(beyond.Type);
    }

    void Fight(Nation s, int li)
    {
        var lane = Lanes[li];
        int front = lane.Front(s), second = front - Lane.Dir(s);
        if (!Config.ArtilleryFirst) Lead();
        if (lane.Owns(s, second) && lane.Cells[second].Unit is { Type: UnitType.Artillery } gun)
        {
            gun.Revealed = true; // 撃つと正体がばれる
            Strike(s, lane, gun);
        }
        if (Config.ArtilleryFirst) Lead(); // 準備砲撃で空いたマスや、対戦車砲のいなくなった敵を攻撃できる

        void Lead() { if (lane.Cells[front].Unit is { } me) Strike(s, lane, me); }
    }

    void Strike(Nation s, Lane lane, Unit me)
    {
        var cell = lane.Cells[lane.Front(Other(s))];
        if (cell.Unit is { } foe && cell.Trench && Data.IsFoot(foe.Type) && me.Type == UnitType.Infantry) return;
        if (cell.Unit is { Type: UnitType.AntiTank } gun && Data.IsTank(me.Type))
        {
            // 待ち伏せ：戦車に攻撃された対戦車砲は、先に撃つ
            me.Hp -= Data.Attack(gun.Type, me.Type);
            Emit(Other(s), EventKind.UnitDamaged, Array.IndexOf(Lanes, lane), lane.Front(s), me.Type, amount: Data.Attack(gun.Type, me.Type));
            if (me.Hp <= 0)
            {
                lane.Cells[lane.Front(s)].Unit = null;
                Killed?.Invoke(Other(s), me.Type);
                Emit(Other(s), EventKind.UnitKilled, Array.IndexOf(Lanes, lane), lane.Front(s), me.Type);
                return;
            }
        }
        bool shell = me.Type == UnitType.Artillery;
        Damage(s, lane, Data.Attack(me.Type, cell.Unit?.Type) - (shell && Config.DugIn && cell.Trench ? Data.TrenchCover : 0), ranged: shell);
    }

    /// <summary>砲兵と爆撃（ranged）は部隊だけに効き、マスの耐久は削らない。1ターンでマスを奪い合う往復を防ぐ。</summary>
    void Damage(Nation s, Lane lane, int amount, bool ranged = false)
    {
        var cell = lane.Cells[lane.Front(Other(s))];
        if (cell.Unit is { } foe)
        {
            foe.Hp -= amount;
            if (amount > 0) Emit(s, EventKind.UnitDamaged, Array.IndexOf(Lanes, lane), lane.Front(Other(s)), foe.Type, amount: amount);
            if (foe.Hp > 0) return;
            amount = -foe.Hp; // 余剰ダメージはマスへ
            cell.Unit = null;
            Killed?.Invoke(s, foe.Type);
            Emit(s, EventKind.UnitKilled, Array.IndexOf(Lanes, lane), lane.Front(Other(s)), foe.Type);
        }
        if (ranged || amount <= 0) return;
        Emit(s, EventKind.CellDamaged, Array.IndexOf(Lanes, lane), lane.Front(Other(s)), amount: Math.Min(amount, cell.Durability));
        cell.Durability = Math.Max(0, cell.Durability - amount);
    }

    void RevealFronts()
    {
        foreach (var lane in Lanes)
            foreach (var s in new[] { Nation.Germany, Nation.Soviet })
                if (lane.Owned(s) > 0 && lane.Cells[lane.Front(s)].Unit is { } u) u.Revealed = true;
        for (int li = 0; li < Lanes.Length; li++)
            for (int i = 0; i < Lanes[li].Cells.Length; i++)
                if (Lanes[li].Cells[i].Unit is { Type: UnitType.Decoy, Revealed: true })
                {
                    Lanes[li].Cells[i].Unit = null; // 囮は見破られると消える
                    var owner = Lanes[li].Owns(Nation.Germany, i) ? Nation.Germany : Nation.Soviet;
                    int drawn = Config.LastingDecoys && owner != Current ? 1 : 0; // 敵の手番に暴かれたときだけ、出した側が得をする
                    if (drawn > 0) DrawTo(Players[(int)owner], Players[(int)owner].Hand.Count + drawn);
                    Emit(owner, EventKind.DecoyExposed, li, i, UnitType.Decoy, amount: drawn);
                }
    }

    void Refill()
    {
        while (Market.Count < Config.MarketSize && MarketDeck.Count > 0)
        {
            Market.Add(MarketDeck[^1]);
            MarketDeck.RemoveAt(MarketDeck.Count - 1);
        }
    }

    void DrawHand(PlayerState p) => DrawTo(p, Config.HandSize);

    void DrawTo(PlayerState p, int size)
    {
        while (p.Hand.Count < size)
        {
            if (p.Draw.Count == 0)
            {
                if (p.Discard.Count == 0) return;
                (p.Draw, p.Discard) = (p.Discard, p.Draw);
                Shuffle(p.Draw);
            }
            p.Hand.Add(p.Draw[^1]);
            p.Draw.RemoveAt(p.Draw.Count - 1);
        }
    }

    void Shuffle(List<Card> xs)
    {
        for (int i = xs.Count - 1; i > 0; i--) { int j = _rng.Next(i + 1); (xs[i], xs[j]) = (xs[j], xs[i]); }
    }
}
