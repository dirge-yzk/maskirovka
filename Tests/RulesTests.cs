using FogFront.Rules;
using Xunit;

public class RulesTests
{
    static Game New(int seed = 1)
    {
        var g = new Game(new Config { OpeningForces = false, Reserve = 0, MobilizationCoins = 0, Durability = 6, CapitalDurability = 12 }, seed); // 小さな盤面で確かめる
        foreach (var c in g.Lanes.SelectMany(l => l.Cells)) c.Trench = false; // 塹壕は各テストで明示する
        return g;
    }
    static void Put(Game g, int lane, int cell, UnitType t, bool trench = false)
    {
        g.Lanes[lane].Cells[cell].Unit = new Unit(t, 1);
        if (trench) g.Lanes[lane].Cells[cell].Trench = true;
    }
    static void End(Game g, int n = 1) { for (int i = 0; i < n; i++) g.Apply(new EndTurn()); }
    static void Give(Game g, params Card[] cards) { var h = g.Players[(int)g.Current].Hand; h.Clear(); h.AddRange(cards); }

    // 紙の上の試算に「突破」を反映（1ターン目に配置、無抵抗）：到着に3ターン、攻撃は歩兵30回・中戦車10回（首都は耐久12）
    [Theory]
    [InlineData(UnitType.Infantry, 30 + 3)]
    [InlineData(UnitType.MediumTank, 10 + 3)]
    public void UnopposedWinTurnMatchesPaper(UnitType t, int expected)
    {
        var g = New();
        Give(g, Card.Factory, Card.Factory);
        g.Apply(new Produce(t, 1));
        while (!g.Over) End(g);
        Assert.Equal(Nation.Germany, g.Winner);
        Assert.Equal(expected, g.Turn);
    }

    [Fact]
    public void TrenchStopsInfantryButNotTank()
    {
        var g = New();
        Put(g, 0, 4, UnitType.Infantry, trench: true); Put(g, 0, 3, UnitType.Infantry);
        Put(g, 1, 4, UnitType.Infantry, trench: true); Put(g, 1, 3, UnitType.MediumTank);
        g.Lanes[1].Cells[4].Unit!.Hp = 2;
        End(g, 2);
        Assert.Equal(3, g.Lanes[0].Cells[4].Unit!.Hp);
        Assert.Null(g.Lanes[1].Cells[4].Unit);
        Assert.Equal(5, g.Lanes[1].Cells[4].Durability); // 余剰1がマスへ
    }

    [Fact]
    public void AntiTankKillsMediumTank()
    {
        var g = New();
        Put(g, 0, 4, UnitType.AntiTank); Put(g, 0, 3, UnitType.MediumTank);
        End(g);
        Assert.Null(g.Lanes[0].Cells[3].Unit);
    }

    [Fact]
    public void AntiTankAmbushesAttackingTank()
    {
        var g = New();
        Put(g, 0, 3, UnitType.MediumTank); Put(g, 0, 4, UnitType.AntiTank);
        Put(g, 1, 3, UnitType.HeavyTank); Put(g, 1, 4, UnitType.AntiTank);
        g.Lanes[0].Cells[4].Unit!.Hp = 1;
        g.Apply(new EndTurn());               // ソ連の処理で先に撃つ。中戦車も重戦車も一撃
        Assert.Null(g.Lanes[0].Cells[3].Unit);
        Assert.Null(g.Lanes[1].Cells[3].Unit);
        Put(g, 2, 3, UnitType.HeavyTank); Put(g, 2, 4, UnitType.AntiTank);
        g.Apply(new EndTurn());               // 戦車から攻撃しても、待ち伏せで先に撃たれる
        Assert.Null(g.Lanes[2].Cells[3].Unit);
        Assert.NotNull(g.Lanes[2].Cells[4].Unit);
    }

    [Fact]
    public void RelieveSwapsFrontAndSharesLimitWithTransfer()
    {
        var g = New();
        Put(g, 0, 3, UnitType.Infantry); Put(g, 0, 2, UnitType.AntiTank); Put(g, 1, 1, UnitType.Infantry);
        g.Apply(new Relieve(0));
        Assert.Equal(UnitType.AntiTank, g.Lanes[0].Cells[3].Unit!.Type);
        Assert.Throws<IllegalActionException>(() => g.Apply(new Transfer(1, 1, 2)));
    }

    [Fact]
    public void ReorganizeUpgradesOneStep()
    {
        var g = New();
        Give(g, Card.Reorganize, Card.Mefo);
        Assert.Throws<IllegalActionException>(() => g.Apply(new PlayCard(Card.Reorganize, Trash: Card.Mefo, Gain: Card.Factory)));
        g.Apply(new PlayCard(Card.Reorganize, Trash: Card.Mefo, Gain: Card.Truck));
        Assert.DoesNotContain(Card.Mefo, g.Players[0].Hand);
        Assert.Contains(Card.Truck, g.Players[0].Discard);
    }

