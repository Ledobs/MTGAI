using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Persistence;

public sealed record DuelAnswer(string Text,Evidence[] Citations,bool Abstained);

public static class DuelAnswers
{
    // Retrieval is read-only. Rendering consumes only this event, never a live match.
    public static DuelAnswer Explain(RulesIndex index,DuelEvent e,string question)
    {
        string q=question.Trim().ToLowerInvariant();
        var facts=e.Facts;
        string mode="Mode extractif local · ";
        DuelAnswer Unknown(string reason)=>new(mode+reason+" "+e.Context,[],true);
        if(facts==null) return Unknown("Instantané absent.");
        bool tactic=q.Contains("tactique") || q.Contains("fait ce choix");
        if(tactic) return e.Tactic.Length==0?Unknown("Motif tactique non consigné."):
            new(mode+"Raison tactique de l’IA · "+e.Tactic,[],false);
        var terms=RulesIndex.Terms(q);
        if(q.Length==0 || terms.Length==0 && !q.Contains("permis") && !q.Contains("légal") &&
            !q.Contains("règle") && !q.Any(char.IsDigit)) return Unknown("Précise la règle ou le coût à vérifier.");
        string id=facts.OracleId,face=facts.Source.Split(" // ")[0],clause=e.Oracle;
        string refs=e.Rule,explanation=e.Detail;
        string who=facts.ActiveHuman?"Toi":"IA";
        var named=facts.Public.Where(o=>o.Name.Length>2 && q.Contains(o.Name,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(o=>o.Name.Length).ToArray();
        if(terms.Any(t=>t is "mana" or "cost" or "tap") && !(facts.Payer=="" && clause.Contains("add {",StringComparison.OrdinalIgnoreCase)))
        {
            if(facts.Payer=="") return Unknown("Sélectionne l’événement de paiement ou de lancement.");
            explanation="Payeur · "+facts.Payer+" · "+e.Detail+
                (facts.Below!=""?" En réponse à "+facts.Below+".":"")+" Chaque joueur dépense son propre mana.";
        }
        else if(named.FirstOrDefault() is {} obj && (obj.Name!=facts.Source || facts.Step==DuelStep.Draw))
        {
            if(named.Count(n=>n.Name==obj.Name)>1) return Unknown("Plusieurs exemplaires publics. Sélectionne l’action de la carte.");
            id=obj.OracleId;face=obj.Name.Split(" // ")[0];clause=obj.Clause;
            explanation=$"{obj.Name} #{obj.Instance} · {(obj.Human?"Toi":"IA")} · {obj.Zone} · {obj.Effect}";
            if(obj.Zone is Graveyard or Exile && obj.Effect!="") refs="400.7 · 611.3a";
            else if(terms.Contains("triggered") || terms.Contains("draw"))
            {
                if(facts.Step!=DuelStep.Draw || !e.Rule.Contains("504.")) return Unknown("Sélectionne le début de la Draw Step pour vérifier la zone à cet instant.");
                refs="504.1 · 504.2 · 603.2 · 113.6";
                explanation+=obj.Zone!=Field?" La source est absente du Battlefield au début de la Draw Step.":
                    obj.Human!=facts.ActiveHuman?" Ce n’est pas la Draw Step de son contrôleur.":
                    " La pioche normale précède les triggers et la Priority. Le choix facultatif se fait à la résolution.";
            }
        }
        else if(clause.Contains("up to X target",StringComparison.OrdinalIgnoreCase))
        {
            explanation+=facts.Announced==0?" Aucune cible annoncée. Les instructions sans cible restent applicables.":
                $" {facts.Legal}/{facts.Announced} cibles encore légales."+(facts.Legal==0?" Aucune résolution, aucun token.":" La résolution continue.");
        }
        if(clause.Contains("cards in your hand drawn this turn") && clause.Contains("pay 4 life") &&
           clause.Contains("choose two",StringComparison.OrdinalIgnoreCase))
            explanation+=" Sur trois cartes admissibles, en garder une, deux ou trois coûte 0, 4 ou 8 PV. Un trigger déjà sur le Stack subsiste si sa source quitte le Battlefield.";
        var hits=index.Retrieve(q,refs,id,face,clause);
        var exact=refs.Split(" · ").Where(x=>x.Length>=3 && char.IsDigit(x[0])).ToArray();
        bool missing=hits.Length==0 || exact.Length==0 || !hits.Any(h=>h.Kind=="CR" && exact.Contains(h.Id)) ||
            (id!="" && clause!="" && !hits.Any(h=>h.Kind=="Oracle" && h.Id==id && clause.Contains(h.Body))) ||
            facts.Edition!=TrainingMatch.RulesEdition;
        string summary=DuelRulings.Explain(e with {Rule=string.Join(" · ",exact.Where(r=>hits.Any(h=>h.Kind=="CR" && h.Id==r)))});
        if(summary.StartsWith("Aucune interprétation")) summary="";
        var decision=e.Key=="Refused"?"Action refusée":e.Key=="Trace"?e.Args.FirstOrDefault()?.ToString():"Événement consigné";
        string next=e.Rule.Contains("704.5a") && e.Rule.Contains("510.2")?"Blessures létales · fin de partie avant la prochaine Priority.":
            facts.Choice!="None"?"Terminer le choix · "+facts.Choice:
            e.Rule.Contains("701.24")?"Après les triggers éventuels, le joueur actif reçoit la Priority.":
            facts.Step==DuelStep.Result?"Manche terminée.":facts.Priority=="aucune"?
            "Attendre la fin de la résolution et les triggers.":"À ta prochaine Priority, répondre ou utiliser N · Pass Priority.";
        var text=mode+(missing?"Sources insuffisantes ou édition différente. Décision non vérifiée.":"Règle appliquée")+
            "\n"+decision+"\n"+explanation+(missing || summary==""?"":"\n"+summary)+
            $"\nActif · {who} · Priority · {facts.Priority} · Stack · {facts.Top}"+
            (facts.Controller==""?"":" · Contrôleur · "+facts.Controller)+
            (facts.Targets==""?"":" · Cibles · "+facts.Targets)+"\n"+next;
        return new(text,hits,missing);
    }
}
