using System.Text;
using System.Text.RegularExpressions;

namespace DeckLab.Domain;

public record PrintKey(Guid Id,string Name,string Code,string Number,int Year=0);
public record ScanResult(PrintKey[] Matches,bool Exact);

public sealed class ScanIndex
{
    readonly Dictionary<string,List<PrintKey>> titles = [];
    readonly Dictionary<(string,string),List<PrintKey>> numbers = [];
    readonly Dictionary<string,List<PrintKey>> byNumber = [];
    readonly Dictionary<Guid,PrintKey> byId = [];
    static readonly Regex Fraction = new(@"(?<!\d)(\d{1,4})\s*/\s*(\d{2,4})(?!\d)");
    static readonly Regex Year = new(@"\b(?:19|20)\d{2}\b");
    static readonly Regex Reference = new(@"(?:^|:\s*)([A-Z][A-Z ,’'\-]{6,48}?)\s+(?:DEALS|GETS|HAS|GAINS|ENTERS|IS PUT|ATTACKS)\b");
    static readonly Regex Word = new(@"(?<![A-Z0-9])([A-Z0-9]{2,6})(?![A-Z0-9])");
    static readonly Regex Serial = new(@"(?<![A-Z0-9/])(?:[CRUMPS]\s*)?(\d{1,5}[A-Z]?)(?![A-Z0-9])");

    public ScanIndex(IEnumerable<PrintKey> cards)
    {
        foreach (var c in cards)
        {
            var key = Title(c.Name.Split(" // ")[0]);
            if (!titles.TryGetValue(key,out var group)) titles.Add(key,group=[]);
            group.Add(c);
            byId[c.Id]=c;
            if (!byNumber.TryGetValue(Number(c.Number),out var serial)) byNumber[Number(c.Number)]=serial=[];
            serial.Add(c);
            var pair = (c.Code.ToUpperInvariant(),Number(c.Number));
            if (!numbers.TryGetValue(pair,out var same)) numbers.Add(pair,same=[]);
            same.Add(c);
        }
    }

    static string Title(string name) => new(name.Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
    static string Number(string number) => number.ToUpperInvariant().TrimStart('0');

    public ScanResult Combine(ScanResult text,VisualHit? visual)
    {
        if (text.Exact || visual is not { ArtMatch:true } || !byId.TryGetValue(visual.Id,out var card)) return text;
        if (text.Matches.Length>0 && !text.Matches.Any(p=>p.Id==card.Id) && !visual.SymbolMatch) return text;
        var options=titles[Title(card.Name.Split(" // ")[0])];
        return new([card,..options.Where(c=>c.Id!=card.Id)],visual.SymbolMatch);
    }

    public ScanResult Read(string input)
    {
        var rows = input.ToUpperInvariant().Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries)
            .Take(80).Select(x => x.Trim()).Where(x=>x.Length is >0 and < 180).ToArray();
        var variants = new Dictionary<Guid,PrintKey>();
        foreach (var row in rows.Take(6))
        {
            var title = Title(row);
            // A mana symbol may be read as an extra character after the title.
            for (int trim=0;trim<=3 && title.Length-trim>=2;trim++)
            {
                if (trim>0 && title.Length-trim<7) break;
                if (!titles.TryGetValue(title[..(title.Length-trim)],out var found)) continue;
                foreach (var c in found) variants[c.Id]=c;
                break;
            }
            if (variants.Count>0) break;
        }

        var footer = string.Join("\n",rows.TakeLast(9));
        var serials = Fraction.Matches(footer).Select(m=>Number(m.Groups[1].Value)).Distinct().ToArray();
        var years = Year.Matches(footer).Select(m=>int.Parse(m.Value)).ToHashSet();
        // On older frames the name is often more readable in the rules box.
        if (variants.Count==0)
            foreach (string row in rows)
                if (Reference.Match(row) is { Success:true } mention &&
                    titles.TryGetValue(Title(mention.Groups[1].Value),out var named))
                {
                    foreach (var c in named) variants[c.Id]=c;
                    break;
                }
        var codes = Word.Matches(footer).Select(m=>m.Groups[1].Value).Distinct().ToHashSet();
        var nums = Serial.Matches(footer).Select(m=>Number(m.Groups[1].Value)).Distinct().ToHashSet();
        var confirmed = variants.Values.Where(c=>codes.Contains(c.Code) && nums.Contains(Number(c.Number))).ToArray();
        if (confirmed.Length == 1) return new(confirmed,true);
        if (variants.Count>0)
            return new(variants.Values.OrderByDescending(c=>serials.Contains(Number(c.Number)))
                .ThenByDescending(c=>years.Contains(c.Year)).ThenByDescending(c=>codes.Contains(c.Code))
                .ThenByDescending(c=>nums.Contains(Number(c.Number))).ThenBy(c=>c.Code).ToArray(),false);

        // A fraction and a copyright year are clues only. Different sets share numbers.
        if (serials.Length==1 && byNumber.TryGetValue(serials[0],out var pool))
        {
            var old=pool.Where(c=>years.Contains(c.Year)).ToArray();
            if (old.Length is >0 and <=24) return new(old,false);
        }

        // A localized title may be missing from Default Cards. Require a plausible printed
        // set code followed by a language and never auto-accept this weaker evidence.
        foreach (Match m in Regex.Matches(footer,@"\b([A-Z0-9]{2,6})[^\w]{1,5}(?:EN|FR|ES|IT|DE|PT|JA|RU|KO|ZHS|ZHT)\b"))
            foreach (string num in nums)
                if (numbers.TryGetValue((m.Groups[1].Value,num),out var found))
                    foreach (var card in found) variants[card.Id]=card;
        return new(variants.Values.ToArray(),false);
    }
}