    [Fact]
    public void ReserveCellsStayOwnedAndMobilizationHelpsTheCorneredSide()
    {
        var g = new Game(new Config { OpeningForces = false }, 1);
        var l = g.Lanes[0];
        Assert.Equal(12, l.Cells.Length);
        Assert.Equal(1, l.Landing(Nation.Germany, false)); // 首都の1つ後ろに届く
        l.Border = 9; // ソ連は首都（9番）だけ
        Assert.Equal(1, l.Owned(Nation.Soviet));
        g.Apply(new EndTurn());
        Assert.Equal(6, g.Players[1].Bonus);
        Assert.Equal(10, l.Landing(Nation.Soviet, false));
    }

    [Fact]
    public void AfterManpowerRunsOutOnlyOneUnitPerTurn()
    {
        var g = New();
        g.Players[0].Manpower = 1;
        Give(g, Card.Factory, Card.Factory);
        g.Apply(new Produce(UnitType.Infantry, 0));
        g.Apply(new Produce(UnitType.Infantry, 1));
        Assert.Throws<IllegalActionException>(() => g.Apply(new Produce(UnitType.Infantry, 2)));
        g.Apply(new Produce(UnitType.Decoy, 2));
    }

    [Theory]
    [InlineData(UnitType.Infantry, UnitType.Infantry)]  // 敵が歩兵なら歩兵が前へ
    [InlineData(UnitType.MediumTank, UnitType.AntiTank)] // 敵が戦車なら対戦車砲が残る
    public void InfantryPassesAntiTankUnlessFacingTank(UnitType foe, UnitType expectedFront)
    {
        var g = New();
        Put(g, 0, 3, UnitType.AntiTank); Put(g, 0, 2, UnitType.Infantry); Put(g, 0, 4, foe);
        g.Lanes[0].Cells[4].Unit!.Hp = 50;
        End(g, 1); // ソ連の攻撃を避けるため、盤面を戻してから確かめる
        g.Lanes[0].Cells[3].Unit = new Unit(UnitType.AntiTank, 1); g.Lanes[0].Cells[2].Unit = new Unit(UnitType.Infantry, 1);
        End(g, 1);
        Assert.Equal(expectedFront, g.Lanes[0].Cells[3].Unit!.Type);
    }

    [Fact]
    public void LaborDraftChainsActionsIntoTotalWar()
    {
        var g = New();
        var p = g.Players[0];
        Give(g, Card.LaborDraft, Card.PlannedEconomy, Card.TotalWar);
        p.Draw.Clear(); p.Discard.Clear();
        p.Draw.AddRange([Card.Mefo, Card.Mefo]);
        g.Apply(new PlayCard(Card.LaborDraft));     // 行動 1-1+2 = 2
        g.Apply(new PlayCard(Card.PlannedEconomy)); // 行動 2、+1コイン
        g.Apply(new PlayCard(Card.TotalWar));       // 2 + 先に使った2枚
        Assert.Equal(1, p.Actions);
        Assert.Equal(5, p.Coins);
        g.Apply(new EndTurn());
        Assert.Equal(1, p.Actions);
        Assert.Equal(0, p.Bonus);
    }

    [Fact]
    public void PlayedCardCannotBeRedrawnInTheSameTurn()
    {
        var g = New();
        var p = g.Players[0];
        Give(g, Card.LaborDraft);
        p.Draw.Clear(); p.Discard.Clear();
        g.Apply(new PlayCard(Card.LaborDraft));
        Assert.Empty(p.Hand);
        Assert.Contains(Card.LaborDraft, p.AllCards);
        g.Apply(new EndTurn());
        Assert.Contains(Card.LaborDraft, p.Hand);
    }

    [Fact]
    public void OffensiveMovesOnlyTheChosenLane()
    {
        var g = New();
        Put(g, 0, 3, UnitType.MediumTank); Put(g, 1, 3, UnitType.MediumTank);
        Give(g, Card.Offensive);
        g.Apply(new PlayCard(Card.Offensive, Lane: 0));
        Assert.Equal(3, g.Lanes[0].Cells[4].Durability);
        Assert.Equal(6, g.Lanes[1].Cells[4].Durability);
    }

    [Fact]
    public void FuelPushIsPaidAndOncePerLane()
    {
        var g = New();
        Put(g, 0, 3, UnitType.MediumTank);
        Give(g, Card.HeavyIndustry, Card.HeavyIndustry, Card.HeavyIndustry, Card.HeavyIndustry);
        Assert.Throws<IllegalActionException>(() => g.Apply(new FuelPush(1))); // 部隊がいない
        g.Apply(new FuelPush(0));
        Assert.Equal(3, g.Lanes[0].Cells[4].Durability);
        Assert.Equal(16 - g.Config.FuelCost, g.Players[0].Coins);
        Assert.Throws<IllegalActionException>(() => g.Apply(new FuelPush(0)));
    }

