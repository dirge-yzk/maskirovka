using System.Text.Json;

namespace FogFront.Rules;

/// <summary>1試合の進行役。画面はこれだけを持てばよい。人の側は View / Try / WhyNot、NPCの側は StepNpc を使う。</summary>
public sealed class Match
{
    public Game Game { get; private set; }
    public Nation Human { get; }
    readonly Npc _npc;

    public Match(Nation human, int seed, Config? config = null, Brain? brain = null) : this(new Game(config ?? new Config(), seed), human, brain) { }

    Match(Game game, Nation human, Brain? brain)
    {
        Game = game;
        Human = human;
        _npc = new Npc(brain ?? Brain.Default, game.Seed ^ 0x5EED ^ game.History.Count);
    }

    public PlayerView View => PlayerView.Of(Game, Human);
    public bool HumanTurn => !Game.Over && Game.Current == Human;

    /// <summary>人の行動を試す。できなければ状態を変えず、理由を返す。</summary>
    public string? Try(GameAction action)
    {
        if (!HumanTurn) return "自分の手番ではありません";
        try { Game.Apply(action); return null; }
        catch (IllegalActionException e) { return e.Message; }
    }

    public string? WhyNot(GameAction action) => HumanTurn ? Game.WhyNot(action) : "自分の手番ではありません";

    /// <summary>NPCの行動を1つ進める。NPCの手番でなければ false。</summary>
    public bool StepNpc()
    {
        if (Game.Over || Game.Current == Human) return false;
        Game.Apply(_npc.Decide(PlayerView.Of(Game, Game.Current)));
        return true;
    }

    /// <summary>いまできる行動の一覧。上乗せ額と賭け金は0だけを挙げる。</summary>
    public IReadOnlyList<GameAction> LegalActions()
    {
        if (!HumanTurn) return [];
        var v = View;
        var all = new List<GameAction>();
        foreach (var c in v.Hand.Distinct().Where(Data.IsAction))
        {
            if (c == Card.Reorganize)
                all.AddRange(from t in v.Hand.Distinct() from g in v.Market.Append(Card.Truck).Distinct() select new PlayCard(c, Trash: t, Gain: g));
            else if (c is Card.Decrypt or Card.Fortify or Card.Offensive)
                all.AddRange(Enumerable.Range(0, Data.Lanes).Select(i => new PlayCard(c, i)));
            else all.Add(new PlayCard(c));
        }
        all.AddRange(v.Market.Append(Card.Truck).Distinct().Select(c => new BuyCard(c)));
        for (int i = 0; i < Data.Lanes; i++)
        {
            foreach (var u in Enum.GetValues<UnitType>())
            {
                all.Add(new Produce(u, i, false, v.DiscountReady));
                if (v.RailReady) all.Add(new Produce(u, i, true, v.DiscountReady));
            }
            all.Add(new FuelPush(i));
            all.Add(new Relieve(i));
            for (int k = 0; k < v.Lanes[i].Cells.Length; k++)
            {
                if (!v.Lanes[i].Cells[k].Mine) continue;
                all.Add(new DigTrench(i, k));
                if (i > 0) all.Add(new Transfer(i, k, i - 1));
                if (i < Data.Lanes - 1) all.Add(new Transfer(i, k, i + 1));
            }
        }
        Zone[] zones = [Zone.Battlefield, Data.Home(v.Me), Data.Home(Game.Other(v.Me))];
        foreach (var z in zones)
        {
            for (int i = 0; i < (z == Zone.Battlefield ? Data.Lanes : 1); i++)
                foreach (var t in Enum.GetValues<PlaneType>()) all.Add(new ProducePlane(t, z, i));
            for (int k = 0; k < v.MyPlanes.Length; k++)
                for (int i = 0; i < (z == Zone.Battlefield ? Data.Lanes : 1); i++) all.Add(new MovePlane(k, z, i));
        }
        if (v.CanDeploy)
            all.AddRange(from e in Enumerable.Range(0, Data.Lanes) from t in Enumerable.Range(0, Data.Lanes) where e != t select new Deploy(e, t));
        if (v.CanPlan)
            for (int m = -1; m < Data.Lanes; m++) all.Add(new Plan(m));
        if (v.CanGuard)
            for (int m = 0; m < Data.Lanes; m++) all.Add(new Guard(m));
        if (v.CanScout)
            for (int i = 0; i < Data.Lanes; i++)
                for (int k = 0; k < v.Lanes[i].Cells.Length; k++)
                    if (!v.Lanes[i].Cells[k].Mine && v.Lanes[i].Cells[k].Unit is { Revealed: false }) all.Add(new Scout(i, k));
        all.Add(new EndTurn());
        var why = Game.WhyNot(all);
        return all.Where((_, i) => why[i] == null).ToList();
    }

    sealed record Saved(int Version, Nation Human, int Seed, Config Config, List<GameAction> History);
    static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    /// <summary>保存データには両者の全情報が入る。相手に渡さないこと。</summary>
    public string Save() => JsonSerializer.Serialize(new Saved(1, Human, Game.Seed, Game.Config, Game.History), Json);

    public static Match Load(string json, Brain? brain = null)
    {
        var s = JsonSerializer.Deserialize<Saved>(json, Json) ?? throw new FormatException("保存データを読めません");
        if (s.Version != 1) throw new FormatException("保存データの版が違います");
        var g = new Game(s.Config, s.Seed);
        foreach (var a in s.History) g.Apply(a);
        return new Match(g, s.Human, brain);
    }
}
