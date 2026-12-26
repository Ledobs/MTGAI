namespace DeckLab.Domain;

public sealed record TrainingDeck(string Name,string Source,DeckLine[] Lines,PlannedCard[]? Prints=null)
{
    public string? PublicId {get;init;}
    public string? Revision {get;init;}
    public string? Copied {get;init;}
    public string? ListDate {get;init;}
    public string? MoxfieldUrl=>ValidId(PublicId)?"https://moxfield.com/decks/"+PublicId:null;
    public static bool ValidId(string? id)=>id is {Length:>0 and <80} && id.All(c=>char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    public static string? PublicLink(string? url)
    {
        foreach(var prefix in new[]{"https://moxfield.com/decks/","https://www.moxfield.com/decks/"})
            if(url!=null && url.StartsWith(prefix,StringComparison.Ordinal) && ValidId(url[prefix.Length..])) return url[prefix.Length..];
        return null;
    }
    public int Main=>Lines.Where(x=>x.Zone==DeckZone.Main).Sum(x=>x.Quantity);
    public int Leaders=>Lines.Where(x=>x.Zone==DeckZone.Commander).Sum(x=>x.Quantity);
    public bool Fits(bool commander)=>ListImport.ValidDeck(Lines) && (commander ?
        Leaders is 1 or 2 && Main+Leaders==100 : Leaders==0 && Main>=60);
    public static TrainingDeck? From(Snapshot snapshot,Guid id)
    {
        if(snapshot.Decks.FirstOrDefault(x=>x.Id==id) is not {} d) return null;
        if(snapshot.Lists.TryGetValue(id,out var list)) return new(d.Name,d.Format,list,snapshot.Plans.GetValueOrDefault(id));
        var linked=snapshot.Copies.Where(c=>c.For(id)!=Readiness.Unlinked).ToArray();
        return new(d.Name,d.Format,linked.Select(c=>new DeckLine(c.Name,1,c.SetCode,c.Number,"nonfoil",DeckZone.Main)).ToArray());
    }

    public string[] Missing(IReadOnlyDictionary<string,OracleCard> index)=>Lines
        .Where(x=>x.Zone is DeckZone.Commander or DeckZone.Main && !index.ContainsKey(DeckStudy.Canonical(x.Name)))
        .Select(x=>x.Name).ToArray();

    internal PracticeTable Deal(IReadOnlyDictionary<string,OracleCard> index,int life,int seed)
    {
        var id=Guid.NewGuid();
        var info=new CatalogInfo(DateTimeOffset.UtcNow,null,0);
        PlannedCard Plan(DeckLine l,int i)
        {
            var print=Prints!=null && i<Prints.Length?Prints[i].Print:null;
            if((print==null || string.IsNullOrWhiteSpace(print.Front)) && index.TryGetValue(DeckStudy.Canonical(l.Name),out var rules))
                print=print!=null?print with {Front=rules.Image}:new(Guid.Empty,rules.Name,l.Code,"Scryfall",l.Number,"en",[],null,null,null,
                    rules.Image,null,null,TypeLine:rules.Type,Oracle:rules.Text);
            return new(l,print,0);
        }
        return new(new Snapshot([],[],0,null){Catalog=info,Lists=new Dictionary<Guid,DeckLine[]>{{id,Lines}},
            Plans=new Dictionary<Guid,PlannedCard[]>{{id,Lines.Select(Plan).ToArray()}}},id,life,seed){TrackInstances=true};
    }
}