    [Fact]
    public void TankOvertakesInfantry()
    {
        var g = New();
        Put(g, 0, 3, UnitType.Infantry); Put(g, 0, 2, UnitType.MediumTank);
        End(g, 2);
        Assert.Equal(UnitType.MediumTank, g.Lanes[0].Cells[3].Unit!.Type);
        Assert.Equal(UnitType.Infantry, g.Lanes[0].Cells[2].Unit!.Type);
    }

    [Fact]
    public void OnlyCurrentSideMoves()
    {
        var g = New();
        Put(g, 0, 0, UnitType.Infantry); Put(g, 0, 7, UnitType.Infantry);
        End(g);
        Assert.NotNull(g.Lanes[0].Cells[0].Unit);
        Assert.NotNull(g.Lanes[0].Cells[6].Unit);
    }

    [Fact]
    public void ViewHidesRearUnitsAndShowsOnlyTotals()
    {
        var g = New();
        Give(g, Card.Factory, Card.Factory, Card.Factory);
        g.Apply(new Produce(UnitType.MediumTank, 0));
        g.Apply(new Produce(UnitType.AntiTank, 1));
        End(g);
        var v = PlayerView.Of(g, Nation.Soviet);
        Assert.NotNull(v.Lanes[0].Cells[0].Unit);
        Assert.Null(v.Lanes[0].Cells[0].Unit!.Type);
        Assert.Equal(new SpendReport(1, Data.Cost(UnitType.AntiTank) + Data.Cost(UnitType.MediumTank), 2), v.EnemyReports[0]);
        End(g, 5);
        Assert.Equal(UnitType.MediumTank, PlayerView.Of(g, Nation.Soviet).Lanes[0].Cells[3].Unit!.Type);
    }

    [Fact]
    public void PurgeLeavesDeckAndOnlyOneCardPerTurn()
    {
        var g = New();
        End(g);
        Give(g, Card.Purge, Card.Purge);
        int before = g.Players[1].AllCards.Count();
        g.Apply(new PlayCard(Card.Purge));
        Assert.Equal(before - 1, g.Players[1].AllCards.Count());
        Assert.Throws<IllegalActionException>(() => g.Apply(new PlayCard(Card.Purge)));
    }

    [Fact]
    public void IllegalActionsAreRejected()
    {
        var g = New();
        Give(g, Card.Factory, Card.Factory);
        Assert.Throws<IllegalActionException>(() => g.Apply(new Produce(UnitType.HeavyTank, 0)));
        g.Apply(new Produce(UnitType.Infantry, 0));
        Assert.Throws<IllegalActionException>(() => g.Apply(new Produce(UnitType.Infantry, 0)));
        Assert.Throws<IllegalActionException>(() => g.Apply(new Transfer(0, 0, 2)));
        g.Apply(new Transfer(0, 0, 1));
        Assert.NotNull(g.Lanes[1].Cells[0].Unit);
    }

    [Fact]
    public void ArtilleryFiresFromSecondRankAndStaysThere()
    {
        var g = New();
        Put(g, 0, 2, UnitType.Artillery); Put(g, 0, 4, UnitType.Infantry, trench: true);
        End(g, 2);
        Assert.Equal(2, g.Lanes[0].Cells[4].Unit!.Hp); // 塹壕の歩兵にも効く
        End(g, 4);
        Assert.Null(g.Lanes[0].Cells[4].Unit);
        Assert.Equal(UnitType.Artillery, g.Lanes[0].Cells[2].Unit!.Type);
        End(g, 2);
        Assert.Equal(6, g.Lanes[0].Cells[4].Durability); // マスは削れない
    }

    [Theory]
    [InlineData(UnitType.AntiTank, false, 0)] // 体力1の支援部隊は倒れる
    [InlineData(UnitType.HeavyTank, true, 0)] // 頑丈な部隊は、公開されて1ダメージ
    [InlineData(UnitType.Decoy, false, 1)]    // 囮は消え、出した側が引く
    public void ArtilleryAlsoHitsTheCellBehindTheFront(UnitType behind, bool survives, int drawn)
    {
        var g = New();
        End(g);
        Put(g, 0, 3, UnitType.HeavyTank); Put(g, 0, 2, behind); Put(g, 0, 5, UnitType.Artillery);
        End(g);
        int hand = g.Players[0].Hand.Count;
        g.Lanes[0].Cells[2].Unit = new Unit(behind, 1);
        End(g);
        Assert.Equal(Data.MaxHp(UnitType.HeavyTank) - 1, g.Lanes[0].Cells[3].Unit!.Hp);
        var hit = g.Lanes[0].Cells[2].Unit;
        Assert.Equal(survives, hit != null);
        if (hit != null) Assert.Equal((Data.MaxHp(behind) - 1, true), (hit.Hp, hit.Revealed));
        Assert.Equal(5 + drawn, g.Players[0].Hand.Count);
        Assert.Equal(5, hand);
    }

