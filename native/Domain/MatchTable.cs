namespace DeckLab.Domain;

public record Participant(string Name, string Deck, Guid? DeckId);
public record MatchSettings(string Format, string Variant, string Group, Participant[] Players, int Life,
    int Layout, int Theme, int GlobalMinutes, int TurnSeconds, int BankMinutes, bool BestOfThree);
public enum Marker { Life, Turn, Poison, Energy, Experience, Ring, Storm, Commander, Partner, Monarch, Initiative, DayNight }
public record Play(int Seat, Marker Kind, int Delta, int Source, long At);
public record Round(Guid MatchId, MatchSettings Settings, int First, Play[] Plays, long Elapsed,
    int Winner, DateTimeOffset? Ended, int[] Wins, int Number);

public sealed class MatchTable
{
    public MatchSettings Settings { get; }
    public Guid Id { get; }
    public int First { get; }
    public LifeGame Life { get; }
    public int Active => (First + Life.Turn - 1) % Settings.Players.Length;
    public long Elapsed { get; private set; }
    public long TurnStart { get; private set; }
    public int Number { get; }
    public int[] Wins { get; }
    public long[] Spent { get; }
    readonly Dictionary<(int,Marker,int),int> markers = [];
    readonly List<Play> plays = [];
    public IReadOnlyList<Play> Plays => plays;
    public MatchTable(MatchSettings settings, int first) :
        this(new Round(Guid.NewGuid(),settings,first,[],0,-1,null,new int[settings.Players.Length],1)) { }

    public MatchTable(Round state)
    {
        Settings = state.Settings;
        Life = new(Settings.Players.Length, Settings.Life);
        if ((uint)state.First >= Settings.Players.Length || state.Wins.Length != Settings.Players.Length)
            throw new ArgumentOutOfRangeException(nameof(state));
        Id = state.MatchId;
        First = state.First;
        Wins = state.Wins.ToArray();
        Number = state.Number;
        Spent = new long[Settings.Players.Length];
        foreach (var play in state.Plays) Apply(play);
        Elapsed = Math.Max(Elapsed,state.Elapsed);
    }

    public long TimeFor(int seat) => Spent[seat] + (seat == Active ? Elapsed - TurnStart : 0);
    public void Tick(long milliseconds) => Elapsed += Math.Max(0,milliseconds);
    public int Value(int seat,Marker kind,int source = -1) => markers.GetValueOrDefault((seat,kind,source));
    public int Holder(Marker kind) => Value(-1,kind)-1;

    public (int Damage,int Source,bool Partner) HighestCommanderDamage(int seat)
    {
        (int Damage,int Source,bool Partner) highest = (0,0,false);
        for (int i=0;i<Settings.Players.Length;i++)
        {
            var damage = Value(seat,Marker.Commander,i);
            if (damage>highest.Damage) highest=(damage,i,false);
            var partner = Value(seat,Marker.Partner,i);
            if (partner>highest.Damage) highest=(partner,i,true);
        }
        return highest;
    }

    public void Next() => Apply(new(Active,Marker.Turn,0,-1,Elapsed));
    public void Change(int seat,Marker kind,int delta,int source = -1) => Apply(new(seat,kind,delta,source,Elapsed));
    void Apply(Play play)
    {
        var (seat,kind,delta,source,at) = play;
        if ((uint)seat >= Settings.Players.Length || at < Elapsed) throw new ArgumentOutOfRangeException(nameof(play));
        Elapsed = at;
        if (kind == Marker.Turn)
        {
            Spent[Active] += at - TurnStart;
            TurnStart = at;
            Life.NextTurn();
        }
        else if (kind == Marker.Life) Life.Change(seat,delta);
        else if (kind is Marker.Monarch or Marker.Initiative or Marker.DayNight)
        {
            int previous = Value(-1,kind);
            var next = kind == Marker.DayNight ? (previous+1)%3 : previous == seat+1 ? 0 : seat+1;
            markers[(-1,kind,-1)] = next;
            play = play with { Delta = next - previous };
        }
        else
        {
            bool damage = kind is Marker.Commander or Marker.Partner;
            if (damage && (uint)source >= Settings.Players.Length) throw new ArgumentOutOfRangeException(nameof(source));
            if (delta is not (-5 or -1 or 1 or 5)) throw new ArgumentOutOfRangeException(nameof(delta));
            var next = Value(seat,kind,source)+delta;
            if (next < 0) return;
            markers[(seat,kind,source)] = next;
            if (damage) Life.Change(seat,-delta);
        }
        plays.Add(play);
    }

    public void Undo()
    {
        if (plays.Count == 0) return;
        var (seat,kind,delta,source,at) = plays[^1];
        plays.RemoveAt(plays.Count-1);
        if (kind is Marker.Life or Marker.Turn or Marker.Commander or Marker.Partner) Life.Undo();
        if (kind == Marker.Turn)
        {
            TurnStart = plays.LastOrDefault(p => p.Kind == Marker.Turn)?.At ?? 0;
            Spent[Active] -= at - TurnStart;
        }
        else if (kind != Marker.Life)
        {
            if (kind is Marker.Monarch or Marker.Initiative or Marker.DayNight) seat = -1;
            markers[(seat,kind,source)] = Value(seat,kind,source)-delta;
        }
    }

    public Round Snapshot() => new(Id,Settings,First,plays.ToArray(),Elapsed,-1,null,Wins.ToArray(),Number);
    public (Round Result,MatchTable? Next) Finish(int winner, DateTimeOffset ended)
    {
        if (winner < -1 || winner >= Settings.Players.Length) throw new ArgumentOutOfRangeException(nameof(winner));
        var result = Snapshot() with { Winner = winner, Ended = ended };
        if (winner >= 0) result.Wins[winner]++;
        if (!Settings.BestOfThree || result.Wins.Max() >= 2 || Number >= 3) return (result,null);
        return (result,new MatchTable(result with { First = (First+1)%Settings.Players.Length,
            Elapsed = 0, Plays = [], Winner = -1, Ended = null, Number = Number+1 }));
    }
}
