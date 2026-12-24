namespace FogFront.Rules;

/// <summary>Type が null なら伏せカード。</summary>
public sealed record UnitView(UnitType? Type, int Hp, int BornTurn, bool Revealed);
public sealed record PlaneView(PlaneType? Type, Zone Zone, int Lane);
public sealed record CellView(bool Mine, UnitView? Unit, bool Trench, int Durability);
public sealed record LaneView(CellView[] Cells, int MyFront, int EnemyFront, int Landing, int RailLanding, int Dir, int MyOwned, int EnemyOwned);

/// <summary>片方のプレイヤーに見えてよい情報だけの写し。NPCも画面もこれだけを使う。</summary>
public sealed class PlayerView
{
    public required Nation Me { get; init; }
    public required int Turn { get; init; }
    public required int Coins { get; init; }
    public required IReadOnlyList<Card> Hand { get; init; }
    public required IReadOnlyList<Card> MyDeck { get; init; } // 並び順は含まない
    public required IReadOnlyList<Card> Market { get; init; }
    public required LaneView[] Lanes { get; init; }
    public required IReadOnlyList<SpendReport> EnemyReports { get; init; }
    public required IReadOnlyList<Purchase> EnemyPurchases { get; init; } // 市場での購入は公開
    public required PlaneView[] MyPlanes { get; init; }
    public required PlaneView[] EnemyPlanes { get; init; } // 空域だけが見え、機種は不明。戦線も不明（-1）
    public required bool Combos { get; init; }
    public required bool Air { get; init; }
    public required bool Dogfights { get; init; }
    public required bool[] MySuperiority { get; init; }    // 自分の制空権（戦線ごと）
    public required bool[] EnemySuperiority { get; init; } // 敵の制空権。そこには敵の戦闘機がいた
    public required bool FighterBuilt { get; init; } // 戦闘機と爆撃機は、それぞれ1ターン1機まで
    public required bool BomberBuilt { get; init; }
    public required bool PlaneMoved { get; init; }
    public required int Actions { get; init; }
    public required bool TrenchDug { get; init; }
    public required bool Transferred { get; init; }
    public required bool RailReady { get; init; }
    public required bool DiscountReady { get; init; }
    public required int Manpower { get; init; }
    public required bool CanRecruit { get; init; }
    public required int EnemyManpower { get; init; }
    public required bool HasSpent { get; init; }
    public required bool[] ProducedInLane { get; init; }
    public required bool[] DecoyInLane { get; init; } // 囮の枠（Feints のとき、本物とは別枠）
    public required bool[] Fueled { get; init; }
    public required int FuelCost { get; init; } // 0なら無効
    public required bool LastingDecoys { get; init; }
    public required bool CanPlan { get; init; }    // いま作戦を選べる
    public required int NextPlanTurn { get; init; } // 次（いまを含む）の作戦ターン。無効なら 0
    public required bool CanGuard { get; init; }   // 敵の作戦が結果待ちで、まだ予備を選んでいない
    public required bool Feints { get; init; }
    public required bool[] MySigns { get; init; }    // 敵に見えている、自分の気配（戦線ごと）
    public required bool[] EnemySigns { get; init; } // 敵の気配（戦線ごと）。主攻か囮のどちらか
    public required bool[] EnemyFakes { get; init; } // 囮が見つかり、偽物と判明した敵の気配
    public required int MyMain { get; init; }      // 伏せた主攻の戦線（-1 はなし）
    public required int MyGuard { get; init; }     // 伏せた予備の戦線（-1 はなし）
    public required int MyStake { get; init; }     // 伏せた賭け金
    public required int MyPlanCoins { get; init; }    // 敵に見えている、自分の作戦費
    public required int EnemyPlanCoins { get; init; } // 敵の作戦費（賭け金と、そのターンの囮の支払いの合計）
    public required int MaxStake { get; init; }    // 0なら賭け金は無効
    public required bool CanDeploy { get; init; }  // 1ターン目に、開戦時の伏せた部隊の戦線を選び直せる
    public required bool CanScout { get; init; }   // いま偵察できる（コインは問わない）
    public required int ScoutCost { get; init; }
    public required int EnemyMain { get; init; }   // 検証専用。通常は常に -1