    [Fact]
    public void DecoyLooksExpensiveAndWaitsBehindTheFront()
    {
        var g = New();
        Give(g, Card.Factory, Card.Factory);
        g.Apply(new Produce(UnitType.Decoy, 0, Overpay: 4));
        End(g);
        var v = PlayerView.Of(g, Nation.Soviet);
        Assert.Equal(new SpendReport(1, 5, 1), v.EnemyReports[0]);
        Assert.Null(v.Lanes[0].Cells[0].Unit!.Type);
        End(g, 9);
        Assert.Equal(UnitType.Decoy, g.Lanes[0].Cells[2].Unit!.Type); // 前線（3番）には出ない
        Assert.Null(PlayerView.Of(g, Nation.Soviet).Lanes[0].Cells[2].Unit!.Type);
    }

    [Fact]
    public void OthersPassDecoy()
    {
        var g = New();
        Put(g, 0, 2, UnitType.Decoy); Put(g, 0, 1, UnitType.Infantry);
        End(g, 4);
        Assert.Equal(UnitType.Infantry, g.Lanes[0].Cells[3].Unit!.Type);
        Assert.Equal(UnitType.Decoy, g.Lanes[0].Cells[2].Unit!.Type);
    }

    [Fact]
    public void DecoyExposedByTheEnemyDrawsACardButNotWhenSelfExposed()
    {
        var g = New();
        Put(g, 0, 4, UnitType.MediumTank); Put(g, 0, 2, UnitType.Decoy);
        g.Lanes[0].Cells[3].Durability = 0;
        End(g); // ソ連が前線を制圧し、囮が新しい前線になる
        Assert.Null(g.Lanes[0].Cells[2].Unit);
        Assert.Equal(6, g.Players[0].Hand.Count);
        End(g);
        Put(g, 1, 3, UnitType.Infantry); Put(g, 1, 2, UnitType.Decoy);
        int hand = g.Players[0].Hand.Count;
        g.Apply(new Relieve(1));
        Assert.Equal(hand, g.Players[0].Hand.Count);
        Assert.Equal([1, 0], g.Log.Where(e => e.Kind == EventKind.DecoyExposed).Select(e => e.Amount));
    }

    [Fact]
    public void RealUnitsCanBeOverpaid()
    {
        var g = New();
        Give(g, Card.Factory, Card.Factory);
        g.Apply(new Produce(UnitType.Infantry, 0, Overpay: 4));
        End(g);
        Assert.Equal(new SpendReport(1, 6, 1), PlayerView.Of(g, Nation.Soviet).EnemyReports[0]);
    }

    [Theory]
    [InlineData(0, 2, 4)] // 読まれなければ、通常と合わせて2回攻撃する
    [InlineData(2, 5, 1)] // 読まれたら、攻撃は1回で先頭が3ダメージを受ける
    public void MainAttackDependsOnTheEnemyGuard(int guard, int durability, int hp)
    {
        var g = New();
        End(g, 4); // 3ターン目
        Put(g, 2, 3, UnitType.MediumTank);
        g.Lanes[2].Cells[4].Durability = 8;
        Assert.Throws<IllegalActionException>(() => g.Apply(new Guard(0))); // 敵の作戦がまだない
        g.Apply(new Plan(2));
        Assert.Throws<IllegalActionException>(() => g.Apply(new Plan(1)));
        End(g);
        Assert.Equal(-1, PlayerView.Of(g, Nation.Soviet).EnemyMain);
        g.Apply(new Guard(guard));
        End(g);
        Assert.Equal(durability, g.Lanes[2].Cells[4].Durability);
        Assert.Equal(hp, g.Lanes[2].Cells[3].Unit!.Hp);
        Assert.Throws<IllegalActionException>(() => g.Apply(new Plan(1))); // 4ターン目は作戦ターンではない
        Assert.Equal(-1, g.Players[1].Guard);
    }

