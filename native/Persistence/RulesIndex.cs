using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeckLab.Domain;
using Microsoft.Data.Sqlite;

namespace DeckLab.Persistence;

public sealed record Evidence(string Kind,string Id,string Section,string Body,string Url,string Edition,string Date,
    string Parent="",string Links="",string Language="en")
{
    public string Digest=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Body)));
    public bool SafeLink=>Uri.TryCreate(Url,UriKind.Absolute,out var u) && u.Scheme=="https" && u.IsDefaultPort &&
        u.Host is "media.wizards.com" or "magic.wizards.com" or "scryfall.com" or "api.scryfall.com";
}

public sealed partial class RulesIndex(string directory)
{
    const string Edition="2026-11-06";
    const string RulingsUrl="https://api.scryfall.com/bulk-data/rulings";
    public string FileName=>Path.Combine(directory,"rules-v1.sqlite");
    public bool Ready=>File.Exists(FileName);
    public static RulesIndex Local=>new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Replenish","Rules"));
    static readonly HttpClient Client=new(new SocketsHttpHandler {AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.None})
        {Timeout=TimeSpan.FromMinutes(3),MaxResponseContentBufferSize=32_000_000};
    static RulesIndex()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("Replenish/0.20 (local rules index)");
        Client.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/gzip, text/plain, */*");
    }
    // Only fixed public endpoints. No event, question or deck goes into an HTTP request.
    public async Task Update(string oracle,CancellationToken ct)
    {
        var rules=await Client.GetStringAsync(TrainingMatch.RulesUrl,ct);
        using var manifest=JsonDocument.Parse(await Client.GetByteArrayAsync(RulingsUrl,ct));
        var url=new Uri(manifest.RootElement.GetProperty("jsonl_download_uri").GetString()!);
        if(url.Scheme!="https" || url.Host!="data.scryfall.io" || !url.IsDefaultPort ||
           !url.AbsolutePath.StartsWith("/rulings/",StringComparison.Ordinal)) throw new InvalidDataException();
        var rulings=await Client.GetByteArrayAsync(url,ct);
        await Task.Run(()=>Import(oracle,rules,new MemoryStream(rulings),ct),ct);
    }

    static readonly Regex Heading=new(@"^(\d{3})(?:\.(\d+[a-z]?))?\.?\s+(.+)$");
    static readonly Regex Number=new(@"\b[1-9]\d\d(?:\.\d+[a-z]?)?\b");
    static IEnumerable<Evidence> Rules(string text)
    {
        if(!text.Contains("These rules are effective as of November 6, 2026.")) throw new InvalidDataException("Édition CR inattendue");
        bool started=false;
        foreach(var raw in text.Split('\n'))
        {
            string line=raw.Trim();
            if(line.StartsWith("100.1. ")) started=true;
            if(!started) continue;
            if(line=="Glossary") break;
            var m=Heading.Match(line);
            if(!m.Success) continue;
            var key=m.Groups[1].Value;
            var sub=m.Groups[2].Value;
            string id=key+(sub.Length==0?"":"."+sub);
            string parent=sub.Length==0?"":char.IsLetter(sub[^1])?id[..^1]:key;
            string body=m.Groups[3].Value;
            string links=string.Join(" ",Number.Matches(body).Select(n=>n.Value).Where(x=>x.Contains('.')).Distinct());
            yield return new("CR",id,id,body,TrainingMatch.RulesUrl,Edition,Edition,parent,links);
        }
    }
    static IEnumerable<JsonElement> Lines(Stream data,CancellationToken ct)
    {
        using var zip=new GZipStream(data,CompressionMode.Decompress);
        using var reader=new StreamReader(zip);
        while(reader.ReadLine() is {} line)
        {
            ct.ThrowIfCancellationRequested();
            if(line.Length==0) continue;
            using var doc=JsonDocument.Parse(line);
            yield return doc.RootElement;
        }
    }
    public void Import(string oracle,string rules,Stream rulings,CancellationToken ct)
    {
        using var input=File.OpenRead(oracle);
        using var updates=rulings;
        var date=File.GetLastWriteTimeUtc(oracle).ToString("yyyy-MM-dd");
        IEnumerable<Evidence> Documents()
        {
            foreach(var r in Rules(rules)) yield return r;
            var links=new Dictionary<string,string>();
            foreach(var c in Lines(input,ct))
            {
                if(!c.TryGetProperty("oracle_id",out var oid) || oid.GetString() is not {} id ||
                    c.GetProperty("lang").GetString()!="en" || c.GetProperty("layout").GetString() is "reversible_card" or "art_series" or "emblem" or "token" or "double_faced_token") continue;
                var url=c.GetProperty("scryfall_uri").GetString()!.Split('?')[0];
                links[id]=c.GetProperty("rulings_uri").GetString()!;
                IEnumerable<JsonElement> faces=c.TryGetProperty("card_faces",out var both)?both.EnumerateArray():[c];
                foreach(var face in faces)
                {
                    if(!face.TryGetProperty("oracle_text",out var value)) continue;
                    var name=face.GetProperty("name").GetString()!;
                    foreach(var clause in value.GetString()!.Split('\n',StringSplitOptions.RemoveEmptyEntries))
                        yield return new("Oracle",id,name,clause,url,date,date);
                }
            }
            foreach(var r in Lines(updates,ct))
            {
                if(r.GetProperty("source").GetString()!="wotc" || string.IsNullOrWhiteSpace(r.GetProperty("comment").GetString())) continue;
                string id=r.GetProperty("oracle_id").GetString()!;
                string when=r.GetProperty("published_at").GetString()!;
                if(links.TryGetValue(id,out var link))
                    yield return new("Ruling",id,when,r.GetProperty("comment").GetString()!,link,when,when);
            }
        }
        Replace(Documents(),ct,true);
    }
    static SqliteConnection Open(string file,SqliteOpenMode mode)
    {
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false,Mode=mode}.ToString());
        db.Open();
        return db;
    }
    public void Replace(IEnumerable<Evidence> docs,CancellationToken ct,bool full=false)
    {
        Directory.CreateDirectory(directory);
        string tmp=FileName+"."+Guid.NewGuid().ToString("N")+".part";
        try
        {
            using(var db=Open(tmp,SqliteOpenMode.ReadWriteCreate))
            using(var cmd=db.CreateCommand())
            {
                cmd.CommandText="""
                    CREATE TABLE sources(kind TEXT,id TEXT,section TEXT,body TEXT,url TEXT,edition TEXT,stamp TEXT,parent TEXT,links TEXT,lang TEXT,digest TEXT,
                        UNIQUE(kind,id,section,digest));
                    CREATE VIRTUAL TABLE search USING fts5(section,body,content='sources',tokenize='unicode61 remove_diacritics 2');
                    """;
                cmd.ExecuteNonQuery();
                using var tx=db.BeginTransaction();
                cmd.Transaction=tx;
                cmd.CommandText="INSERT OR IGNORE INTO sources VALUES($k,$i,$s,$b,$u,$e,$d,$p,$r,$l,$h)";
                foreach(char key in "kisbuedprlh") cmd.Parameters.Add("$"+key,SqliteType.Text);
                cmd.Prepare();
                var seen=new Dictionary<string,string>();
                foreach(var d in docs)
                {
                    ct.ThrowIfCancellationRequested();
                    if(!d.SafeLink || d.Language!="en" || string.IsNullOrWhiteSpace(d.Body) || d.Id.Length==0 ||
                        !DateOnly.TryParse(d.Date,out _) || d.Kind is not ("Oracle" or "CR" or "Ruling")) throw new InvalidDataException("Source invalide");
                    if(d.Kind=="CR")
                    {
                        if(d.Edition!=Edition || seen.TryGetValue(d.Id,out var other) && other!=d.Body)
                            throw new InvalidDataException("Règles incompatibles");
                        seen[d.Id]=d.Body;
                    }
                    string[] values=[d.Kind,d.Id,d.Section,d.Body,d.Url,d.Edition,d.Date,d.Parent,d.Links,d.Language,d.Digest];
                    for(int i=0;i<values.Length;i++) cmd.Parameters[i].Value=values[i];
                    cmd.ExecuteNonQuery();
                }
                cmd.Parameters.Clear();
                cmd.CommandText="SELECT count(*) FROM sources";
                if((long)cmd.ExecuteScalar()!<1) throw new InvalidDataException();
                if(full)
                {
                    cmd.CommandText="SELECT count(*) FROM sources WHERE kind='Ruling'";
                    if(seen.Count<3000 || !seen.ContainsKey("701.24b") || !seen.ContainsKey("903.1") ||
                        (long)cmd.ExecuteScalar()!<10000) throw new InvalidDataException("Corpus CR ou rulings incomplet");
                    cmd.CommandText="SELECT count(DISTINCT id) FROM sources WHERE kind='Oracle'";
                    if((long)cmd.ExecuteScalar()!<20000) throw new InvalidDataException("Corpus Oracle incomplet");
                }
                ct.ThrowIfCancellationRequested();
                using var cancel=ct.Register(cmd.Cancel);
                cmd.CommandText="INSERT INTO search(search) VALUES('rebuild'); INSERT INTO search(search) VALUES('integrity-check');";
                cmd.ExecuteNonQuery();
                tx.Commit();
                cmd.Transaction=null;
                cmd.CommandText="PRAGMA quick_check";
                if((string?)cmd.ExecuteScalar()!="ok") throw new InvalidDataException();
            }
            ct.ThrowIfCancellationRequested();
            File.Move(tmp,FileName,true);
        }
        finally {File.Delete(tmp);}
    }
}
