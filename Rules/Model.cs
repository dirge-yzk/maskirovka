using System.Text.Json.Serialization;

namespace FogFront.Rules;

public enum Nation { Germany, Soviet }

/// <summary>自国領（デッキ）のカード。</summary>
public enum Card { Coin1, Truck, Factory, HeavyIndustry, Mefo, Purge, RaidDamage, Reorganize, Rail, WarProduction, Mobilize, Decrypt, Fortify, Requisition, LaborDraft, PlannedEconomy, TotalWar, Offensive }

/// <summary>戦線の部隊。</summary>
public enum UnitType { Infantry, Engineer, AntiTank, Artillery, MediumTank, HeavyTank, Decoy }

public enum PlaneType { Fighter, Bomber }
public enum Zone { Battlefield, GermanHome, SovietHome }

public sealed class Config
{
    public int DepthPerSide = 4;
    public int Durability = 4;
    public int CapitalDurability = 6;  // 両国の最奥のマス
    public int MobilizationCoins = 3;   // 総動員：残り2マス以下の戦線ごとに、毎ターン得るコイン（首都だけなら2倍）
    public bool CapitalFlak = true;    // 首都のマスは爆撃されない
    public int Reserve = 2;             // 後方基地：首都の後ろにある、奪われないマス
    public int[] Manpower = [45, 45];   // 人的資源：地上部隊を自由に作れる総数（囮は数えない）。尽きた後は1ターン1体だけ
    public bool OpeningForces = true;   // 開戦時の部隊：前線に歩兵、その後ろに Data.OpeningRear を1体ずつ伏せる
    public int SecondCoins = 3;         // 開戦時の部隊があるとき、後攻が1ターン目に得るコイン
    public int FuelCost = 10;           // 燃料投入：この額で、選んだ戦線をもう一度動かす（0なら無効）
    public bool Combos = true;          // 検証用：行動回数を増やすカードの有無
    public bool Offensive = true;       // 検証用：攻勢カードの有無
    public double IncomeScale = 1;      // 検証専用：手札のコインを何倍に数えるか
    public int HandSize = 5;
    public int MarketSize = 5;
    public int MaxTurns = 150;          // これを超えたら膠着とみなす
    public Nation First = Nation.Germany;
    public bool Air = true;             // 検証用：航空領域の有無
    public bool Dogfights = true;       // 制空戦：同じ戦線の戦闘機が相打ちになり、残った側が制空権を得る
    public bool LastingDecoys = true;   // 囮が前線の手前で止まり、敵に暴かれると1枚引ける。本物の部隊にも上乗せできる
    public int PlanInterval = 3;        // 作戦：このターン数ごとに、主攻の戦線を伏せて選ぶ（0なら無効）
    public bool Feints = true;          // 気配：主攻と囮の戦線だけが、相手に同じ気配を見せる（false なら全戦線に気配が出て、手がかりにならない）
    public int MaxStake = 3;            // 主攻の賭け金の上限（0なら無効）
    public int ScoutCost = 2;           // 偵察：敵の気配がある戦線の伏せカードを1枚見る（0なら無効）
    public bool[] SeesThroughFog = new bool[2]; // 検証専用：霧の価値を測るため
    public bool[] SeesPlans = new bool[2];      // 検証専用：敵の作戦が見える
}

public static class Data
{
    public const int Lanes = 3;
    public const int TrenchCost = 2;
    public const int WarProductionDiscount = 2;

    public const int ReorganizeStep = 3; // 破棄した札より、この額まで高い札を得る
    public const int MaxPlanes = 6;
    public const int BombDamage = 4;
    public const int FortifyRepair = 3;
    public const int MaxBluff = 8;
    public const int RequisitionCoins = 4;
    public const int LureDraw = 3;       // 敵の予備が囮に引っかかったとき、囮を出した側が引く枚数
    public const int AmbushDamage = 3;   // 主攻を予備に読まれたとき、先頭の部隊が受けるダメージ

    /// <summary>開戦時に、3本の戦線へ1体ずつ伏せる部隊。内訳は公開で、どの戦線かは伏せる。</summary>
    public static readonly UnitType[] OpeningRear = [UnitType.Engineer, UnitType.AntiTank, UnitType.MediumTank];