    [Theory]
    [InlineData(-1, 0)] // 予備を置かない
    [InlineData(2, 0)]  // 主攻を読む
    [InlineData(0, Data.LureDraw)] // 囮に引っかかる
    public void DecoysShowTheSameSignAsTheMainAttackAndAreSpent(int guard, int drawn)
    {
        var g = New();
        End(g, 4);
        Put(g, 0, 1, UnitType.Decoy); Put(g, 2, 1, UnitType.HeavyTank);
        Give(g, Card.Factory, Card.Factory, Card.Factory, Card.Factory); // 後で3枚引けるだけの札を残す
        Assert.Throws<IllegalActionException>(() => g.Apply(new Plan(0))); // 囮がいる戦線は主攻にできない
        g.Apply(new Plan(2));
        Assert.Throws<IllegalActionException>(() => g.Apply(new Produce(UnitType.Decoy, 2))); // 後から置いて偵察をだますこともできない
        End(g);
        var v = PlayerView.Of(g, Nation.Soviet);
        Assert.Equal([true, false, true], v.EnemySigns);
        Assert.Equal(-1, v.EnemyMain);
        Assert.DoesNotContain(g.Log, e => e.Kind == EventKind.AttackSign && e.Unit != null);
        int hand = g.Players[0].Hand.Count;
        if (guard >= 0) g.Apply(new Guard(guard));
        End(g);
        Assert.DoesNotContain(g.Lanes[0].Cells, c => c.Unit != null);                      // 偽の気配を出した囮は消える
        Assert.Contains(g.Lanes[2].Cells, c => c.Unit?.Type == UnitType.HeavyTank);
        Assert.Equal(hand + drawn, g.Players[0].Hand.Count);
        Assert.All(PlayerView.Of(g, Nation.Germany).MySigns, Assert.False);
    }

    [Fact]
    public void FeintWithoutAMainAttackDrawsNothing()
    {
        var g = New();
        End(g, 4);
        Put(g, 0, 1, UnitType.Decoy);
        g.Apply(new Plan(-1));
        End(g);
        Assert.Equal([true, false, false], PlayerView.Of(g, Nation.Soviet).EnemySigns);
        g.Apply(new Guard(0));
        int hand = g.Players[0].Hand.Count;
        End(g);
        Assert.Equal(hand, g.Players[0].Hand.Count);
        Assert.DoesNotContain(g.Log, e => e.Kind is EventKind.MainAttack or EventKind.MainAttackRead);
    }

    [Fact]
    public void SecondPlayersMainAttackCanBeGuardedAfterSeeingTheSigns()
    {
        var g = New();
        End(g, 5); // 3ターン目、ソ連
        g.Apply(new Plan(1));
        End(g);
        Assert.Equal([false, true, false], PlayerView.Of(g, Nation.Germany).EnemySigns);
        g.Apply(new Guard(1));
        End(g);
        Assert.Contains(g.Log, e => e.Kind == EventKind.MainAttackRead && e.Side == Nation.Germany && e.Lane == 1);
    }

    [Theory]
    [InlineData(-1, 20 - 3 - 3 * 3, 0, 2, 6)] // 通常の攻撃と、主攻の1回に賭け金2の2回。賭け金は戻る
    [InlineData(2, 20 - 3, 2, 0, 5)]          // 読まれたら賭け金は相手のものになり、反撃は3から1に減る
    public void StakeRepeatsTheMainAttackOrGoesToTheReader(int guard, int durability, int spoils, int refund, int hp)
    {
        var g = New();
        End(g, 4);
        Put(g, 2, 3, UnitType.HeavyTank);
        g.Lanes[2].Cells[4].Durability = 20; // 差がわかるように厚くする
        Give(g, Card.Factory);
        Assert.Throws<IllegalActionException>(() => g.Apply(new Plan(2, 4)));
        Assert.Throws<IllegalActionException>(() => g.Apply(new Plan(-1, 1)));
        g.Apply(new Plan(2, 2));
        Assert.Equal(1, g.Players[0].Coins);
        End(g);
        if (guard >= 0) g.Apply(new Guard(guard));
        End(g);
        Assert.Equal(durability, g.Lanes[2].Cells[4].Durability);
        Assert.Equal(refund, g.Players[0].Bonus);
        Assert.Equal(hp, g.Lanes[2].Cells[3].Unit!.Hp);
        Assert.Equal(0, g.Players[0].Stake);
        End(g);
        Assert.Equal(spoils, g.Players[1].Bonus);
        End(g, 2);
        Assert.Equal(0, g.Players[1].Bonus); // 1回だけ
    }

    [Fact]
    public void OpeningForcesAreHiddenAndCanBeRearrangedOnceOnTheFirstTurn()
    {
        var g = new Game(new Config(), 3);
        UnitType Rear(Nation s, int lane) => g.Lanes[lane].Cells[g.Lanes[lane].Front(s) - Lane.Dir(s)].Unit!.Type;
        foreach (var s in new[] { Nation.Germany, Nation.Soviet })
        {
            Assert.Equal(Data.OpeningRear.Order(), Enumerable.Range(0, 3).Select(i => Rear(s, i)).Order());
            Assert.True(g.CanDeploy(s) == (s == g.Current));
            foreach (var l in PlayerView.Of(g, Game.Other(s)).Lanes)
            {
                Assert.Equal(UnitType.Infantry, l.Cells[l.EnemyFront].Unit!.Type);
                Assert.Null(l.Cells[l.EnemyFront + l.Dir].Unit!.Type);
            }
            Assert.Throws<IllegalActionException>(() => g.Apply(new Deploy(1, 1)));
            g.Apply(new Deploy(2, 0));
            Assert.Equal([UnitType.AntiTank, UnitType.MediumTank, UnitType.Engineer], Enumerable.Range(0, 3).Select(i => Rear(s, i)));
            Assert.Throws<IllegalActionException>(() => g.Apply(new Deploy(0, 1)));
            Assert.DoesNotContain(g.Log, e => e.Unit != null); // 選び直したことも、中身も公開しない
            End(g);
        }
        Assert.Equal(2, g.Turn);
        Assert.False(g.CanDeploy(Nation.Germany));
        Assert.Equal(UnitType.MediumTank, g.Lanes[1].Cells[g.Lanes[1].Front(Nation.Germany)].Unit!.Type); // 2ターン目から動く
    }

