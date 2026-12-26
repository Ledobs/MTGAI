using DeckLab.Domain;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace DeckLab.Persistence;

// Local table history has no effect on physical inventory or the pairing protocol.
public sealed class GameJournal(string path)
{
    SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        using var init = db.CreateCommand();
        init.CommandText = """
            CREATE TABLE IF NOT EXISTS games (id TEXT PRIMARY KEY, finished INTEGER, data TEXT NOT NULL);
            """;
        init.ExecuteNonQuery();
        return db;
    }

    public void Save(Round? active,Round? finished = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM games WHERE id='active'";
        cmd.ExecuteNonQuery();
        foreach (var row in new[] { active,finished })
        {
            if (row == null) continue;
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT OR REPLACE INTO games VALUES ($id,$time,$data)";
            cmd.Parameters.AddWithValue("$id",row.Ended == null ? "active" : $"{row.MatchId:N}/{row.Number}");
            cmd.Parameters.AddWithValue("$time",row.Ended?.ToUnixTimeMilliseconds() ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$data",JsonSerializer.Serialize(row));
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public bool RemoveFinished(Round round)
    {
        if(round.Ended==null) return false;
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM games WHERE id=$id AND finished IS NOT NULL";
        cmd.Parameters.AddWithValue("$id",$"{round.MatchId:N}/{round.Number}");
        return cmd.ExecuteNonQuery()==1;
    }

    public Round? Resume() => Read(false).SingleOrDefault();
    public List<Round> History() => Read(true);
    List<Round> Read(bool history)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = history ? "SELECT data FROM games WHERE finished IS NOT NULL ORDER BY finished DESC" :
            "SELECT data FROM games WHERE id='active'";
        using var rows = cmd.ExecuteReader();
        var result = new List<Round>();
        while (rows.Read()) result.Add(JsonSerializer.Deserialize<Round>(rows.GetString(0))!);
        return result;
    }
}
