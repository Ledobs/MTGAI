using System.Text.RegularExpressions;

namespace DeckLab.Domain;

internal static partial class OracleGrammar
{
    // Expand keyword abilities into the same programs as their long-form rules.
    // Repeated instances create distinct triggers even on the same printed line.
    internal static Instruction[]? KeywordLine(string line)
    {
        if(line.Length is 0 or >4096 || line.Contains(':')) return null;
        string body=Regex.Replace(line,@" \([^()]*\)(?=[,;] |$)","");
        List<Instruction> programs=[];
        foreach(string word in body.Split([", ","; "],StringSplitOptions.None))
        {
            string lower=word.ToLowerInvariant();
            if(KeywordText.IsMatch(lower) || lower is "partner" or "flash" or "decayed")
            {
                programs.Add(new(Op.Keyword,word));
                continue;
            }
            var bushido=Regex.Match(lower,@"^bushido ([1-9]\d?)$");
            string? expansion=lower switch {
                "prowess"=>"Whenever you cast a noncreature spell, this creature gets +1/+1 until end of turn.",
                "exalted"=>"Whenever a creature you control attacks alone, it gets +1/+1 until end of turn.",
                _ when bushido.Success=>"Whenever this creature blocks or becomes blocked, it gets +"+
                    bushido.Groups[1].Value+"/+"+bushido.Groups[1].Value+" until end of turn.",
                _=>null};
            if(expansion==null || Read(expansion,false,"") is not {} plan) return null;
            programs.Add(new(Op.Plan,word,Plan:plan));
        }
        return [..programs];
    }
}