    [Fact]
    public void SecondPlayerStartsWithExtraCoins()
    {
        var g = new Game(new Config(), 3);
        Assert.Equal(0, g.Players[0].Bonus);
        End(g);
        Assert.Equal(g.Config.SecondCoins, g.Players[1].Bonus);
        End(g, 2);
        Assert.Equal(0, g.Players[1].Bonus);
    }

    [Fact]
    public void EnemySeesOnlyTheSumOfStakeAndDecoySpending()
    {
        var g = New();
        End(g, 4);
        Give(g, Card.Factory, Card.Factory);
        g.Apply(new Produce(UnitType.Decoy, 0, Overpay: 1));
        g.Apply(new Plan(2, 1));
        End(g);
        var v = PlayerView.Of(g, Nation.Soviet);
        Assert.Equal(3, v.EnemyPlanCoins);
        Assert.Equal(2, g.Players[0].Reports[^1].Coins); // 賭け金は生産の報告に混ざらない
        Assert.Equal(3, Assert.Single(g.Log, e => e.Kind == EventKind.PlanFunded).Amount);
        End(g);
        Assert.Equal(0, PlayerView.Of(g, Nation.Soviet).EnemyPlanCoins);
    }

    [Fact]
    public void ScoutRevealsOneHiddenCardInASignedLane()
    {
        var g = New();
        End(g, 4);
        Put(g, 0, 1, UnitType.Decoy); Put(g, 2, 1, UnitType.HeavyTank); Put(g, 1, 1, UnitType.Infantry);
        g.Apply(new Plan(2));
        End(g);
        Give(g, Card.Factory, Card.Factory);
        Assert.Throws<IllegalActionException>(() => g.Apply(new Scout(1, 1))); // 気配がない
        Assert.Throws<IllegalActionException>(() => g.Apply(new Scout(2, 2))); // 空のマス
        g.Apply(new Scout(2, 1));
        Assert.Equal(4, g.Players[1].Coins);
        Assert.Equal(UnitType.HeavyTank, PlayerView.Of(g, Nation.Soviet).Lanes[2].Cells[1].Unit!.Type);
        Assert.Null(PlayerView.Of(g, Nation.Soviet).Lanes[0].Cells[1].Unit!.Type);
        Assert.Throws<IllegalActionException>(() => g.Apply(new Scout(0, 1))); // 1ターン1回
    }

    [Fact]
    public void ScoutedDecoyVanishesAndItsOwnerDrawsNothing()
    {
        var g = New();
        End(g, 4);
        Put(g, 0, 1, UnitType.Decoy);
        g.Apply(new Plan(2));
        End(g);
        Give(g, Card.Factory);
        int hand = g.Players[0].Hand.Count;
        g.Apply(new Scout(0, 1));
        Assert.Null(g.Lanes[0].Cells[1].Unit);
        Assert.Equal(hand, g.Players[0].Hand.Count);
        Assert.Equal(UnitType.Decoy, Assert.Single(g.Log, e => e.Kind == EventKind.Scouted).Unit);
    }

    [Fact]
    public void DecoyTakesTheBombInsteadOfTheFront()
    {
        var g = New();
        End(g);
        Put(g, 1, 3, UnitType.MediumTank); Put(g, 1, 1, UnitType.Decoy);
        Put(g, 2, 3, UnitType.MediumTank);
        g.Players[1].Planes.AddRange([new(PlaneType.Bomber, Zone.Battlefield, 1), new(PlaneType.Bomber, Zone.Battlefield, 2)]);
        End(g, 2);
        Assert.Equal(Data.MaxHp(UnitType.MediumTank), g.Lanes[1].Cells[3].Unit!.Hp); // 囮が身代わりになった
        Assert.Null(g.Lanes[1].Cells[1].Unit);
        Assert.Equal(6, g.Players[0].Hand.Count);
        Assert.Null(g.Lanes[2].Cells[3].Unit); // 囮のいない戦線では、中戦車も一撃
        Assert.Empty(g.Players[1].Planes);
    }