    public static int CoinValue(Card c) => c switch { Card.Coin1 => 1, Card.Truck => 2, Card.Factory => 3, Card.HeavyIndustry => 4, _ => 0 };
    /// <summary>何も生まない札。どれもプレイすれば破棄できる。</summary>
    public static bool IsBlank(Card c) => c is Card.Mefo or Card.Purge or Card.RaidDamage;
    public static bool IsAction(Card c) => CoinValue(c) == 0;
    public static bool ForSale(Card c) => !IsBlank(c) && c != Card.Coin1;
    public static int Price(Card c) => c switch
    {
        Card.Truck => 3, Card.Factory => 6, Card.HeavyIndustry => 9,
        Card.Reorganize => 4, Card.Rail => 3, Card.WarProduction => 4,
        Card.Mobilize => 4, Card.Decrypt => 2, Card.Fortify => 4, Card.Requisition => 4,
        Card.LaborDraft => 3, Card.PlannedEconomy => 5, Card.TotalWar => 5, Card.Offensive => 5,
        _ => throw new ArgumentException($"{c} は購入できません")
    };
    public static int Worth(Card c) => ForSale(c) ? Price(c) : 0;
    public static int Cost(UnitType u) => u switch
    {
        UnitType.Decoy => 1, UnitType.Infantry => 2, UnitType.Engineer => 3, UnitType.AntiTank => 4,
        UnitType.Artillery => 4, UnitType.MediumTank => 5, _ => 8
    };
    public static int Cost(PlaneType p) => p == PlaneType.Fighter ? 2 : 3;
    public static int MaxHp(UnitType u) => u switch
    {
        UnitType.Infantry => 3, UnitType.MediumTank => 4, UnitType.HeavyTank => 6, _ => 1
    };
    public static bool IsTank(UnitType u) => u is UnitType.MediumTank or UnitType.HeavyTank;
    public static bool IsFoot(UnitType u) => u is UnitType.Infantry or UnitType.Engineer;
    /// <summary>target が null ならマスへの攻撃。</summary>
    public static int Attack(UnitType u, UnitType? target) => u switch
    {
        UnitType.Infantry => 1,
        UnitType.Engineer => target == null ? 4 : 1,
        UnitType.AntiTank => target is { } t && IsTank(t) ? 6 : 0, // 守り専用
        UnitType.Artillery => 1, // 前線と、そのすぐ後ろの両方に当たる
        UnitType.Decoy => 0,
        _ => 3
    };
    public static Zone Home(Nation s) => s == Nation.Germany ? Zone.GermanHome : Zone.SovietHome;

    public static List<Card> StartingDeck(Nation s) => s == Nation.Germany
        ? Rep((Card.Coin1, 7), (Card.Mefo, 3))
        : Rep((Card.Coin1, 6), (Card.Purge, 4));
    public static List<Card> MarketDeck(bool combos = true, bool offensive = true) =>
    [
        .. BaseMarket(),
        .. combos ? Rep((Card.LaborDraft, 8), (Card.PlannedEconomy, 6), (Card.TotalWar, 5)) : [],
        .. offensive ? Rep((Card.Offensive, 7)) : [],
    ];
    static List<Card> BaseMarket() => Rep(
        (Card.Factory, 14), (Card.HeavyIndustry, 6), (Card.Reorganize, 6), (Card.Mobilize, 6), (Card.Rail, 5),
        (Card.WarProduction, 5), (Card.Decrypt, 5), (Card.Fortify, 5), (Card.Requisition, 5));

    static List<Card> Rep(params (Card c, int n)[] xs) => xs.SelectMany(x => Enumerable.Repeat(x.c, x.n)).ToList();
}

public sealed class Unit(UnitType type, int bornTurn)
{
    public UnitType Type { get; } = type;
    public int Hp { get; set; } = Data.MaxHp(type);
    public int BornTurn { get; } = bornTurn;
    public bool Revealed { get; set; }
}

