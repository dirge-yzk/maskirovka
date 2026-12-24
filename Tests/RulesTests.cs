using FogFront.Rules;
using Xunit;

public class RulesTests
{
    static Game New(int seed = 1)
    {
        var g = new Game(new Config { Reserve = 0, MobilizationCoins = 0, Durability = 6, CapitalDurability = 12 }, seed); // 小さな盤面で確かめる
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
        var g = new Game(new Config(), 1);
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
        Assert.Equal(new SpendReport(1, 9, 2), v.EnemyReports[0]);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ArtilleryClearsAntiTankBeforeTankAttacks(bool first)
    {
        var g = New();
        g.Config.ArtilleryFirst = first;
        Put(g, 0, 2, UnitType.MediumTank); Put(g, 0, 1, UnitType.Artillery); Put(g, 0, 4, UnitType.AntiTank); // 戦車と砲兵が同時に着く
        End(g, 2);
        Assert.Null(g.Lanes[0].Cells[4].Unit); // どちらの順でも砲兵が倒す
        if (first)
        {
            Assert.Equal(4, g.Lanes[0].Cells[3].Unit!.Hp); // 待ち伏せを受けない
            Assert.Equal(3, g.Lanes[0].Cells[4].Durability); // 空いたマスを戦車が削る
        }
        else
        {
            Assert.Null(g.Lanes[0].Cells[3].Unit);
            Assert.Equal(6, g.Lanes[0].Cells[4].Durability);
        }
    }

    [Fact]
    public void TrenchLetsAntiTankSurviveShellAndAmbush()
    {
        var g = New();
        Put(g, 0, 2, UnitType.MediumTank); Put(g, 0, 1, UnitType.Artillery); Put(g, 0, 4, UnitType.AntiTank, trench: true);
        End(g, 2);
        Assert.Equal(1, g.Lanes[0].Cells[4].Unit!.Hp); // 砲撃は3ではなく2
        Assert.Null(g.Lanes[0].Cells[3].Unit); // 生き残った対戦車砲が、続く戦車を待ち伏せる
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    public void DugInSetsAntiTankHp(bool dugIn, int hp)
    {
        var g = New();
        g.Config.DugIn = dugIn;
        Give(g, Card.HeavyIndustry);
        g.Apply(new Produce(UnitType.AntiTank, 0));
        Assert.Equal(hp, g.Lanes[0].Cells[0].Unit!.Hp);
    }

    [Fact]
    public void ArtilleryWoundsTankThenLeadFinishesIt()
    {
        var g = New();
        Put(g, 0, 3, UnitType.MediumTank); Put(g, 0, 2, UnitType.Artillery); Put(g, 0, 4, UnitType.MediumTank);
        g.Lanes[0].Cells[3].Unit!.Hp = 10; // 敵の手番の反撃に耐える
        End(g, 2);
        Assert.Null(g.Lanes[0].Cells[4].Unit);
        Assert.Equal(4, g.Lanes[0].Cells[4].Durability); // 残り1を倒し、余剰2がマスへ
    }

    [Fact]
    public void ArtilleryFiresFromSecondRankAndStaysThere()
    {
        var g = New();
        Put(g, 0, 2, UnitType.Artillery); Put(g, 0, 4, UnitType.Infantry, trench: true);
        End(g, 2);
        Assert.Equal(1, g.Lanes[0].Cells[4].Unit!.Hp); // 塹壕が1軽減する
        End(g, 2);
        Assert.Null(g.Lanes[0].Cells[4].Unit);
        Assert.Equal(UnitType.Artillery, g.Lanes[0].Cells[2].Unit!.Type);
        End(g, 2);
        Assert.Equal(6, g.Lanes[0].Cells[4].Durability); // マスは削れない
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
    [InlineData(PlanKind.Assault, false, true)]
    [InlineData(PlanKind.Assault, true, false)]
    [InlineData(PlanKind.Attrition, false, false)]
    [InlineData(PlanKind.Attrition, true, true)]
    [InlineData(PlanKind.Infiltration, false, false)]
    [InlineData(PlanKind.Infiltration, true, true)]
    public void ReserveStopsAssaultAndCounterStopsTheOthers(PlanKind kind, bool counter, bool stopped)
    {
        var g = New();
        End(g, 4);
        Put(g, 2, 3, UnitType.HeavyTank);
        g.Apply(new Plan(2, kind));
        End(g);
        Assert.Null(PlayerView.Of(g, Nation.Soviet).EnemyKind); // 種類は相手に見えない
        g.Apply(new Guard(2, counter));
        End(g);
        Assert.Equal(stopped ? 3 : 6, g.Lanes[2].Cells[3].Unit!.Hp);
        var e = Assert.Single(g.Log, e => e.Kind is EventKind.MainAttack or EventKind.MainAttackRead);
        Assert.Equal(stopped ? EventKind.MainAttackRead : EventKind.MainAttack, e.Kind);
        Assert.Equal((int)kind, e.Amount);
    }

    [Fact]
    public void AfterTheDeadlineTheSideWithMoreLandWins()
    {
        var g = New();
        g.Config.JudgeTurn = 4;
        g.Lanes[1].Border++;               // ドイツが1マス多い
        End(g, 7); Assert.False(g.Over);   // 4ターン目のソ連の手番までは続く
        End(g);
        Assert.Equal(Nation.Germany, g.Winner);
        Assert.Contains(g.Log, e => e.Kind == EventKind.GameWon && e.Amount == 1);
    }

    [Fact]
    public void ATieAtTheDeadlineContinuesUntilSomeoneLeads()
    {
        var g = New();
        g.Config.JudgeTurn = 4;
        End(g, 10); Assert.False(g.Over);
        g.Lanes[1].Border--;
        End(g, 2);
        Assert.Equal(Nation.Soviet, g.Winner);
    }

    [Fact]
    public void FuelIsHalfPriceInTheFinale()
    {
        var g = New();
        (g.Config.JudgeTurn, g.Config.FinaleTurns) = (6, 3);
        End(g, 4); Assert.Equal(10, g.FuelCost); // 3ターン目
        End(g, 2); Assert.Equal(5, g.FuelCost);  // 4ターン目から
        Put(g, 0, 3, UnitType.Infantry);
        Give(g, Card.Factory, Card.Truck);
        g.Apply(new FuelPush(0));
        Assert.Equal(0, g.Players[0].Coins);
    }

    [Fact]
    public void AttritionHurtsTheEnemyLeadEvenInATrench()
    {
        var g = New();
        End(g, 4);
        Put(g, 2, 3, UnitType.Infantry);
        g.Apply(new Plan(2, PlanKind.Attrition));
        End(g);
        Put(g, 2, 4, UnitType.Infantry, trench: true);
        End(g);
        Assert.Equal(1, g.Lanes[2].Cells[4].Unit!.Hp); // 歩兵どうしは塹壕で効かないが、消耗は通る
    }

    [Fact]
    public void InfiltrationRevealsTheLaneAndPinsItForOneTurn()
    {
        var g = New();
        End(g, 4);
        Put(g, 2, 3, UnitType.AntiTank); Put(g, 2, 7, UnitType.Infantry); Put(g, 1, 7, UnitType.Infantry);
        g.Apply(new Plan(2, PlanKind.Infiltration));
        End(g, 2); // ソ連の手番で1マス進んでから、ドイツの浸透
        var v = PlayerView.Of(g, Nation.Germany);
        int at = Array.FindIndex(g.Lanes[2].Cells, c => c.Unit?.Type == UnitType.Infantry);
        Assert.Equal(UnitType.Infantry, v.Lanes[2].Cells[at].Unit!.Type);
        Assert.True(v.Lanes[2].EnemyPinned);
        End(g);
        Assert.NotNull(g.Lanes[2].Cells[at].Unit);     // 足止め
        Assert.NotNull(g.Lanes[1].Cells[at - 1].Unit); // ほかの戦線は進む
        End(g, 2);
        Assert.NotNull(g.Lanes[2].Cells[at - 1].Unit); // 次の番には動ける
    }

    [Theory]
    [InlineData(-1, 0)] // 予備を置かない
    [InlineData(2, 0)]  // 主攻を読む
    [InlineData(0, 2)]  // 囮に引っかかる
    public void DecoysShowTheSameSignAsTheMainAttackAndAreSpent(int guard, int drawn)
    {
        var g = New();
        End(g, 4);
        Put(g, 0, 1, UnitType.Decoy); Put(g, 2, 1, UnitType.Decoy);
        g.Apply(new Plan(2));
        End(g);
        var v = PlayerView.Of(g, Nation.Soviet);
        Assert.Equal([true, false, true], v.EnemySigns);
        Assert.Equal(-1, v.EnemyMain);
        Assert.DoesNotContain(g.Log, e => e.Kind == EventKind.AttackSign && e.Unit != null);
        int hand = g.Players[0].Hand.Count;
        if (guard >= 0) g.Apply(new Guard(guard));
        End(g);
        Assert.DoesNotContain(g.Lanes[0].Cells, c => c.Unit != null);                      // 偽の気配を出した囮は消える
        Assert.Contains(g.Lanes[2].Cells, c => c.Unit?.Type == UnitType.Decoy);             // 主攻の戦線の囮は残る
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

    [Fact]
    public void FightersStopUnescortedBomberAndBothAreSpent()
    {
        var g = New();
        g.Config.SkyLane = false; // 旧ルール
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
        g.Config.SkyLane = false; // 旧ルール
        Put(g, 1, 4, UnitType.MediumTank);
        g.Players[0].Planes.AddRange([new(PlaneType.Bomber, Zone.Battlefield, 1), new(PlaneType.Fighter, Zone.Battlefield, 1), new(PlaneType.Bomber, Zone.SovietHome, 0), new(PlaneType.Bomber, Zone.SovietHome, 0)]);
        g.Players[1].Planes.AddRange([new(PlaneType.Fighter, Zone.Battlefield, 1), new(PlaneType.Fighter, Zone.Battlefield, 0)]);
        End(g, 2);
        Assert.Equal(1, g.Lanes[1].Cells[4].Unit!.Hp);
        Assert.Equal(1, g.Players[1].AllCards.Count(c => c == Card.RaidDamage));
        Assert.Single(g.Players[0].Planes);
        Assert.Equal(0, Assert.Single(g.Players[1].Planes).Lane); // 別の戦線の戦闘機は関わらない
    }

    static void Fly(Game g, Nation s, params PlaneType[] ts) => g.Players[(int)s].Planes.AddRange(ts.Select(t => new Aircraft(t, Zone.Battlefield, 0)));

    [Fact]
    public void UncontestedFighterTakesTheSkyAndLosingItDecays()
    {
        var g = New();
        Fly(g, Nation.Germany, PlaneType.Fighter);
        End(g, 2); Assert.Equal(1, g.Sky(Nation.Germany));
        End(g, 4); Assert.Equal(2, g.Sky(Nation.Germany)); // 2段階が上限
        Assert.Equal(-2, g.Sky(Nation.Soviet));
        g.Players[0].Planes.Clear();
        Fly(g, Nation.Germany, PlaneType.Bomber); // 爆撃機だけでは保てない
        End(g, 2); Assert.Equal(1, g.Sky(Nation.Germany));
        End(g, 4); Assert.Equal(0, g.Sky(Nation.Germany));
    }

    [Fact]
    public void LeadPlanesFightAndKillShiftsTheSky()
    {
        var g = New();
        Fly(g, Nation.Germany, PlaneType.Fighter); Fly(g, Nation.Soviet, PlaneType.Fighter, PlaneType.Bomber);
        End(g); // ソ連の先頭が撃つ
        Assert.Equal(1, g.Players[0].Planes[0].Hp);
        Assert.Equal(new PlaneView(PlaneType.Fighter, Zone.Battlefield, -1, 3, true), PlayerView.Of(g, Nation.Germany).EnemyPlanes[0]);
        Assert.Null(PlayerView.Of(g, Nation.Germany).EnemyPlanes[1].Type); // 後ろの機種は見えない
        End(g, 2);
        Assert.Empty(g.Players[0].Planes);
        Assert.Equal(1, g.Sky(Nation.Soviet));
    }

    [Fact]
    public void FighterGoesAheadOfBomberAndIsCheaperWhenLosing()
    {
        var g = New();
        Fly(g, Nation.Germany, PlaneType.Bomber); Fly(g, Nation.Soviet, PlaneType.Fighter);
        End(g, 2); // 爆撃機が撃墜される
        Assert.Empty(g.Players[0].Planes);
        Assert.Equal(-1, g.Sky(Nation.Germany));
        Fly(g, Nation.Germany, PlaneType.Bomber);
        Give(g, Card.Coin1);
        g.Apply(new ProducePlane(PlaneType.Fighter, Zone.Battlefield));
        Assert.Equal([PlaneType.Fighter, PlaneType.Bomber], g.Players[0].Planes.Select(x => x.Type));
        Assert.Equal(0, g.Players[0].Coins);
    }

    [Fact]
    public void ReconShowsOneHiddenUnitNearestTheFront()
    {
        var g = New();
        Assert.Equal("制空権がありません", g.WhyNot(new Recon(0)));
        Fly(g, Nation.Germany, PlaneType.Fighter);
        End(g, 2);
        Put(g, 0, 4, UnitType.Infantry); g.Lanes[0].Cells[4].Unit!.Revealed = true;
        Put(g, 0, 5, UnitType.HeavyTank); Put(g, 0, 6, UnitType.AntiTank);
        g.Apply(new Recon(0));
        var cells = PlayerView.Of(g, Nation.Germany).Lanes[0].Cells;
        Assert.Equal(UnitType.HeavyTank, cells[5].Unit!.Type);
        Assert.Null(cells[6].Unit!.Type);
        Assert.Equal("偵察は1ターン1回です", g.WhyNot(new Recon(0)));
        Assert.DoesNotContain(g.Log, e => e.Unit != null); // 正体は記録に残らない
    }

    [Theory]
    [InlineData(4, true)]   // 前線
    [InlineData(5, true)]   // すぐ後ろ（伏せたまま）
    [InlineData(6, false)]  // その後ろからは届かない
    public void AntiTankShootsDownStrikingBomber(int cell, bool shot)
    {
        var g = New();
        Fly(g, Nation.Germany, PlaneType.Fighter, PlaneType.Bomber);
        End(g, 4);
        Put(g, 1, 4, UnitType.HeavyTank); Put(g, 1, cell, UnitType.AntiTank);
        int before = g.Lanes[1].Cells[4].Unit!.Hp;
        g.Apply(new AirStrike(1));
        Assert.Equal(shot ? 1 : 2, g.Players[0].Planes.Count);
        Assert.Equal(2, g.Sky(Nation.Germany)); // 制空権は動かない
        Assert.Equal(shot ? before : before - 3, g.Lanes[1].Cells[4].Unit!.Hp); // 撃墜されると攻撃は届かない
        if (cell > 4) Assert.Equal(shot, g.Lanes[1].Cells[cell].Unit!.Revealed);
    }

    [Fact]
    public void TrenchSoftensAirStrike()
    {
        var g = New();
        Fly(g, Nation.Germany, PlaneType.Fighter, PlaneType.Bomber);
        End(g, 4);
        Put(g, 1, 4, UnitType.Infantry, trench: true);
        g.Apply(new AirStrike(1));
        Assert.Equal(1, g.Lanes[1].Cells[4].Unit!.Hp);
    }

    [Fact]
    public void ReconCannotSeeThroughAttackSigns()
    {
        var g = New();
        Fly(g, Nation.Soviet, PlaneType.Fighter);
        End(g, 4); // 3ターン目のドイツ
        Put(g, 0, 2, UnitType.Decoy); Put(g, 1, 2, UnitType.Infantry); Put(g, 2, 2, UnitType.Infantry);
        g.Apply(new Plan(1));
        End(g);
        Assert.NotNull(g.WhyNot(new Recon(0)));
        Assert.NotNull(g.WhyNot(new Recon(1)));
        Assert.Null(g.WhyNot(new Recon(2)));
    }

    [Fact]
    public void AirStrikeNeedsFullControlAndABomberAndLeavesItAlive()
    {
        var g = New();
        Fly(g, Nation.Germany, PlaneType.Fighter, PlaneType.Bomber);
        End(g, 2);
        Put(g, 1, 4, UnitType.HeavyTank);
        Assert.NotNull(g.WhyNot(new AirStrike(1))); // まだ1段階
        End(g, 2);
        g.Apply(new AirStrike(1));
        Assert.Equal(3, g.Lanes[1].Cells[4].Unit!.Hp);
        Assert.Equal(2, g.Players[0].Planes.Count);
        Assert.NotNull(g.WhyNot(new AirStrike(1)));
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
