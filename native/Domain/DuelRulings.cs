namespace DeckLab.Domain;

// Reviewed against the dated English CR text. Update edition, locator and these summaries together.
public static class DuelRulings
{
    static readonly Dictionary<string,string> Index=new()
    {
        ["701.23b"]="Une recherche par qualité dans une zone cachée peut ne rien trouver.",
        ["701.23d"]="Sans critère de recherche, il faut trouver la quantité demandée si possible.",
        ["701.23e"]="Sans instruction de révélation, le choix reste privé.",
        ["701.24b"]="La carte retenue est mise à part pendant le mélange.",
        ["608.2c"]="Les instructions se suivent dans l’ordre du texte, sous réserve des effets de remplacement.",
        ["113.6m"]="Si le texte fait sortir sa propre carte d’une zone précise, la capacité fonctionne depuis cette zone.",
        ["611.3a"]="Un effet continu s’applique immédiatement aux objets concernés tant que ses conditions sont remplies.",
        ["510.2"]="Les blessures de combat sont infligées simultanément. On vérifie les actions basées sur un état avant de donner la priorité.",
        ["704.5a"]="À 0 PV ou moins, le joueur perd la partie.",
        ["707.5"]="Une créature qui arrive comme une copie a déjà les capacités copiées au moment de son arrivée.",
        ["707.9"]="Les exceptions indiquées par le texte de copie modifient les caractéristiques copiées.",
        ["707.10"]="La copie est mise sur la pile sans être lancée. Elle conserve les choix faits pour le sort original.",
        ["603.12"]="L’action choisie déclenche une capacité distincte. Elle se résout séparément sur la pile.",
        ["702.19b"]="Trample permet d’assigner au joueur les dégâts restants une fois les dégâts létaux assignés aux bloqueurs.",
        ["406.3"]="Les cartes en Exile sont visibles par défaut. Un texte explicite est requis pour les jouer depuis cette zone.",
        ["400.7"]="Un changement de zone crée un nouvel objet. Une ancienne cible ne le suit pas automatiquement.",
        ["603.3b"]="Le joueur actif met ses triggers sur la Stack, puis l’autre joueur place les siens au-dessus. Chacun choisit son ordre.",
        ["603.3d"]="Les cibles se choisissent à la mise sur la Stack. Sans cible légale obligatoire, le trigger est retiré.",
        ["603.4"]="Une condition intervening if doit être vraie au déclenchement et à la résolution.",
        ["608.2a"]="Si cette condition n’est plus vraie, le trigger quitte la Stack sans effet.",
        ["608.2g"]="Le choix de payer se fait à la résolution. Les mana abilities sont alors disponibles.",
        ["614.5"]="Un même replacement effect ne modifie qu’une fois le même événement.",
        ["119.9"]="Un gain positif constitue un événement, quel que soit le nombre de PV gagnés.",
        ["701.6"]="Un spell ou une ability contré quitte la Stack sans se résoudre. Les coûts payés restent payés.",
        ["103.5"]="Après le mulligan, le joueur remet le nombre dû de cartes sous sa Library.",
        ["103.8a"]="En duel ordinaire, le premier joueur saute sa première Draw Step.",
        ["107.4d"]="Le symbole {0} permet de payer sans dépenser de mana. Le sort doit toujours être lancé.",
        ["117.1a"]="Un instant exige la Priority. Un sort ordinaire exige aussi ta Main Phase et une Stack vide.",
        ["117.3a"]="Le joueur actif reçoit la Priority après les actions de début d’étape et la mise sur la Stack des capacités.",
        ["117.3b"]="Après une résolution, le joueur actif reçoit normalement la Priority.",
        ["117.4"]="Après deux passages successifs, on résout le sommet de la Stack ou on change d’étape.",
        ["118.6"]="Une carte sans coût de mana ne se lance pas de façon ordinaire.",
        ["119.4"]="Tu peux payer au plus tes PV actuels. À zéro, les actions basées sur un état s’appliquent.",
        ["121.2"]="Chaque pioche est traitée séparément. Seules les cartes réellement piochées comptent.",
        ["302.6"]="La summoning sickness empêche notamment d’utiliser le symbole Tap d’une créature.",
        ["305.1"]="Jouer un terrain est une action spéciale pendant sa Main Phase, Stack vide.",
        ["504.1"]="La pioche normale précède la mise sur la Stack des capacités de début de pioche.",
        ["510.4"]="L’initiative ou la double initiative peut créer une deuxième étape de blessures.",
        ["601.2c"]="Les cibles sont annoncées au lancement.",
        ["601.2f"]="Le coût total tient compte du coût choisi, des augmentations et des réductions.",
        ["601.2h"]="Toutes les composantes du coût doivent être payées.",
        ["603.3"]="Une capacité déclenchée attend la prochaine attribution de priorité pour aller sur la Stack.",
        ["113.7a"]="Une capacité déjà sur la Stack existe indépendamment de sa source.",
        ["605.3b"]="Une capacité de mana activée se résout immédiatement.",
        ["608.2b"]="Si toutes ses cibles sont devenues illégales, le sort ou la capacité ne se résout pas.",
        ["614.11a"]="Un remplacement doit être traité avant la pioche suivante.",
        ["702.111b"]="Une créature avec la menace doit être bloquée par au moins deux créatures ou rester non bloquée.",
        ["702.124b"]="Les deux partenaires commencent en Command Zone.",
        ["702.124d"]="Chaque partenaire a ses propres lancements et blessures.",
        ["903.6"]="Les commandants commencent en Command Zone, hors du Battlefield.",
        ["903.8"]="Chaque lancement antérieur de ce commandant depuis sa zone ajoute {2}.",
        ["903.9a"]="Après le passage au Graveyard ou en Exile, le propriétaire peut reprendre son commandant dans sa zone.",
        ["903.10a"]="En Commander, 21 blessures de combat du même commandant font perdre la partie."
    };
    public static string Explain(DuelEvent e)
    {
        var text=e.Rule.Split(" · ").Where(Index.ContainsKey).Select(k=>Index[k]);
        var summary=string.Join(" ",text);
        return summary==""?"Aucune interprétation locale vérifiée pour cet événement.":summary;
    }
}
