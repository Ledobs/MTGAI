using DeckLab.Domain;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage
{
    async Task<int> SelectOption(string title, params string[] choices)
    {
        var response = await DisplayActionSheetAsync(title,T("Cancel"),null,choices);
        return Array.IndexOf(choices,response);
    }

    static string PlayerName(MatchSettings s,int index) => $"{index+1}  ·  {s.Players[index].Name}";
    static string[] Names(MatchSettings s) =>
        Enumerable.Range(0,s.Players.Length).Select(i => PlayerName(s,i)).ToArray();

    async Task Extras(int seat)
    {
        if (game is not { } table) return;
        var settings = table.Settings;
        Marker[] kinds = [Marker.Commander,Marker.Partner,Marker.Poison,Marker.Energy,Marker.Experience,
            Marker.Storm,Marker.Ring,Marker.Monarch,Marker.Initiative,Marker.DayNight];
        string Caption(Marker m)
        {
            if (m == Marker.DayNight) return T(m.ToString()) + "  ·  " +
                T(table.Value(-1,m) switch { 1 => "Day",2 => "Night",_ => "NoLimit" });
            if (m is Marker.Monarch or Marker.Initiative) return T(m.ToString())+(table.Holder(m)==seat ? "  ✓" : "");
            if (m is Marker.Commander or Marker.Partner) return T(m.ToString())+"  ›";
            return T(m.ToString()) + "   ·   " + table.Value(seat,m);
        }
        int choice = await SelectOption(PlayerName(settings,seat),kinds.Select(Caption).ToArray());
        if (choice < 0) return;
        var kind = kinds[choice];
        if (kind is Marker.Monarch or Marker.Initiative or Marker.DayNight)
        {
            ChangeLife(seat,kind,1);
            return;
        }
        int source = -1;
        if (kind is Marker.Commander or Marker.Partner)
        {
            source = await SelectOption(T("DamageFrom"),Names(settings).Select((name,i) =>
                name+"  ·  "+table.Value(seat,kind,i)).ToArray());
            if (source < 0) return;
        }
        await AdjustMarker(seat,kind,source);
    }

    async Task CommanderDamage(int seat)
    {
        if (game is not { } table) return;
        var entries = from i in Enumerable.Range(0,table.Settings.Players.Length)
                      from kind in new[] { Marker.Commander,Marker.Partner }
                      select (i,kind);
        var choices = entries.ToArray();
        int index = await SelectOption(T("DamageHelp",table.Settings.Players[seat].Name),
            choices.Select(x => $"{PlayerName(table.Settings,x.i)} · {T(x.kind.ToString())} · {table.Value(seat,x.kind,x.i)}/21").ToArray());
        if (index >= 0 && game == table) await AdjustMarker(seat,choices[index].kind,choices[index].i);
    }

    async Task AdjustMarker(int seat, Marker kind, int source)
    {
        if (game is not { } table) return;
        var settings = table.Settings;
        int[] steps = [1,5,-1,-5];
        while (game == table && Match.IsVisible)
        {
            int n = table.Value(seat,kind,source);
            var values = steps.Where(d => n+d >= 0).ToArray();
            var title = PlayerName(settings,seat)+"   ·   "+T(kind.ToString())+"   "+n;
            if (source >= 0) title += "   ←   "+PlayerName(settings,source);
            int index = await SelectOption(title,values.Select(x => x.ToString("+0;-0")).ToArray());
            if (index < 0) return;
            ChangeLife(seat,kind,values[index],source);
        }
    }

    async void GameMenu(object? sender,EventArgs args)
    {
        if (game is not { } table) return;
        var s = table.Settings;
        var name = string.Join("  ·  ",new[] { s.Group,s.Format,s.Variant }.Where(t => t != ""));
        switch (await SelectOption(name,T("PauseLeave"),T("Counters"),T("Roll"),T("Log"),T("EndMatch")))
        {
            case 0: LeaveMatch(sender,args); break;
            case 1:
                int seat = await SelectOption(T("Players"),Names(s));
                if (seat >= 0) await Extras(seat);
                break;
            case 2:
                int[] sides = [2,4,6,8,10,12,20,100];
                int index = await SelectOption(T("Roll"),sides.Select(n => n==2 ? T("Coin") : "D"+n).ToArray());
                if (index < 0) return;
                int roll = Random.Shared.Next(sides[index])+1;
                await DisplayAlertAsync(T("Roll"),index == 0 ? T(roll==1 ? "Heads" : "Tails") : roll.ToString(),T("Ok"));
                break;
            case 3:
                var events = table.Plays.TakeLast(30).Reverse().Select(p =>
                    Clock(p.At)+"   "+PlayerName(s,p.Seat)+"   "+T(p.Kind == Marker.Turn ? "Next" : p.Kind.ToString())+
                    (p.Kind == Marker.Turn ? "" : " "+p.Delta.ToString("+0;-0"))+
                    (p.Source < 0 ? "" : " ← "+PlayerName(s,p.Source)));
                await DisplayAlertAsync(T("Log"),MatchSummary(table)+"\n\n"+string.Join("\n",events),T("Ok"));
                break;
            case 4: FinishGame(sender,args); break;
        }
    }

    static string MatchSummary(MatchTable table) => string.Join("\n",table.Settings.Players.Select((p,i) =>
        $"{i+1}  {p.Name}  {p.Deck}  ·  {table.Life.Scores[i].Points} {T("LifeUnit")}  ·  {Clock(table.TimeFor(i))}"));

    async void FinishGame(object? sender,EventArgs args)
    {
        if (game is not { } table) return;
        int winner = await SelectOption(T("Winner"),Names(table.Settings).Append(T("DrawGame")).ToArray());
        if (winner < 0 || table != game) return;
        if (winner == table.Settings.Players.Length) winner = -1;
        string result = winner == -1 ? T("DrawGame") : T("WinnerLine",PlayerName(table.Settings,winner));
        if (!await DisplayAlertAsync(result,MatchSummary(table),T("SaveResult"),T("Cancel"))) return;
        CaptureTime();
        var (round,next) = table.Finish(winner,DateTimeOffset.UtcNow);
        if (!SaveTable(next,round)) return;
        game = next;
        if (next != null) ResumeMatch(sender,args);
        else LeaveMatch(sender,args);
    }

    async void ShowHistory(object? sender,EventArgs args)
    {
        List<Round> history;
        try { history = await Task.Run(journal.History); }
        catch (Exception ex) { Failure(ex,"GameError"); return; }
        if (history.Count == 0) { await DisplayAlertAsync(T("Book"),T("NoGames"),T("Ok")); return; }
        string[] options = ["ByPerson","ByPlan","BySeat","ByGroup","ByVersus","PastGames"];
        int mode = await SelectOption(T("Book"),options.Select(k => T(k)).ToArray());
        if (mode < 0) return;
        if (mode == 5)
        {
            var captions = history.Select((r,i) => $"{i+1}. {LocalTime(r.Ended!.Value)}  ·  {r.Settings.Format}  ·  " +
                (r.Winner < 0 ? T("DrawGame") : r.Settings.Players[r.Winner].Name)).ToArray();
            int index = await SelectOption(T("PastGames"),captions);
            if (index < 0) return;
            var row = history[index];
            var remove=await DisplayAlertAsync(captions[index],row.Settings.Group+"  "+row.Settings.Variant+
                "\n"+T("Turn",new MatchTable(row).Life.Turn)+"   ·   "+Clock(row.Elapsed)+"\n"+
                T("FirstPlayer")+"   ·   "+PlayerName(row.Settings,row.First)+"\n"+
                MatchSummary(new MatchTable(row))+"\n"+(row.Settings.BestOfThree ?
                    T("GameNo",row.Number)+"  ·  "+string.Join(" – ",row.Wins) : ""),L("RemoveGame"),T("Ok"));
            if(remove && await DisplayAlertAsync(L("RemoveGame"),L("GameConfirm",captions[index]),L("Delete"),T("Cancel")))
            {
                try { await Task.Run(()=>journal.RemoveFinished(row)); }
                catch(Exception ex) { Failure(ex,"GameError"); }
            }
            return;
        }
        var stats = history.SelectMany(r =>
        {
            var t = new MatchTable(r);
            return r.Settings.Players.Select((p,i) =>
            {
                var opponents = string.Join(" + ",r.Settings.Players.Where((_,j) => j != i).Select(x => x.Deck).Order());
                string key = mode switch {
                    0 => p.Name,1 => p.Deck,2 => T("SeatNumber",(i-r.First+r.Settings.Players.Length)%r.Settings.Players.Length+1),
                    3 => r.Settings.Group.Length == 0 ? "" : r.Settings.Group+" · "+p.Name,
                    _ => p.Deck == "" || opponents == "" ? "" : p.Deck+" / "+opponents
                };
                return (key,won:r.Winner==i,time:t.TimeFor(i),turns:r.Plays.Count(x => x.Kind==Marker.Turn && x.Seat==i)+(t.Active==i?1:0));
            });
        }).Where(x => x.key.Length>0).GroupBy(x => x.key,StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).Select(g => T("WinLine",g.Key,g.Count(x => x.won),g.Count(),
                100*g.Count(x => x.won)/g.Count(),g.Sum(x=>x.turns)==0 ? "—" : Clock(g.Sum(x=>x.time)/g.Sum(x=>x.turns)))).ToArray();
        await DisplayAlertAsync(T(options[mode]),stats.Length == 0 ? T("NoGames") :
            T("GameStatsHint")+"\n\n"+string.Join("\n",stats),T("Ok"));
    }
}
