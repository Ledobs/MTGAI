using System.Text.RegularExpressions;
using DeckLab.Domain;
using Microsoft.Data.Sqlite;

namespace DeckLab.Persistence;

public sealed partial class RulesIndex
{
    const string Columns="s.kind,s.id,s.section,s.body,s.url,s.edition,s.stamp,s.parent,s.links,s.lang,s.digest";
    public Evidence[] Retrieve(string question,string references="",string oracleId="",string face="",string clause="")
    {
        if(!Ready) return [];
        using var db=Open(FileName,SqliteOpenMode.ReadOnly);
        using var cmd=db.CreateCommand();
        List<Evidence> hits=[];
        void Get(string sql,params string[] args)
        {
            if(hits.Count>=5) return;
            cmd.CommandText="SELECT "+Columns+" FROM sources s "+sql+" LIMIT 8";
            cmd.Parameters.Clear();
            for(int i=0;i<args.Length;i++) cmd.Parameters.AddWithValue("$p"+i,args[i]);
            using var rows=cmd.ExecuteReader();
            while(hits.Count<5 && rows.Read())
            {
                var d=new Evidence(rows.GetString(0),rows.GetString(1),rows.GetString(2),rows.GetString(3),
                    rows.GetString(4),rows.GetString(5),rows.GetString(6),rows.GetString(7),rows.GetString(8),rows.GetString(9));
                if(d.SafeLink && d.Digest==rows.GetString(10) && !hits.Contains(d)) hits.Add(d);
            }
        }
        void Rule(string id)=>Get("WHERE s.kind='CR' AND s.id=$p0",id);
        string q=question[..Math.Min(400,question.Length)].ToLowerInvariant();
        if(Guid.TryParse(q,out var guid)) oracleId=guid.ToString();
        if(oracleId!="")
            Get("WHERE s.kind='Oracle' AND s.id=$p0 AND ($p1='' OR s.section=$p1) AND ($p2='' OR instr($p2,s.body)>0) ORDER BY s.rowid",
                oracleId,face,clause);
        foreach(var n in Number.Matches(references).Select(m=>m.Value).Distinct().Take(5)) Rule(n);
        if(oracleId!="") Get("WHERE s.kind='Ruling' AND s.id=$p0 ORDER BY s.stamp DESC,s.rowid",oracleId);
        if(!Guid.TryParse(q,out _))
            foreach(var n in Number.Matches(q).Take(3)) Rule(n.Value);
        foreach(var hit in hits.Where(d=>d.Kind=="CR").ToArray())
        {
            foreach(var link in hit.Links.Split(' ',StringSplitOptions.RemoveEmptyEntries).Take(2)) Rule(link);
            if(hit.Parent!="") Rule(hit.Parent);
        }
        var terms=Terms(q);
        if(terms.Length>0)
            Get("JOIN search ON search.rowid=s.rowid WHERE search MATCH $p0 AND s.kind='CR' ORDER BY bm25(search),s.rowid",
                string.Join(" OR ",terms.Select(t=>"\""+t+"\"")));
        return [..hits];
    }

    internal static string[] Terms(string q)
    {
        List<string> words=[];
        foreach(var word in Regex.Matches(q.ToLowerInvariant(),@"[\p{L}]+").Select(m=>m.Value).Take(60))
        {
            string term=word switch {
                "piocher" or "pioche" or "piochées" or "draw"=>"draw",
                "recherche" or "chercher" or "tutor" or "search"=>"search",
                "mélange" or "mélanger" or "shuffle"=>"shuffle",
                "library" or "bibliothèque"=>"library","dessus" or "top"=>"top",
                "révéler" or "reveal"=>"reveal","main" or "hand"=>"hand",
                "tap" or "tapped" or "engagé" or "engager"=>"tap",
                "lands" or "terrains" or "terrain"=>"land","mana"=>"mana",
                "coût" or "payer" or "payé" or "paiement"=>"cost",
                "lancer" or "cast"=>"cast","cible" or "cibles" or "target"=>"target",
                "token" or "jeton" or "tokens"=>"token","pile" or "stack"=>"stack",
                "priority" or "priorité"=>"priority","trigger" or "déclenche" or "déclenchement"=>"triggered",
                "trample" or "piétinement"=>"trample","exil" or "exile"=>"exile",
                "cimetière" or "graveyard"=>"graveyard","sacrifice" or "sacrifier"=>"sacrifice",
                "vie" or "pv"=>"life","proliférer" or "proliferate"=>"proliferate",_=>""};
            if(term!="") words.Add(term);
        }
        return words.Distinct().ToArray();
    }

    public void QueueMissing(IEnumerable<OracleCard> cards)
    {
        if(!Ready) return;
        using var db=Open(Path.Combine(directory,"unknown.sqlite"),SqliteOpenMode.ReadWriteCreate);
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="CREATE TABLE IF NOT EXISTS missing(mechanic TEXT,id TEXT,section TEXT,clause TEXT,PRIMARY KEY(mechanic,id,section,clause))";
        cmd.ExecuteNonQuery();
        cmd.CommandText="INSERT OR IGNORE INTO missing VALUES($m,$i,$f,$b)";
        foreach(var card in cards.Distinct())
        foreach(var op in TrainingOracle.Compile(card).Instructions.Where(i=>i.Code==Op.Unknown))
        {
            var mechanism=Terms(op.Clause).FirstOrDefault()??(op.Clause.Contains(": ")?"activation":"autre");
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$m",mechanism);
            cmd.Parameters.AddWithValue("$i",card.OracleId);
            cmd.Parameters.AddWithValue("$f",card.Name);
            cmd.Parameters.AddWithValue("$b",op.Clause);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