public sealed class Aircraft(PlaneType type, Zone zone, int lane)
{
    public PlaneType Type { get; } = type;
    public Zone Zone { get; set; } = zone;
    public int Lane { get; set; } = lane;   // 戦場上空で受け持つ戦線（相手には見えない）
}

public sealed class Cell
{
    public Unit? Unit;
    public bool Trench;
    public int Durability;
}

/// <summary>マスは 0（ドイツ最奥）から順に並ぶ。Border 未満がドイツ領、以上がソ連領。</summary>
public sealed class Lane
{
    public Cell[] Cells;
    public int Border;
    readonly int _reserve;
    public Lane(Config c)
    {
        Cells = Enumerable.Range(0, (c.DepthPerSide + c.Reserve) * 2).Select(_ => new Cell { Durability = c.Durability }).ToArray();
        _reserve = c.Reserve;
        Border = c.DepthPerSide + c.Reserve;
        Cells[Capital(Nation.Germany)].Durability = Cells[Capital(Nation.Soviet)].Durability = c.CapitalDurability;
        Cells[Border - 1].Trench = Cells[Border].Trench = true; // 開戦時の防衛線
    }
    public Lane Copy(Config c) => new(c)
    {
        Border = Border,
        Cells = Cells.Select(x => new Cell
        {
            Trench = x.Trench, Durability = x.Durability,
            Unit = x.Unit == null ? null : new Unit(x.Unit.Type, x.Unit.BornTurn) { Hp = x.Unit.Hp, Revealed = x.Unit.Revealed }
        }).ToArray()
    };
    public bool Owns(Nation s, int i) => i >= 0 && i < Cells.Length && (s == Nation.Germany ? i < Border : i >= Border);
    public int Front(Nation s) => s == Nation.Germany ? Border - 1 : Border;
    public int Capital(Nation s) => s == Nation.Germany ? _reserve : Cells.Length - 1 - _reserve;
    /// <summary>首都を含む、奪われうる自陣のマス数。</summary>
    public int Owned(Nation s) => (s == Nation.Germany ? Border : Cells.Length - Border) - _reserve;
    /// <summary>生産物が届くマス。後方基地の前側から埋まる。空きがなければ -1。</summary>
    public int Landing(Nation s, bool rail)
    {
        int d = Dir(s), cap = Capital(s);
        if (_reserve == 0) { int i = cap + (rail ? d : 0); return Owns(s, i) && Cells[i].Unit == null ? i : -1; }
        if (rail) return Cells[cap].Unit == null ? cap : -1;
        for (int k = 1; k <= _reserve; k++) if (Cells[cap - d * k].Unit == null) return cap - d * k;
        return -1;
    }
    public static int Dir(Nation s) => s == Nation.Germany ? 1 : -1;
}

/// <summary>地上の軍需生産の公開情報：合計額と枚数だけ。航空機は機数だけが空域に見える。</summary>
public readonly record struct SpendReport(int Turn, int Coins, int Units);

/// <summary>公開された市場での購入。</summary>
public readonly record struct Purchase(int Turn, Card Card);

public enum EventKind
{
    TurnStarted,    // Side の手番が始まった（この後に自動処理の出来事が続く）
    CardPlayed,     // Card
    CardBought,     // Card（再編で得た場合も含む）
    UnitDamaged,    // Lane, Cell, Unit, Amount。Side は攻撃した側
    UnitKilled,     // Lane, Cell, Unit。Side は倒した側
    CellDamaged,    // Lane, Cell, Amount。Side は攻撃した側
    CellCaptured,   // Lane, Cell。Side は制圧した側
    DecoyExposed,   // Lane, Cell, Amount（出した側が引いた枚数）。Side は囮を出した側
    TrenchDug,      // Lane, Cell
    FuelPushed,     // Lane
    BomberShotDown, // Zone, Lane（戦場のみ）。Side は爆撃機を失った側
    FightersLost,   // Zone, Lane（戦場のみ）, Amount。Side は失った側
    AirSuperiority, // Lane。Side が、次の自分の手番までその戦線の制空権を得た
    BombHit,        // Zone, Lane（戦場のみ）。Side は爆撃した側
    AttackSign,     // Lane。主攻か囮の気配が見えた。Side は気配を出した側
    PlanFunded,     // Amount（作戦費＝賭け金と、このターンの囮の支払いの合計）。内訳は見えない。Side は作戦を決めた側
    Scouted,        // Lane, Cell, Unit。偵察か制空権で伏せカードが見つかった。Side は見つけた側
    MainAttack,     // Lane, Amount（賭け金）。主攻が読まれずに成功した。Side は攻めた側
    MainAttackRead, // Lane, Amount（相手に渡った賭け金）。主攻が敵の予備に読まれた。Side は読んだ側
    GameWon,        // Side
}

