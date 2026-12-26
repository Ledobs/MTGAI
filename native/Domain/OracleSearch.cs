using System.Text.RegularExpressions;

namespace DeckLab.Domain;

public sealed record SearchSpec(string Filter,PlayZone Destination,bool Reveal,bool Tapped,int LifeLoss,bool HandOrGrave=false,bool ForOpponent=false)
{
    public bool Restricted=>Filter!="";
    public string Label=>"Search Library · "+(Restricted?Filter:"card")+(Reveal?" · Reveal":"")+
        (Destination==PlayZone.Library?" · Shuffle → Top":" → "+(HandOrGrave?"Hand / Graveyard":Destination==PlayZone.Field?"Battlefield":Destination.ToString())+(Tapped?" tapped":"")+" · Shuffle")+
        (LifeLoss==0?"":$" · Lose {LifeLoss} life");

    public bool Accepts(OracleCard? card)
    {
        if(!Restricted) return true;
        if(card==null) return false;
        var types=card.Type.Split(" // ")[0].Split(' ');
        foreach(var choice in Filter.Split(" or "))
        {
            bool match=true;
            foreach(var part in choice.Split(' '))
            {
                var pip=part switch {"white"=>'W',"blue"=>'U',"black"=>'B',"red"=>'R',"green"=>'G',_=>'\0'};
                if(pip!='\0'? !card.Cost.Split(" // ")[0].Contains(pip):!types.Contains(part,StringComparer.OrdinalIgnoreCase)) match=false;
            }
            if(match) return true;
        }
        return false;
    }
}

internal static partial class OracleGrammar
{
    const string Quality=@"(?:(?:white|blue|black|red|green|basic|legendary) )?(?:creature|artifact|instant|sorcery|enchantment|land|planeswalker|Plains|Island|Swamp|Mountain|Forest)";
    static readonly Regex Tutor=new(@"^[Ss]earch your library for an? (?:("+Quality+@"(?: or "+Quality+@")?) )?card,( reveal it,)? (?:then shuffle and put (?:that card|the card|it) on top(?: of your library)?|put (?:that card|the card|it) (into your hand(?: or graveyard)?|onto the battlefield(?: tapped)?), then shuffle(?: your library)?)\.(?: You lose ([1-9]) life\.)?$");
    static SearchSpec? SearchInstruction(string text)
    {
        var m=Tutor.Match(text);
        if(!m.Success) return null;
        var dest=m.Groups[3].Value;
        return new(m.Groups[1].Value,dest==""?PlayZone.Library:dest.StartsWith("into your hand")?PlayZone.Hand:PlayZone.Field,
            m.Groups[2].Success,dest.EndsWith(" tapped"),m.Groups[4].Success?int.Parse(m.Groups[4].Value):0,dest.EndsWith(" or graveyard"));
    }
}
