using DeckLab.Domain;
using System.Text;

namespace DeckLab.Persistence;

// One local file per series. Record public decisions and zone sizes only.
// The original lists, hands, library order and model prompts stay in memory.
public sealed class DuelJournal(string folder)
{
    public string FileName {get;private set;}="";
    public bool Failed {get;private set;}
    TrainingMatch? session;
    DuelEvent? last;
    int cursor,game;
    string lastState="";
    static string Clean(string? s)=>s?.Replace('\r',' ').Replace('\n',' ')??"";
    static string Counts(HandState h)=>$"T{h.Turn} {(h.ActiveHuman?"Toi":"IA")} · {h.Step} · main {h.You}/{h.Bot} · bibliothèque {h.YourLibrary}/{h.BotLibrary}";

    public void Record(TrainingMatch m)
    {
        if(m.Simulation) return;
        if(!ReferenceEquals(session,m))
        {
            session=m;
            game=0;cursor=0;last=null;lastState="";
            FileName=Path.Combine(folder,$"Duel-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.txt");
        }
        var lines=new StringBuilder();
        if(m.GameNumber!=game)
        {
            lines.AppendLine($"Replenish {TrainingOracle.Version} · manche {m.GameNumber} · seed {m.Seed} · {(m.Starts?"Toi":"IA")} commence");
            lines.AppendLine($"Adversaire {Clean(m.Opponent.Name)} · {Clean(m.Opponent.PublicId)} · Qwen {m.LanguageOpponent} · autojeu {m.LearnedOpponent}");
            lines.AppendLine("Compteurs dans l’ordre Toi / IA");
        }
        else if(cursor>m.Log.Count || cursor>0 && !ReferenceEquals(m.Log[cursor-1],last))
            lines.AppendLine("Reprise après annulation ou rétablissement");
        else if(cursor==m.Log.Count && lastState==State(m)) return;
        int from=m.GameNumber!=game?0:cursor>m.Log.Count || cursor>0 && !ReferenceEquals(m.Log[cursor-1],last)?m.Log.Count:cursor;
        for(int i=from;i<m.Log.Count;i++)
        {
            var e=m.Log[i];
            if(e.Hands is not {} h) continue;
            string? text=e.Draw is {} d?$"Pioche {(d.RecipientHuman?"Toi":"IA")} · {(d.TurnDraw?"normale":"effet")} · {d.Source}":
                e.Key is "BotPlay" or "YouPlay" or "Refused"?e.Key+" · "+e.Args.FirstOrDefault():
                e.Rule is "504.1" or "502" or "514.1" or "103.8a" or "117.4" or "704.5b" or "104.2b" or "701"?
                    e.Args.FirstOrDefault()?.ToString():null;
            if(text!=null) lines.AppendLine($"{Counts(h)} · {Clean(text)} · {e.Rule}");
        }
        string state=State(m);
        lines.AppendLine(state);
        try
        {
            Directory.CreateDirectory(folder);
            File.AppendAllText(FileName,lines.ToString(),Encoding.UTF8);
            game=m.GameNumber;cursor=m.Log.Count;last=m.Log.LastOrDefault();lastState=state;Failed=false;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) {Failed=true;}
    }
    static string State(TrainingMatch m)=>$"{Counts(m.HandSnapshot())} · pile {m.StackItems.Count} · {m.Choice} · Qwen {m.ModelDecisions} · relais {m.ModelFallbacks}";
}
