using DeckLab.Domain;
using System.Text.Json;

namespace DeckLab.Persistence;

public static class TrainingLibrary
{
    public static readonly TrainingDeck[] Included=Read();
    public const string IncludedRevision="a593ff5fa9591bb0dfd710d2f669904d7a842295";
    static TrainingDeck[] Read()
    {
        using var file=new StreamReader(typeof(TrainingLibrary).Assembly.GetManifestResourceStream("TrainingDecks.txt")!);
        var names=file.ReadLine()!.Split('|');
        List<TrainingDeck> decks=[];
        DeckLine Parse(string token)
        {
            var zone=token[0] switch {'c'=>DeckZone.Commander,'s'=>DeckZone.Sideboard,_=>DeckZone.Main};
            string[] parts=token.TrimStart('c','s').Split('x');
            return new(names[int.Parse(parts[0])],parts.Length==2?int.Parse(parts[1]):1,"","","nonfoil",zone);
        }
        while(file.ReadLine() is {} line)
        {
            int a=line.IndexOf('|'),b=line.LastIndexOf('|');
            var source=line[..a].Split(':');
            decks.Add(new(line[(a+1)..b],source[0],line[(b+1)..].Split(' ').Select(Parse).ToArray()){
                PublicId=source.ElementAtOrDefault(1),Revision=source.Length>1?IncludedRevision:null,
                Copied=source.Length>1?"2026-12-25":null});
        }
        return decks.ToArray();
    }

    // Public snapshot only. Ignore incomplete lists (the source omits some repeated basic lands).
    public static TrainingDeck[] PublicArchive(Stream json,string[]? links=null,string? revision=null)
    {
        using var data=JsonDocument.Parse(json);
        List<TrainingDeck> pool=[];
        // savedecks.py inserts titles in links order. A skipped row or duplicate makes the mapping unsafe.
        var rows=data.RootElement.EnumerateObject().ToArray();
        var ids=links?.Select(TrainingDeck.PublicLink).ToArray();
        bool paired=ids!=null && ids.Length==rows.Length && !ids.Contains(null) && ids.Distinct().Count()==rows.Length
            && rows.Select(r=>r.Name).Distinct().Count()==rows.Length && revision!=null;
        int position=-1;
        foreach(var deck in rows)
        {
            position++;
            if(!deck.Value.TryGetProperty("mainboard",out var main) ||
                !deck.Value.TryGetProperty("commanders",out var leaders) ||
                main.GetArrayLength()+leaders.GetArrayLength()!=100) continue;
            IEnumerable<DeckLine> Lines(JsonElement rows,DeckZone zone)=>rows.EnumerateArray().Select(x=>
                new DeckLine(x.GetString()??"",1,"","","nonfoil",zone));
            TrainingDeck item=new(deck.Name,"Moxfield",[..Lines(leaders,DeckZone.Commander),..Lines(main,DeckZone.Main)])
                {PublicId=paired?ids![position]:null,Revision=revision,Copied=DateTime.UtcNow.ToString("yyyy-MM-dd")};
            if(item.Fits(true)) pool.Add(item);
        }
        return pool.ToArray();
    }
    // Pick after filtering so every eligible public list has an equal chance.
    public static TrainingDeck? RandomPublic(IEnumerable<TrainingDeck> pool,Func<TrainingDeck,bool> eligible,int? seed=null)
    {
        var items=pool.Where(d=>d.Source is "Moxfield" or "Moxfield API" && eligible(d))
            .DistinctBy(d=>d.PublicId??d.Name).OrderBy(d=>d.PublicId??d.Name,StringComparer.Ordinal).ToArray();
        return items.Length==0?null:items[(seed is int n?new Random(n):Random.Shared).Next(items.Length)];
    }

