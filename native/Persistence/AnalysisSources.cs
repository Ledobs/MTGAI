using System.IO.Compression;
using System.Text.Json;
using DeckLab.Domain;

namespace DeckLab.Persistence;

// Public data only. Neither deck lists nor collection identifiers are sent to these hosts.
public sealed class AnalysisSources(string directory)
{
    public string OraclePath=>Path.Combine(directory,"oracle.gz");
    public RulesIndex Rules {get;init;}=RulesIndex.Local;
    public Dictionary<string,OracleCard> Cards { get; private set; }=new(StringComparer.OrdinalIgnoreCase);
    public Recipe[] Recipes {get; private set;}=[];
    public DateTime? OracleDate => Stamp("oracle.gz");
    public DateTime? SpellbookDate => Stamp("variants.gz");
    DateTime? Stamp(string name)=>File.Exists(Path.Combine(directory,name)) ? File.GetLastWriteTime(Path.Combine(directory,name)) : null;
    static readonly HttpClient Client=new(new SocketsHttpHandler{AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(10)})
        { Timeout=TimeSpan.FromMinutes(4),MaxResponseContentBufferSize=110_000_000 };
    static AnalysisSources()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("Replenish/0.7 (personal deck analysis)");
        Client.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/gzip, */*");
    }

    public async Task<bool> Load(bool refresh,CancellationToken ct,bool oracleOnly=false)
    {
        Directory.CreateDirectory(directory);
        async Task<bool> Fetch<T>(string name,Func<Stream,T> parse,Action<T> assign,bool cached)
        {
            var file=Path.Combine(directory,name);
            var temp=file+Guid.NewGuid().ToString("N")+".part";
            T Read(string path)
            {
                using var input=File.OpenRead(path);
                using var zip=new GZipStream(input,CompressionMode.Decompress);
                return parse(zip);
            }
            try
            {
                if(!refresh && File.Exists(file))
                {
                    if(!cached) assign(Read(file));
                    return true;
                }
                string url="https://json.commanderspellbook.com/variants.json.gz";
                if(name=="oracle.gz")
                {
                    using var manifest=JsonDocument.Parse(await Client.GetByteArrayAsync("https://api.scryfall.com/bulk-data/oracle-cards",ct));
                    var uri=new Uri(manifest.RootElement.GetProperty("jsonl_download_uri").GetString()!);
                    if(uri.Scheme!="https" || uri.Host!="data.scryfall.io" || !uri.IsDefaultPort ||
                       !uri.AbsolutePath.StartsWith("/oracle-cards/",StringComparison.Ordinal)) throw new InvalidDataException();
                    url=uri.AbsoluteUri;
                }
                await File.WriteAllBytesAsync(temp,await Client.GetByteArrayAsync(url,ct),ct);
                var data=Read(temp);
                if(data is Recipe[] r && r.Length<1000 || data is Dictionary<string,OracleCard> d && d.Count<10000)
                    throw new InvalidDataException();
                ct.ThrowIfCancellationRequested();
                File.Move(temp,file,true);
                assign(data);
                return true;
            }
            catch(Exception ex) when(!ct.IsCancellationRequested)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                if(!cached && File.Exists(file) && refresh)
                    try { assign(Read(file)); } catch(Exception error) { System.Diagnostics.Debug.WriteLine(error); }
                return false;
            }
            finally { File.Delete(temp); }
        }
        var oracle=await Fetch("oracle.gz",s=>ReadCards(s,ct),v=>Cards=v,Cards.Count>0);
        if(oracleOnly) return oracle;
        var combos=await Fetch("variants.gz",s=>ReadRecipes(s,ct),v=>Recipes=v,Recipes.Length>0);
        return oracle && combos;
    }

    static string Get(JsonElement o,string key)=>o.TryGetProperty(key,out var x) && x.ValueKind==JsonValueKind.String ? x.GetString()! : "";
    static string Letters(JsonElement o,string key)=>o.TryGetProperty(key,out var x) ? string.Concat(x.EnumerateArray().Select(v=>v.GetString())) : "";

    public static Dictionary<string,OracleCard> ReadCards(Stream file,CancellationToken ct=default)
    {
        var result=new Dictionary<string,OracleCard>(StringComparer.OrdinalIgnoreCase);
        using var input=new StreamReader(file,leaveOpen:true);
        while(input.ReadLine() is {} line)
        {
            ct.ThrowIfCancellationRequested();
            if(line.Length==0) continue;
            using var json=JsonDocument.Parse(line);
            var o=json.RootElement;
            if(Get(o,"layout") is "art_series" or "token" or "double_faced_token" or "emblem" or "reversible_card") continue;
            // Oracle bulk data can use a digital printing for a paper card (e.g. Mox Diamond).
            if(o.TryGetProperty("digital",out var digital) && digital.GetBoolean() &&
                (!o.TryGetProperty("legalities",out var legal) ||
                !new[]{"commander","legacy","vintage","modern","pauper","pioneer","standard"}
                    .Any(format=>Get(legal,format) is "legal" or "banned" or "restricted"))) continue;
            var name=Get(o,"name");
            var face=o.TryGetProperty("card_faces",out var faces) && faces.GetArrayLength()>0 ? faces[0] : o;
            var text=Get(o,"oracle_text");
            if(text=="" && faces.ValueKind==JsonValueKind.Array)
                text=string.Join("\n",faces.EnumerateArray().Select(f=>Get(f,"oracle_text")));
            var cost=Get(o,"mana_cost");
            var card=new OracleCard(name,Get(o,"type_line"),text,o.TryGetProperty("cmc",out var v) && v.ValueKind==JsonValueKind.Number ? v.GetDouble():null,
                cost=="" ? Get(face,"mana_cost") : cost,Letters(o,"color_identity"),Letters(o,"produced_mana"),
                o.TryGetProperty("game_changer",out var gc) && gc.ValueKind==JsonValueKind.True,
                o.GetProperty("legalities").Deserialize<Dictionary<string,string>>()!,
                o.TryGetProperty("image_uris",out var images) || face.TryGetProperty("image_uris",out images) ? Get(images,"normal") : null,
                int.TryParse(Get(face,"power"),out var power)?power:null,
                int.TryParse(Get(face,"toughness"),out var toughness)?toughness:null,
                o.TryGetProperty("keywords",out var keywords)?keywords.Deserialize<string[]>():[],Get(o,"oracle_id"),
                faces.ValueKind==JsonValueKind.Array?Get(face,"oracle_text"):null) {
                    Loyalty=int.TryParse(Get(face,"loyalty"),out int loyalty)?loyalty:null,
                    Prepare=Get(o,"layout")=="prepare" && faces.GetArrayLength()==2?
                        new(Get(faces[1],"name"),Get(faces[1],"mana_cost"),Get(faces[1],"type_line"),Get(faces[1],"oracle_text")):null
                };
            if(card.Prepare!=null) card=card with {Cost=Get(face,"mana_cost")};
            result[name]=card;
            if(name.Contains(" // ")) result.TryAdd(name.Split(" // ")[0],card);
        }
        return result;
    }

    // The export is a single large wrapper object. Retain only one variant document at a time.
    public static Recipe[] ReadRecipes(Stream file,CancellationToken ct=default)
    {
        var result=new List<Recipe>();
        var buffer=new byte[1024*1024];
        int end=file.ReadAtLeast(buffer,buffer.Length,false);
        int pos=buffer.AsSpan(0,end).IndexOf("\"variants\""u8);
        if(pos<0) throw new InvalidDataException();
        pos=Array.IndexOf(buffer,(byte)'[',pos,end-pos)+1;
        if(pos==0) throw new InvalidDataException();
        while(true)
        {
            ct.ThrowIfCancellationRequested();
            if(end-pos<262144 && end==buffer.Length)
            {
                Buffer.BlockCopy(buffer,pos,buffer,0,end-pos);
                end-=pos;
                pos=0;
                end+=file.ReadAtLeast(buffer.AsSpan(end),buffer.Length-end,false);
            }
            while(pos<end && buffer[pos] is 32 or 9 or 10 or 13 or 44) pos++;
            if(pos>=end) throw new InvalidDataException();
            if(buffer[pos]==']') break;
            var reader=new Utf8JsonReader(buffer.AsSpan(pos,end-pos));
            using var json=JsonDocument.ParseValue(ref reader);
            pos+=(int)reader.BytesConsumed;
            var o=json.RootElement;
            if(Get(o,"status")!="OK") continue;
            var slots=o.GetProperty("requires").EnumerateArray().Select(s=>{
                if(!s.TryGetProperty("template",out var t) || Get(t,"name")=="") return "";
                var qty=s.TryGetProperty("quantity",out var q)?q.GetInt32():1;
                return (qty>1?qty+" × ":"")+Get(t,"name")+
                    (s.TryGetProperty("mustBeCommander",out var flag) && flag.ValueKind==JsonValueKind.True?" (Commander)":"");
            }).ToArray();
            if(slots.Any(string.IsNullOrWhiteSpace)) continue;
            var parts=o.GetProperty("uses").EnumerateArray().Select(u=>new ComboPart(Get(u.GetProperty("card"),"name"),
                u.GetProperty("quantity").GetInt32(),u.GetProperty("mustBeCommander").GetBoolean(),Letters(u,"zoneLocations"))).ToArray();
            if(parts.Length==0 || parts.Length+slots.Length<2) continue;
            var requirements=new[]{"manaNeeded","notablePrerequisites","easyPrerequisites"}.Select(k=>Get(o,k)).Where(s=>s!="");
            var results=o.GetProperty("produces").EnumerateArray().Select(p=>Get(p.GetProperty("feature"),"name"));
            result.Add(new(Get(o,"id"),parts,Get(o,"identity"),string.Join(" · ",requirements),string.Join(" · ",results),
                Get(o,"description"),o.TryGetProperty("popularity",out var pop) && pop.ValueKind==JsonValueKind.Number ? pop.GetInt32():0)
                {Slots=slots});
        }
        return result.ToArray();
    }
}
