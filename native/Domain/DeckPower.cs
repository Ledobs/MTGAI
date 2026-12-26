using System.Text.RegularExpressions;

namespace DeckLab.Domain;

// Indicative Commander floor, not a determination of intent or competitive play.
// https://magic.wizards.com/en/news/announcements/commander-brackets-beta-update-december-14-2026
public sealed record DeckPower(int? Bracket,string[] Changers,string[] Fast,string[] Pairs,string[] Turns,
    string[] Denial,int Tempo,int Access,int Ramp,int Interaction,int Impact,int Combos)
{
    public int Score=>Tempo+Access+Ramp+Interaction+Impact+Combos;
    static readonly HashSet<string> FastMana=new(StringComparer.OrdinalIgnoreCase)
        {"Ancient Tomb","Chrome Mox","Gaea's Cradle","Gemstone Caverns","Grim Monolith",
         "Lion's Eye Diamond","Mana Vault","Mishra's Workshop","Mox Amber","Mox Diamond","Mox Opal","Serra's Sanctum"};
    static readonly HashSet<string> ChangerList=new(StringComparer.OrdinalIgnoreCase)
    {
        "Aura Shards","Braids, Cabal Minion","Cyclonic Rift","Drannith Magistrate","Farewell",
        "Fierce Guardianship","Force of Will","Glacial Chasm","Grand Arbiter Augustin IV","Humility",
        "Narset, Parter of Veils","Notion Thief","Opposition Agent","Orcish Bowmasters","Teferi's Protection",
        "Tergrid, God of Fright","The Tabernacle at Pendrell Vale","Crop Rotation","Demonic Consultation",
        "Demonic Tutor","Enlightened Tutor","Entomb","Gamble","Gifts Ungiven","Imperial Seal","Intuition",
        "Mystical Tutor","Natural Order","Survival of the Fittest","Tainted Pact","Vampiric Tutor","Worldly Tutor",
        "Bolas's Citadel","Field of the Dead","Griselbrand","Jeska's Will","Mana Drain","Necropotence",
        "Rhystic Study","Seedborn Muse","Smothering Tithe","Sylvan Primordial","The One Ring","Ad Nauseam",
        "Displacer Kitten","Thassa's Oracle","Underworld Breach"
    };
    public static DeckPower Evaluate(DeckStudy r)
    {
        string[] Names(Func<StudyCard,bool> test)=>r.Cards.Where(test).Select(x=>x.Name).Distinct().Order().ToArray();
        var fast=Names(c=>FastMana.Contains(c.Name));
        var gc=Names(c=>FastMana.Contains(c.Name)||ChangerList.Contains(c.Name.Split(" // ")[0]));
        var complete=r.Combos.Where(x=>x.Missing.Length==0).ToArray();
        var pairs=complete.Where(x=>x.Combo.Parts.Sum(p=>p.Quantity)==2 &&
                Regex.IsMatch(x.Combo.Outcome,@"infinite|win the game|lose the game|near-infinite|lock",RegexOptions.IgnoreCase))
            .Select(x=>string.Join(" + ",x.Combo.Parts.Select(p=>p.Name).Order())).Distinct().ToArray();
        var turns=Names(c=>Regex.IsMatch(c.Card?.Text??"",@"\btake(?:s)? (?:an?|two|three|X) extra turns?",RegexOptions.IgnoreCase));
        var denial=Names(c=>Regex.IsMatch(c.Card?.Text??"",
            @"(?:destroy|exile|return) all (?:nonbasic )?lands\b|each player sacrifices all lands|lands (?:don't|do not) untap|destroy all permanents|exile all permanents",RegexOptions.IgnoreCase));
        int? floor=r.Identity==null ? null : gc.Length>6 || fast.Length>3 || denial.Length>0 ? 5 :
            gc.Length>3 || fast.Length>0 || pairs.Length>0 || turns.Length>1 ? 4 : gc.Length>0 ? 3 : 2;
        int Qty(string role)=>r.Roles[role].Where(x=>x.Card?.Land!=true).Sum(x=>x.Qty);
        int tempo=r.Values.Length==0 ? 0 : (int)Math.Round(20d*r.Values.Count(v=>v<=2)/r.Values.Length);
        int access=Math.Min(20,Qty("Draw")+2*Qty("Tutor"));
        int interaction=Math.Min(15,Qty("Remove")+2*Qty("Sweep")+Qty("Protect"));
        return new(floor,gc,fast,pairs,turns,denial,tempo,access,Math.Min(15,Qty("Ramp")),interaction,
            Math.Min(10,gc.Length*2),Math.Min(20,pairs.Length*3+complete.Length));
    }
}