    public static PlayerView Of(Game g, Nation me)
    {
        var p = g.Players[(int)me];
        var foe = Game.Other(me);
        bool all = g.Config.SeesThroughFog[(int)me];
        return new PlayerView
        {
            Me = me, Turn = g.Turn, Coins = p.Coins, Hand = p.Hand.ToArray(),
            MyDeck = p.AllCards.Order().ToArray(), Market = g.Market.ToArray(),
            EnemyReports = g.Players[(int)foe].Reports.ToArray(),
            EnemyPurchases = g.Players[(int)foe].Purchases.ToArray(),
            MyPlanes = p.Planes.Select(x => new PlaneView(x.Type, x.Zone, x.Lane)).ToArray(),
            EnemyPlanes = g.Players[(int)foe].Planes.Select(x => new PlaneView(all ? x.Type : null, x.Zone, all ? x.Lane : -1)).ToArray(),
            Air = g.Config.Air, Combos = g.Config.Combos, Dogfights = g.Config.Dogfights, MySuperiority = [.. p.Superior], EnemySuperiority = [.. g.Players[(int)foe].Superior], FighterBuilt = p.FighterBuilt, BomberBuilt = p.BomberBuilt, PlaneMoved = p.PlaneMoved,
            Actions = p.Actions, TrenchDug = p.TrenchDug, Transferred = p.Transferred,
            RailReady = p.RailReady, DiscountReady = p.DiscountReady, HasSpent = p.Spent > 0, Manpower = p.Manpower, CanRecruit = p.CanRecruit, EnemyManpower = g.Players[(int)foe].Manpower,
            ProducedInLane = (bool[])p.ProducedInLane.Clone(), DecoyInLane = [.. p.DecoyInLane], Fueled = (bool[])p.Fueled.Clone(), FuelCost = g.Config.FuelCost,
            LastingDecoys = g.Config.LastingDecoys, CanPlan = g.IsPlanTurn && !p.Planned,
            NextPlanTurn = g.Config.PlanInterval > 0 ? (g.Turn + g.Config.PlanInterval - 1) / g.Config.PlanInterval * g.Config.PlanInterval : 0,
            CanGuard = g.Players[(int)foe].Pending && p.Guard < 0, Feints = g.Config.Feints,
            MySigns = [.. p.Signs], EnemySigns = [.. g.Players[(int)foe].Signs], EnemyFakes = [.. g.Players[(int)foe].Fakes],
            MyMain = p.Main, MyGuard = p.Guard, MyStake = p.Stake, MyPlanCoins = p.PlanCoins,
            EnemyPlanCoins = g.Config.MaxStake > 0 ? g.Players[(int)foe].PlanCoins : 0, MaxStake = g.Config.MaxStake,
            CanDeploy = g.CanDeploy(me),
            CanScout = g.Config.ScoutCost > 0 && g.Players[(int)foe].Pending && !p.Scouted, ScoutCost = g.Config.ScoutCost,
            EnemyMain = g.Config.SeesPlans[(int)me] ? g.Players[(int)foe].Main : -1,
            Lanes = g.Lanes.Select(l => new LaneView(
                l.Cells.Select((c, i) =>
                {
                    bool mine = l.Owns(me, i);
                    bool visible = mine || all || c.Unit is { Revealed: true };
                    return new CellView(mine,
                        c.Unit == null ? null : new UnitView(visible ? c.Unit.Type : null, visible ? c.Unit.Hp : 0, c.Unit.BornTurn, c.Unit.Revealed),
                        c.Trench, c.Durability);
                }).ToArray(),
                l.Front(me), l.Front(foe), l.Landing(me, false), l.Landing(me, true), Lane.Dir(me), l.Owned(me), l.Owned(foe))).ToArray()
        };
    }
}
