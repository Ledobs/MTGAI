namespace DeckLab.Domain;

// Reviewed against the dated English CR text. Update edition, locator and these summaries together.
public static class DuelRulings
{
    static readonly Dictionary<string,string> Index=new()
    {
        ["103.5"]="Après le mulligan, le joueur remet le nombre dû de cartes sous sa bibliothèque.",
        ["103.8a"]="En duel ordinaire, le premier joueur saute sa première étape de pioche.",
        ["107.4d"]="Le symbole {0} permet de payer sans dépenser de mana. Le sort doit toujours être lancé.",
        ["117.1a"]="Un éphémère exige la priorité. Un sort ordinaire exige aussi ta phase principale et une pile vide.",
        ["117.3a"]="Le joueur actif reçoit la priorité après les actions de début d’étape et la mise en pile des capacités.",
        ["117.3b"]="Après une résolution, le joueur actif reçoit normalement la priorité.",
        ["117.4"]="Après deux passages successifs, on résout le sommet de la pile ou on change d’étape.",
        ["118.6"]="Une carte sans coût de mana ne se lance pas de façon ordinaire.",
        ["119.4"]="Tu peux payer au plus tes PV actuels. À zéro, les actions basées sur un état s’appliquent.",
        ["121.2"]="Chaque pioche est traitée séparément. Seules les cartes réellement piochées comptent.",
        ["302.6"]="Le mal d’invocation empêche notamment d’utiliser le symbole d’engagement d’une créature.",
        ["305.1"]="Jouer un terrain est une action spéciale pendant sa phase principale, pile vide.",
        ["504.1"]="La pioche normale précède la mise en pile des capacités de début de pioche.",
        ["510.4"]="L’initiative ou la double initiative peut créer une deuxième étape de blessures.",
        ["601.2c"]="Les cibles sont annoncées au lancement.",
        ["601.2f"]="Le coût total tient compte du coût choisi, des augmentations et des réductions.",
        ["601.2h"]="Toutes les composantes du coût doivent être payées.",
        ["603.3"]="Une capacité déclenchée attend la prochaine attribution de priorité pour aller en pile.",
        ["113.7a"]="Une capacité déjà en pile existe indépendamment de sa source.",
        ["605.3b"]="Une capacité de mana activée se résout immédiatement.",
        ["608.2b"]="Si toutes ses cibles sont devenues illégales, le sort ou la capacité ne se résout pas.",
        ["614.11a"]="Un remplacement doit être traité avant la pioche suivante.",
        ["702.111b"]="Une créature avec la menace doit être bloquée par au moins deux créatures ou rester non bloquée.",
        ["702.124b"]="Les deux partenaires commencent en zone de commandement.",
        ["702.124d"]="Chaque partenaire a ses propres lancements et blessures.",
        ["903.6"]="Les commandants commencent en zone de commandement, hors du champ de bataille.",
        ["903.8"]="Chaque lancement antérieur de ce commandant depuis sa zone ajoute {2}.",
        ["903.9a"]="Après le passage au cimetière ou en exil, le propriétaire peut reprendre son commandant dans sa zone.",
        ["903.10a"]="En Commander, 21 blessures de combat du même commandant font perdre la partie."
    };
    public static string Explain(DuelEvent e)
    {
        var text=e.Rule.Split(" · ").Where(Index.ContainsKey).Select(k=>Index[k]);
        var summary=string.Join(" ",text);
        return summary==""?"Aucune interprétation locale vérifiée pour cet événement.":summary;
    }
}