    [Fact]
    public void OneFighterAndOneBomberCanBeBuiltEachTurn()
    {
        var g = New();
        Give(g, Card.HeavyIndustry, Card.HeavyIndustry, Card.HeavyIndustry);
        g.Apply(new ProducePlane(PlaneType.Fighter, Zone.Battlefield, 0));
        g.Apply(new ProducePlane(PlaneType.Bomber, Zone.Battlefield, 1));
        Assert.Throws<IllegalActionException>(() => g.Apply(new ProducePlane(PlaneType.Fighter, Zone.Battlefield, 2)));
        Assert.Throws<IllegalActionException>(() => g.Apply(new ProducePlane(PlaneType.Bomber, Zone.Battlefield, 2)));
    }

    [Fact]
    public void DogfightTradesFightersAndTheSurvivorSpotsTheRearmostCard()
    {
        var g = New();
        Put(g, 1, 6, UnitType.Infantry); Put(g, 1, 7, UnitType.HeavyTank);
        g.Players[0].Planes.AddRange([new(PlaneType.Fighter, Zone.Battlefield, 1), new(PlaneType.Fighter, Zone.Battlefield, 1), new(PlaneType.Fighter, Zone.Battlefield, 0)]);
        g.Players[1].Planes.AddRange([new(PlaneType.Fighter, Zone.Battlefield, 1), new(PlaneType.Fighter, Zone.Battlefield, 0), new(PlaneType.Fighter, Data.Home(Nation.Soviet), 0)]);
        End(g); // ソ連の手番の開始時に相打ち。ソ連側は残らない
        Assert.All(g.Players[1].Superior, Assert.False);
        Assert.Equal(1, Assert.Single(g.Players[0].Planes).Lane);
        Assert.Equal(Zone.SovietHome, Assert.Single(g.Players[1].Planes).Zone); // 本国の戦闘機は巻き込まれない
        End(g);
        Assert.Equal([false, true, false], PlayerView.Of(g, Nation.Soviet).EnemySuperiority);
        var found = Assert.Single(g.Log, e => e.Kind == EventKind.Scouted);
        Assert.Equal((Nation.Germany, 1, UnitType.HeavyTank), (found.Side, found.Lane, found.Unit!.Value));
        Assert.Single(g.Players[0].Planes); // 制空権を取った戦闘機は失われない
    }

    [Fact]
    public void DecoySpottedFromTheAirLetsItsOwnerDraw()
    {
        var g = New();
        End(g);
        Put(g, 1, 1, UnitType.Decoy);
        g.Players[1].Planes.Add(new(PlaneType.Fighter, Zone.Battlefield, 1));
        End(g);
        int hand = g.Players[0].Hand.Count;
        End(g);
        Assert.Null(g.Lanes[1].Cells[1].Unit);
        Assert.Equal(6, g.Players[0].Hand.Count);
        Assert.Equal(5, hand);
    }

    [Fact]
    public void ExposedDecoyMarksItsSignAsFake()
    {
        var g = New();
        End(g, 4);
        Put(g, 0, 1, UnitType.Decoy); Put(g, 2, 1, UnitType.HeavyTank);
        g.Apply(new Plan(2));
        End(g);
        Give(g, Card.Factory);
        Assert.All(PlayerView.Of(g, Nation.Soviet).EnemyFakes, Assert.False);
        g.Apply(new Scout(0, 1));
        Assert.Equal([true, false, false], PlayerView.Of(g, Nation.Soviet).EnemyFakes);
        End(g);
        Assert.All(PlayerView.Of(g, Nation.Soviet).EnemyFakes, Assert.False);
    }

    [Fact]
    public void FightersStopUnescortedBomberAndBothAreSpent()
    {
        var g = New();
        Put(g, 1, 4, UnitType.MediumTank);
        g.Players[0].Planes.Add(new(PlaneType.Bomber, Zone.Battlefield, 1));
        g.Players[1].Planes.AddRange([new(PlaneType.Fighter, Zone.Battlefield, 1), new(PlaneType.Fighter, Zone.Battlefield, 1)]);
        End(g, 2);
        Assert.Equal(4, g.Lanes[1].Cells[4].Unit!.Hp);
        Assert.Empty(g.Players[0].Planes);
        Assert.Single(g.Players[1].Planes);
    }

    [Fact]
    public void EscortedBomberGetsThroughAndRaidsAreOnePerTurn()
    {
        var g = New();
        Put(g, 1, 4, UnitType.HeavyTank);
        g.Players[0].Planes.AddRange([new(PlaneType.Bomber, Zone.Battlefield, 1), new(PlaneType.Fighter, Zone.Battlefield, 1), new(PlaneType.Bomber, Zone.SovietHome, 0), new(PlaneType.Bomber, Zone.SovietHome, 0)]);
        g.Players[1].Planes.AddRange([new(PlaneType.Fighter, Zone.Battlefield, 1), new(PlaneType.Fighter, Zone.Battlefield, 0)]);
        End(g, 2);
        Assert.Equal(Data.MaxHp(UnitType.HeavyTank) - Data.BombDamage, g.Lanes[1].Cells[4].Unit!.Hp);
        Assert.Equal(1, g.Players[1].AllCards.Count(c => c == Card.RaidDamage));
        Assert.Single(g.Players[0].Planes);
        Assert.Equal(0, Assert.Single(g.Players[1].Planes).Lane); // 別の戦線の戦闘機は関わらない
    }

