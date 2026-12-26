namespace DeckLab.Domain;

public sealed record SummaryValue(int Total, int Known, decimal Cad, decimal ChangeCad, int Comparable)
{
    public static SummaryValue From(IEnumerable<Copy> cards)
    {
        int total = 0, known = 0, comparable = 0;
        decimal amount = 0, change = 0;
        foreach (var card in cards.DistinctBy(c => c.Id))
        {
            total++;
            if (card.Value is not long cents) continue;
            known++;
            amount += cents;
            if (card.History.Count < 2) continue;
            comparable++;
            change += cents - card.History[^1].Cents;
        }
        return new(total, known, amount / 100, change / 100, comparable);
    }
}

public record LifeScore(int Points, int Gained = 0, int Lost = 0);

public sealed class LifeGame
{
    readonly LifeScore[] scores;
    readonly Stack<(int Player, int Delta)> history = new();
    public IReadOnlyList<LifeScore> Scores => scores;
    public int Turn { get; private set; } = 1;
    public bool CanUndo => history.Count > 0;

    public LifeGame(int players, int startingLife)
    {
        if (players is < 2 or > 8 || startingLife is < 1 or > 999) throw new ArgumentOutOfRangeException();
        scores = Enumerable.Repeat(new LifeScore(startingLife), players).ToArray();
    }

    public void Change(int player, int delta)
    {
        var s = scores[player];
        if (delta is not (1 or -1 or 5 or -5)) throw new ArgumentOutOfRangeException(nameof(delta));
        scores[player] = new(s.Points + delta, s.Gained + Math.Max(delta, 0), s.Lost - Math.Min(delta, 0));
        history.Push((player, delta));
    }

    public void NextTurn()
    {
        history.Push((-1, 0));
        Turn++;
    }

    public void Undo()
    {
        if (!history.TryPop(out var item)) return;
        if (item.Player < 0) { Turn--; return; }
        var s = scores[item.Player];
        scores[item.Player] = new(s.Points - item.Delta, s.Gained - Math.Max(item.Delta, 0),
            s.Lost + Math.Min(item.Delta, 0));
    }
}
