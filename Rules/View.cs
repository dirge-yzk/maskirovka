namespace FogFront.Rules;

/// <summary>Type が null なら伏せカード。</summary>
public sealed record UnitView(UnitType? Type, int Hp, int BornTurn, bool Revealed);
public sealed record PlaneView(PlaneType? Type, Zone Zone, int Lane, int Hp = 0, bool Revealed = false);
public sealed record CellView(bool Mine, UnitView? Unit, bool Trench, int Durability);
public sealed record LaneView(CellView[] Cells, int MyFront, int EnemyFront, int Landing, int RailLanding, int Dir, int MyOwned, int EnemyOwned, bool EnemyPinned = false); // EnemyPinned は、浸透で敵の次の前進を止めている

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
    public required bool PlaneBuilt { get; init; }
    public required bool PlaneMoved { get; init; }
    public required bool SkyLane { get; init; }    // 空の戦線。航空機は並び順（先頭が 0）で、公開された敵機だけ機種と体力が見える
    public required int Sky { get; init; }         // 制空権の段階（-2〜2。正なら自分が優勢）
    public required bool CanRecon { get; init; }   // いま偵察できる（伏せカードの有無は問わない）
    public required bool CanStrike { get; init; }  // いま対地攻撃できる（標的の有無は問わない）
    public required bool AntiAir { get; init; }    // 対戦車砲が対地攻撃の爆撃機を撃墜する
    public required bool BombCover { get; init; }  // 塹壕が対地攻撃を軽減する
    public required int FighterCost { get; init; } // 値引きを含む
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
    public required int JudgeTurn { get; init; } // 期限のターン。0なら無効
    public required bool Finale { get; init; }   // 決戦期（燃料投入が半額）
    public required int Lead { get; init; }      // 自分が相手より多く持つ領土のマス数
    public required bool LastingDecoys { get; init; }
    public required bool CanPlan { get; init; }    // いま作戦を選べる
    public required int NextPlanTurn { get; init; } // 次（いまを含む）の作戦ターン。無効なら 0
    public required bool CanGuard { get; init; }   // 敵の作戦が結果待ちで、まだ予備を選んでいない
    public required bool Feints { get; init; }
    public required bool ArtilleryFirst { get; init; } // 砲兵が前線の部隊より先に撃つ
    public required bool DugIn { get; init; }          // 塹壕が砲兵のダメージを軽減する
    public required bool[] MySigns { get; init; }    // 敵に見えている、自分の気配（戦線ごと）
    public required bool[] EnemySigns { get; init; } // 敵の気配（戦線ごと）。主攻か囮のどちらか
    public required int MyMain { get; init; }      // 伏せた主攻の戦線（-1 はなし）
    public required int MyGuard { get; init; }     // 伏せた予備の戦線（-1 はなし）
    public required PlanKind MyKind { get; init; } // 伏せた作戦の種類（MyMain が -1 なら意味はない）
    public required bool MyCounter { get; init; }  // 予備ではなく反撃を選んだ（MyGuard が -1 なら意味はない）
    public required bool PlanKinds { get; init; }
    public required PlanKind? EnemyKind { get; init; } // 検証専用。通常は常に null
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
            MyPlanes = p.Planes.Select(x => new PlaneView(x.Type, x.Zone, x.Lane, x.Hp, x.Revealed)).ToArray(),
            EnemyPlanes = g.Players[(int)foe].Planes.Select(x => new PlaneView(all || x.Revealed ? x.Type : null, x.Zone, all ? x.Lane : -1, all || x.Revealed ? x.Hp : 0, x.Revealed)).ToArray(),
            SkyLane = g.Config.SkyLane, Sky = g.Sky(me), FighterCost = g.PlaneCost(me, PlaneType.Fighter), AntiAir = g.Config.AntiAir, BombCover = g.Config.BombCover,
            CanRecon = g.Config is { Air: true, SkyLane: true } && !p.ReconDone && g.Sky(me) >= 1,
            CanStrike = g.Config is { Air: true, SkyLane: true } && !p.StrikeDone && g.Sky(me) >= Data.StrikeSky && p.Planes.Any(x => x.Type == PlaneType.Bomber),
            Air = g.Config.Air, Combos = g.Config.Combos, PlaneBuilt = p.PlaneBuilt, PlaneMoved = p.PlaneMoved,
            Actions = p.Actions, TrenchDug = p.TrenchDug, Transferred = p.Transferred,
            RailReady = p.RailReady, DiscountReady = p.DiscountReady, HasSpent = p.Spent > 0, Manpower = p.Manpower, CanRecruit = p.CanRecruit, EnemyManpower = g.Players[(int)foe].Manpower,
            ProducedInLane = (bool[])p.ProducedInLane.Clone(), DecoyInLane = [.. p.DecoyInLane], Fueled = (bool[])p.Fueled.Clone(), FuelCost = g.FuelCost, JudgeTurn = g.Config.JudgeTurn, Finale = g.Finale, Lead = g.Lead(me),
            LastingDecoys = g.Config.LastingDecoys, CanPlan = g.IsPlanTurn && !p.Planned,
            NextPlanTurn = g.Config.PlanInterval > 0 ? (g.Turn + g.Config.PlanInterval - 1) / g.Config.PlanInterval * g.Config.PlanInterval : 0,
            CanGuard = g.Players[(int)foe].Pending && p.Guard < 0, Feints = g.Config.Feints, ArtilleryFirst = g.Config.ArtilleryFirst, DugIn = g.Config.DugIn,
            MySigns = [.. p.Signs], EnemySigns = [.. g.Players[(int)foe].Signs],
            MyMain = p.Main, MyGuard = p.Guard, MyKind = p.Kind, MyCounter = p.Counter, PlanKinds = g.Config.PlanKinds,
            EnemyKind = g.Config.SeesPlans[(int)me] ? g.Players[(int)foe].Kind : null,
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
                l.Front(me), l.Front(foe), l.Landing(me, false), l.Landing(me, true), Lane.Dir(me), l.Owned(me), l.Owned(foe), l.Pinned[(int)foe])).ToArray()
        };
    }
}