/// <summary>演出と記録のための出来事。両者に公開してよい情報だけを含む。</summary>
public sealed record GameEvent(int Turn, Nation Side, EventKind Kind, int Lane = -1, int Cell = -1, UnitType? Unit = null, Card? Card = null, Zone? Zone = null, int Amount = 0);

[JsonDerivedType(typeof(PlayCard), "play"), JsonDerivedType(typeof(BuyCard), "buy"), JsonDerivedType(typeof(Produce), "produce")]
[JsonDerivedType(typeof(ProducePlane), "plane"), JsonDerivedType(typeof(MovePlane), "moveplane"), JsonDerivedType(typeof(DigTrench), "trench")]
[JsonDerivedType(typeof(Transfer), "transfer"), JsonDerivedType(typeof(Relieve), "relieve"), JsonDerivedType(typeof(FuelPush), "fuel"), JsonDerivedType(typeof(Plan), "plan"), JsonDerivedType(typeof(Guard), "guard"), JsonDerivedType(typeof(Scout), "scout"), JsonDerivedType(typeof(Deploy), "deploy"), JsonDerivedType(typeof(EndTurn), "end")]
public abstract record GameAction;
public sealed record PlayCard(Card Card, int Lane = 0, Card? Trash = null, Card? Gain = null) : GameAction;
public sealed record BuyCard(Card Card) : GameAction;
public sealed record Produce(UnitType Type, int Lane, bool UseRail = false, bool UseDiscount = false, int Overpay = 0) : GameAction;
public sealed record ProducePlane(PlaneType Type, Zone Zone, int Lane = 0) : GameAction;
/// <summary>航空隊の転属。1ターン1機。Index は自分の航空機の並び順。</summary>
public sealed record MovePlane(int Index, Zone Zone, int Lane = 0) : GameAction;
public sealed record DigTrench(int Lane, int Cell) : GameAction;
public sealed record Transfer(int FromLane, int Cell, int ToLane) : GameAction;
/// <summary>前線の部隊と、すぐ後ろの部隊を交代する。転進と合わせて1ターン1回。</summary>
public sealed record Relieve(int Lane) : GameAction;
/// <summary>燃料投入。コインを払い、その戦線をもう一度動かす。各戦線、1ターン1回。</summary>
public sealed record FuelPush(int Lane) : GameAction;
/// <summary>作戦。主攻の戦線（-1なら攻めない）を伏せて選ぶ。主攻の戦線と囮のいる戦線に気配が出て、次の自分の手番の開始時に結果が出る。Stake は伏せた賭け金で、成功すると1コインにつき、その戦線がさらに1回動き、賭け金も戻る。読まれると相手のコインになるが、受けるダメージが1コインにつき1減る。</summary>
public sealed record Plan(int Main, int Stake = 0) : GameAction;
/// <summary>予備。敵の作戦に備え、主攻が来ると読んだ戦線を伏せて選ぶ。</summary>
public sealed record Guard(int Lane) : GameAction;
/// <summary>偵察。敵の気配がある戦線の、伏せカードを1枚公開させる。1ターン1回。</summary>
public sealed record Scout(int Lane, int Cell) : GameAction;
/// <summary>1ターン目だけ、開戦時に伏せた3体の戦線を選び直す。残りの1本が中戦車になる。選ばなければ無作為のまま。</summary>
public sealed record Deploy(int EngineerLane, int AntiTankLane) : GameAction;
public sealed record EndTurn : GameAction;