    // An assigned read-only agent is optional. Never use the player's browser session.
    public static async Task<TrainingDeck?> Live(string agent,string format,CancellationToken ct,Func<TrainingDeck,bool>? eligible=null,int? seed=null)
    {
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}) {
            BaseAddress=new Uri("https://api2.moxfield.com/"),Timeout=TimeSpan.FromSeconds(12),
            MaxResponseContentBufferSize=8000000 };
        http.DefaultRequestHeaders.Add("User-Agent",agent);
        var path="v2/decks/search?pageNumber=1&pageSize=48&showIllegal=false&fmt="+Uri.EscapeDataString(format);
        using var result=JsonDocument.Parse(await http.GetByteArrayAsync(path,ct));
        var ids=result.RootElement.GetProperty("data").EnumerateArray()
            .Where(x=>x.TryGetProperty("publicId",out _) && (!x.TryGetProperty("visibility",out var a) || a.GetString()=="public"))
            .Select(x=>x.GetProperty("publicId").GetString()).Where(id=>id is {Length:>0 and <80}
                && id.All(c=>char.IsAsciiLetterOrDigit(c) || c is '_' or '-')).ToArray();
        if(ids.Length==0) return null;
        var random=seed is int n?new Random(n):Random.Shared;
        random.Shuffle(ids);
        foreach(var selected in ids.Distinct().Take(4))
        {
            using var deck=JsonDocument.Parse(await http.GetByteArrayAsync("v3/decks/all/"+selected,ct));
            if(FromPublic(deck.RootElement,format,selected) is {} item && (eligible==null || eligible(item))) return item;
        }
        return null;
    }
    public static TrainingDeck? FromPublic(JsonElement deck,string format,string? selected=null)
    {
        var id=deck.TryGetProperty("publicId",out var publicId)?publicId.GetString():selected;
        if(selected!=null && selected!=id) return null;
        if(deck.GetProperty("format").GetString()!=format || deck.GetProperty("visibility").GetString()!="public") return null;
        var boards=deck.TryGetProperty("boards",out var section)?section:deck;
        var list=new List<DeckLine>();
        foreach(var (name,zone) in new[]{("commanders",DeckZone.Commander),("mainboard",DeckZone.Main),("sideboard",DeckZone.Sideboard)})
        {
            if(!boards.TryGetProperty(name,out var board)) continue;
            var cards=board.TryGetProperty("cards",out var map)?map:board;
            foreach(var item in cards.EnumerateObject())
            {
                var row=item.Value;
                list.Add(new(row.GetProperty("card").GetProperty("name").GetString()??"",
                    row.GetProperty("quantity").GetInt32(),"","","nonfoil",zone));
            }
        }
        TrainingDeck opponent=new(deck.GetProperty("name").GetString()??"Moxfield","Moxfield API",list.ToArray())
            {PublicId=TrainingDeck.ValidId(id)?id:null,Copied=DateTime.UtcNow.ToString("yyyy-MM-dd"),
                ListDate=deck.TryGetProperty("lastUpdatedAtUtc",out var date)?date.GetString():null};
        return opponent.Fits(format=="commander")?opponent:null;
    }
    public static async Task<TrainingDeck[]> Latest(CancellationToken ct)
    {
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false})
            {Timeout=TimeSpan.FromSeconds(9),MaxResponseContentBufferSize=4000000};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Replenish/0.11");
        using var head=JsonDocument.Parse(await http.GetByteArrayAsync("https://api.github.com/repos/KonradHoeffner/cedh/commits/gh-pages",ct));
        var sha=head.RootElement.GetProperty("sha").GetString();
        if(sha?.Length!=40 || !sha.All(Uri.IsHexDigit)) throw new InvalidDataException();
        string root="https://raw.githubusercontent.com/KonradHoeffner/cedh/"+sha+"/data/";
        using var data=new MemoryStream(await http.GetByteArrayAsync(root+"decks.json",ct));
        var links=JsonSerializer.Deserialize<string[]>(await http.GetByteArrayAsync(root+"links.json",ct));
        return PublicArchive(data,links,sha);
    }
}
