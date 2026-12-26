using System.Text.RegularExpressions;

namespace DeckLab.Domain;

public enum DeckZone { Main, Sideboard, Commander, Companion, Maybe }

public sealed record DeckLine(string Name, int Quantity, string Code, string Number, string Finish, DeckZone Zone)
{
    public bool Valid => Quantity is >= 1 and <= 999 && Name.Length > 0 &&
        (Code.Length == 0) == (Number.Length == 0) && Enum.IsDefined(Zone) &&
        Finish is "nonfoil" or "foil" or "etched" &&
        new[] { Name,Code,Number }.All(x => x.Length <= 120 && !x.Any(char.IsControl) && x.Trim() == x);
}

public sealed record ListImport(DeckLine[] Lines, int[] Errors)
{
    public bool Valid => Errors.Length == 0 && ValidDeck(Lines);
    public static bool ValidDeck(DeckLine[] lines) => lines.Length is >= 1 and <= 500 &&
        lines.All(x => x is { Name:not null, Code:not null, Number:not null, Valid:true }) &&
        lines.Sum(x => x.Quantity) <= 2000 && lines.Any(x => x.Zone == DeckZone.Main) &&
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(lines).Length <= 400000;

    static readonly Regex Item = new(@"^(?<qty>\d{1,3})x?\s+(?<title>.+)$",RegexOptions.IgnoreCase);
    static readonly Regex Edition = new(@"\s+[\[(](?<set>[A-Za-z0-9]{2,10})[\])]\s+#?(?<num>[^\s]+)$");
    static readonly Regex Finish = new(@"\s+\*(?<mark>F|E|FOIL|ETCHED)\*$",RegexOptions.IgnoreCase);
    static readonly Regex Role = new(@"\s+(?:\*CMDR\*|\[Commander\]|#!Commander)$",RegexOptions.IgnoreCase);

    public static ListImport Parse(string text)
    {
        if (text.Length > 256000) return new([], [1]);
        var zone = DeckZone.Main;
        var lines = new List<DeckLine>();
        var errors = new List<int>();
        using var input = new StringReader(text);
        int position = 0;
        while (input.ReadLine() is string raw)
        {
            position++;
            string s = raw.Trim().TrimStart('\uFEFF').Trim();
            if (s.Length == 0) continue;
            if (s.Length > 512) { errors.Add(position); continue; }
            var header = s.Trim('/','#','[',']',':',' ','-').ToUpperInvariant();
            DeckZone? section = header switch {
                "COMMANDER" or "COMMANDERS" or "COMMANDANT" => DeckZone.Commander,
                "MAIN" or "MAINBOARD" or "DECK" or "MAINDECK" or "MAIN DECK" => DeckZone.Main,
                "SIDEBOARD" or "RÉSERVE" or "RESERVE" => DeckZone.Sideboard,
                "COMPANION" or "COMPAGNON" => DeckZone.Companion,
                "MAYBEBOARD" or "CONSIDERING" => DeckZone.Maybe,
                _ => null };
            if (section != null) { zone = section.Value; continue; }
            if (s.StartsWith("//") || s.StartsWith('#')) continue;
            var target = zone;
            if (s.StartsWith("SB:",StringComparison.OrdinalIgnoreCase)) { target = DeckZone.Sideboard; s=s[3..].Trim(); }
            var match = Item.Match(s);
            if (!match.Success || !int.TryParse(match.Groups["qty"].Value,out int qty))
            { errors.Add(position); continue; }
            var body = match.Groups["title"].Value.Trim();
            if (Role.IsMatch(body)) { target=DeckZone.Commander; body=Role.Replace(body,"").Trim(); }
            var finish = Finish.Match(body);
            var treatment = !finish.Success ? "nonfoil" :
                finish.Groups["mark"].Value.StartsWith("E",StringComparison.OrdinalIgnoreCase) ? "etched" : "foil";
            if (finish.Success) body = body[..finish.Index].Trim();
            var print = Edition.Match(body);
            if (print.Success) body=body[..print.Index].Trim();
            else if (body.Contains(" (") || body.Contains(" [") || body.EndsWith('*'))
            { errors.Add(position); continue; }
            var line = new DeckLine(body,qty,print.Groups["set"].Value.ToUpperInvariant(),
                print.Groups["num"].Value,treatment,target);
            if (line.Valid) lines.Add(line);
            else errors.Add(position);
        }
        return new(lines.ToArray(),errors.ToArray());
    }
}

public sealed record PlannedCard(DeckLine Line, Printing? Print, int Owned)
{
    public bool Matches(Copy c)
    {
        if ((c.Printing?.Finish ?? c.Market?.Finish ?? "nonfoil") != Line.Finish) return false;
        if (Print != null && (c.Printing?.Id ?? c.Market?.Card.Id) is Guid id) return id == Print.Id;
        return string.Equals(c.Name,Line.Name,StringComparison.OrdinalIgnoreCase) &&
            (Line.Code == "" || string.Equals(c.SetCode,Line.Code,StringComparison.OrdinalIgnoreCase) &&
             string.Equals(c.Number,Line.Number,StringComparison.OrdinalIgnoreCase));
    }

    public static PlannedCard[] Compare(IEnumerable<DeckLine> lines, IEnumerable<Copy> copies,
        Func<DeckLine,Printing?> resolve)
    {
        var stock = copies.DistinctBy(c=>c.Id).ToList();
        var result = new List<PlannedCard>();
        foreach (var line in lines)
        {
            var print = resolve(line);
            var plan=new PlannedCard(line,print,0);
            var matched = stock.Where(plan.Matches).Take(line.Quantity).ToList();
            foreach (var copy in matched) stock.Remove(copy);
            result.Add(new(line,print,matched.Count));
        }
        return result.ToArray();
    }
}
