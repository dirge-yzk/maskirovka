namespace FogFront.Rules;

/// <summary>画面に出す名称と説明。性能は共通で、部隊名だけ国ごとに変わる。</summary>
public static class Names
{
    public static string Of(Nation s) => s == Nation.Germany ? "ドイツ" : "ソ連";
    public static string Lane(int i) => i switch { 0 => "北方", 1 => "中央", _ => "南方" };

    public static string Of(UnitType u, Nation s) => (u, s) switch
    {
        (UnitType.Infantry, Nation.Germany) => "擲弾兵", (UnitType.Infantry, _) => "狙撃兵",
        (UnitType.Engineer, Nation.Germany) => "突撃工兵", (UnitType.Engineer, _) => "突撃工兵",
        (UnitType.AntiTank, Nation.Germany) => "7.5cm対戦車砲", (UnitType.AntiTank, _) => "ZiS-3野砲",
        (UnitType.Artillery, Nation.Germany) => "10.5cm榴弾砲", (UnitType.Artillery, _) => "カチューシャ",
        (UnitType.MediumTank, Nation.Germany) => "IV号戦車", (UnitType.MediumTank, _) => "T-34",
        (UnitType.HeavyTank, Nation.Germany) => "ティーガー", (UnitType.HeavyTank, _) => "IS-2",
        (_, Nation.Germany) => "偽装部隊", _ => "マスキロフカ",
    };
    /// <summary>国によらない分類名。</summary>
    public static string Kind(UnitType u) => u switch
    {
        UnitType.Infantry => "歩兵", UnitType.Engineer => "工兵", UnitType.AntiTank => "対戦車砲", UnitType.Artillery => "砲兵",
        UnitType.MediumTank => "中戦車", UnitType.HeavyTank => "重戦車", _ => "囮"
    };
    public static string Of(PlaneType p, Nation s) => (p, s) switch
    {
        (PlaneType.Fighter, Nation.Germany) => "Bf109", (PlaneType.Fighter, _) => "Yak-9",
        (_, Nation.Germany) => "Ju87", _ => "Il-2"
    };
    public static string Of(Zone z) => z switch { Zone.Battlefield => "戦場上空", Zone.GermanHome => "ドイツ本国上空", _ => "ソ連本国上空" };

    public static string Of(Card c) => c switch
    {
        Card.Coin1 => "軍資金", Card.Truck => "輸送隊", Card.Factory => "軍需工場", Card.HeavyIndustry => "重工業",
        Card.Mefo => "メフォ手形", Card.Purge => "大粛清", Card.RaidDamage => "空襲被害", Card.Reorganize => "再編",
        Card.Rail => "鉄道輸送", Card.WarProduction => "戦時生産", Card.Mobilize => "動員", Card.Decrypt => "暗号解読",
        Card.Fortify => "築城", Card.Requisition => "徴発", Card.LaborDraft => "労働動員", Card.PlannedEconomy => "計画経済",
        Card.TotalWar => "総力戦", _ => "攻勢"
    };
    public static string Describe(Card c) => c switch
    {
        _ when Data.CoinValue(c) > 0 => $"{Data.CoinValue(c)}コイン",
        _ when Data.IsBlank(c) => "何も生まない。プレイすると破棄できる",
        Card.Reorganize => $"手札1枚を破棄し、価格が{Data.ReorganizeStep}まで高いカードを得る",
        Card.Rail => "このターンの地上部隊が首都に届く。1枚引く。行動+1",
        Card.WarProduction => $"このターンの地上部隊が{Data.WarProductionDiscount}コイン安い（最低1）",
        Card.Mobilize => "3枚引く",
        Card.Decrypt => "1本の戦線の伏せカードをすべて見る。2枚引く。行動+1",
        Card.Fortify => $"1本の戦線の前線マスを{Data.FortifyRepair}回復し、塹壕を付ける。1枚引く",
        Card.Requisition => $"{Data.RequisitionCoins}コイン",
        Card.LaborDraft => "1枚引く。行動+2",
        Card.PlannedEconomy => "1枚引く。行動+1。1コイン",
        Card.TotalWar => "2コイン。このターンに先に使った行動カード1枚ごとに+1コイン",
        _ => "選んだ1本の戦線を、その場でもう一度動かす"
    };
    public static string Of(PlanKind k) => k switch { PlanKind.Assault => "強襲", PlanKind.Attrition => "消耗", _ => "浸透" };
    public static string Describe(PlanKind k) => k switch
    {
        PlanKind.Assault => "主攻の戦線がもう一度動く。予備に止められる",
        PlanKind.Attrition => $"敵の先頭に{Data.AttritionDamage}ダメージ。反撃に止められる",
        _ => "敵の伏せカードをすべて公開し、次の前進を止める。反撃に止められる"
    };
    public static string OfGuard(bool counter) => counter ? "反撃" : "予備";
    public static string DescribeGuard(bool counter) => counter ? "消耗と浸透を止める。強襲は止められない" : "強襲を止める。消耗と浸透は止められない";
    public static string Describe(PlaneType p) => p == PlaneType.Fighter
        ? "空戦に強い。爆撃機の前に出て、制空権を取る"
        : $"空戦に弱い。制空権が{Data.StrikeSky}段階あれば、毎ターン地上の先頭に{Data.BombDamage}ダメージ。対戦車砲に撃墜される";
    public static string Describe(UnitType u) => u switch
    {
        UnitType.Infantry => "安い前衛。塹壕の歩兵・工兵には効かない",
        UnitType.Engineer => "塹壕を無視し、マスを大きく削る",
        UnitType.AntiTank => "守り専用。戦車に攻撃されると先に撃つ。前線かすぐ後ろで、対地攻撃に来た爆撃機を撃墜する",
        UnitType.Artillery => "前線のすぐ後ろから、前線の部隊より先に撃つ。撃つと公開される。塹壕の部隊には効きが弱い",
        UnitType.MediumTank => "戦車以外の味方を追い越す",
        UnitType.HeavyTank => "戦車以外の味方を追い越す。頑丈",
        _ => $"主攻と同じ気配を出し、敵の予備を誘う。結果が出ると消え、予備を誘い出していれば{Data.LureDraw}枚引ける"
    };
}