    [Fact]
    public void EnemyPlaneTypeIsHidden()
    {
        var g = New();
        g.Players[0].Planes.Add(new(PlaneType.Bomber, Zone.Battlefield, 2));
        Assert.Equal(new PlaneView(null, Zone.Battlefield, -1), PlayerView.Of(g, Nation.Soviet).EnemyPlanes[0]);
    }

    [Fact]
    public void MarketRefillsAfterPurchase()
    {
        var g = New();
        Give(g, Card.Factory, Card.Factory, Card.Factory);
        g.Apply(new BuyCard(g.Market[0]));
        Assert.Equal(5, g.Market.Count);
        Assert.Equal(Data.MarketDeck().Count - 6, g.MarketDeck.Count);
    }

    [Fact]
    public void BreakthroughCapturesOnKillOnlyWhenDurabilityIsGone()
    {
        foreach (var (dur, border) in new[] { (1, 5), (6, 4) })
        {
            var g = new Game(new Config { Reserve = 0 }, 1);
            Put(g, 0, 3, UnitType.MediumTank); Put(g, 0, 4, UnitType.Infantry);
            foreach (var c in g.Lanes[0].Cells) c.Trench = false;
            g.Lanes[0].Cells[4].Durability = dur;
            g.Lanes[0].Cells[4].Unit!.Hp = 2;
            End(g, 2);
            Assert.Equal(border, g.Lanes[0].Border);
        }
    }

    [Fact]
    public void NpcNeverPlaysIllegallyAndGamesFinish()
    {
        for (int seed = 0; seed < 30; seed++)
        {
            var g = new Game(new Config { Air = seed % 2 == 0 }, seed);
            var p = new Brain().Mutate(new Random(seed), 3);
            Npc[] n = [new(p, seed), new(p, seed + 99)];
            while (!g.Over) g.Apply(n[(int)g.Current].Decide(PlayerView.Of(g, g.Current)));
            Assert.True(g.Over);
        }
    }

    [Fact]
    public void MatchPlaysThroughLegalActionsAndSaveRestoresIt()
    {
        for (int seed = 0; seed < 6; seed++)
        {
            var m = new Match((Nation)(seed % 2), seed);
            var rng = new Random(seed);
            for (int step = 0; step < 60 && !m.Game.Over; step++)
            {
                while (m.StepNpc()) { }
                if (m.Game.Over) break;
                var legal = m.LegalActions();
                Assert.Contains(new EndTurn(), legal);
                Assert.Null(m.Try(legal[rng.Next(legal.Count)]));
            }
            var back = Match.Load(m.Save());
            Assert.Equal(m.Game.Turn, back.Game.Turn);
            Assert.Equal(m.Game.Log, back.Game.Log);
            Assert.Equal(m.View.Hand, back.View.Hand);
            Assert.Equal(m.View.Coins, back.View.Coins);
        }
    }

    [Fact]
    public void WhyNotExplainsWithoutChangingTheGame()
    {
        var m = new Match(Nation.Germany, 1);
        int coins = m.View.Coins;
        Assert.Equal("コインが足りません", m.WhyNot(new Produce(UnitType.HeavyTank, 0)));
        Assert.Null(m.WhyNot(new Produce(UnitType.Infantry, 0)));
        Assert.NotNull(m.WhyNot(new Produce(UnitType.Infantry, 9)));
        Assert.Equal(coins, m.View.Coins);
        Assert.Empty(m.Game.History);
    }

    [Fact]
    public void PurchasesArePublicButHiddenUnitsNeverReachTheLog()
    {
        var g = New();
        Give(g, Card.HeavyIndustry, Card.HeavyIndustry, Card.HeavyIndustry);
        g.Apply(new BuyCard(Card.Truck));
        g.Apply(new Produce(UnitType.MediumTank, 0));
        Assert.Equal(new Purchase(1, Card.Truck), PlayerView.Of(g, Nation.Soviet).EnemyPurchases[0]);
        Assert.DoesNotContain(g.Log, e => e.Unit != null);
    }

    [Fact]
    public void EveryCardAndUnitHasANameAndDescription()
    {
        Assert.Equal(Enum.GetValues<Card>().Length, Enum.GetValues<Card>().Select(Names.Of).Distinct().Count());
        Assert.All(Enum.GetValues<Card>(), c => Assert.NotEmpty(Names.Describe(c)));
        Assert.Equal(Enum.GetValues<UnitType>().Length, Enum.GetValues<UnitType>().Select(Names.Kind).Distinct().Count());
    }
}
