# Analyser un deck avec Replenish 0.7 sur Windows

## Ranger une liste dans la collection

À l’import, choisir la liste seule, le principal avec ses commandants ou le tout avec réserve et compagnon. Les cartes envisagées restent hors inventaire. Pour un deck déjà importé, ouvrir **Decks → nom du deck → Ajouter à la collection**. Vérifier le décompte avant de confirmer. Le rangement affiché comme « Deck : nom du deck » est lié à l’identifiant du deck. Le journal SQLite enregistre le lot dans une transaction.

Chaque exemplaire ne sert qu’une fois par liste. Les éditions précises sont attribuées en premier. Une ligne sans édition accepte toute impression de même finition. Une finition absente est traitée comme ordinaire. Les exemplaires rangés dans un autre deck ou en conflit sont liés sans déplacement. Les exemplaires disponibles dans un cartable sont déplacés après confirmation. Les manquants deviennent de nouveaux exemplaires. Une ligne ordinaire sans impression connue conserve les champs fournis. Une finition spéciale non vérifiable nécessite une correction ou une mise à jour du catalogue.

## Ouvrir une liste

1. Ouvre **Decks** puis un deck physique ou une liste enregistrée et choisis **Analyser**. Pour un fichier, ouvre **Importer → Ouvrir .txt**. Tu peux analyser la prévisualisation avant d’enregistrer la liste.
2. Si l’export ne désigne aucun commandant, touche la ligne du commandant dans l’aperçu d’import pour l’inclure au futur enregistrement. Dans l’analyse, le bouton **Commandant** modifie uniquement la simulation. Une deuxième sélection du même nom retire ce commandant.
3. Lance **Actualiser les données** pour renouveler les sources de l’analyse. Le premier chargement nécessite environ 62 Mo de données publiques si elles sont absentes du PC. Le cache des impressions et des prix se met à jour séparément. La lecture des archives peut prendre une minute au premier accès de chaque session. Les dates en bas du rapport sont celles des fichiers locaux.

## Lire le rapport

- **Diagnostic** présente le nombre de cartes, les terrains, le coût moyen hors terrains, les combos complets, les rôles en main initiale et les cartes signalées Game Changer. Le choix de format pilote les contrôles de quantité, doublons, légalités et identité couleur Commander. Le rapport ne certifie ni le bracket, ni l’éligibilité de la paire de commandants, ni les limites spéciales propres à certaines cartes. La réserve et le compagnon sont comptés séparément du deck et pris en compte dans les contrôles de construit classique.
- **Mana et tirages** inclut la zone de commandement dans la courbe. La simulation exclut cette zone, la réserve, le compagnon et les cartes envisagées. Les symboles hybrides comptent en fractions. Les sources sont les cartes qui peuvent produire la couleur selon Oracle. Une source conditionnelle peut être indisponible au tour voulu. Déplier une couleur affiche les noms. Le modèle compte le recto pour les terrains modaux. Le graphique regroupe les coûts à partir de sept.
- La simulation calcule la distribution hypergéométrique exacte en remplaçant entre zéro et trois sorts par des terrains ou inversement. La taille de la bibliothèque reste fixe. Le nombre de cartes vues vaut sept plus les pioches prévues. Le modèle ignore les mulligans, les recherches, les effets de pioche et les conditions d’arrivée en jeu.
- **Rôles et synergies** recherche des motifs dans le texte Oracle anglais. Chaque nombre se déplie. Un sort peut remplir plusieurs rôles. Les associations de rôles restent des hypothèses qui demandent une lecture des cartes.
- **Combos** compare les noms et quantités avec les variantes de [Commander Spellbook](https://commanderspellbook.com/about/). Il faut au moins une pièce nommée déjà présente et au plus deux noms manquants. Les recettes qui demandent un effet générique sont isolées dans **Effets à vérifier**. Leur compatibilité exacte reste à confirmer. **Voir les étapes** indique les zones et la description source en anglais. Un combo complet requiert encore ses conditions de déclenchement. La recherche s’applique avec Entrée. Le filtre de stock concerne les pièces manquantes.
- **Optimiser** parcourt les noms Oracle indexés par Scryfall, hors cartes numériques, jetons et traitements redondants. Sélectionner la carte à remplacer. Le moteur filtre la légalité, les couleurs, les noms déjà joués et la distinction terrain ou sort. Il favorise les recettes complétées après retrait, les fonctions communes, la complémentarité avec le commandant et la courbe. Le second choix partage un rôle ou une pièce de combo avec le premier et coûte strictement moins cher. Il peut coûter plus cher que la carte remplacée. Vérifier l’effet Oracle et les combos perdus. Un exemplaire déjà possédé vaut zéro à l’achat, même s’il est dans un autre deck. Une cote absente reste inconnue. Le minimum parmi les impressions cotées utilise le taux du catalogue, hors port.

## Interpréter la puissance

Le diagnostic présente les six composantes plafonnées du score local sur 100. Une partie des points est liée à la quantité de recettes et à des motifs de texte. Le score peut donc rester stable quand une catégorie a déjà atteint son maximum. Il ne mesure pas une probabilité de victoire.

Le bracket suit une interprétation de la [grille bêta du 14 décembre 2026](https://magic.wizards.com/en/news/announcements/commander-brackets-beta-update-december-14-2026). La liste de Game Changers et la catégorie de mana rapide sont versionnées dans DeckPower.cs. Une mise à jour des données Oracle ne révise pas ces règles. Le moteur utilise 2 comme base, réserve le 1 au choix thématique de la table et signale les facteurs qui suggèrent 3 à 5. Il recherche dans les recettes à deux cartes les résultats infinis, les victoires, les défaites et les blocages. Les détections de déni de terrains et de tours supplémentaires sont indicatives. Confirmer les intentions et le rythme avec le groupe.
- **Collection et pistes** rapproche les noms toutes éditions confondues. Le total en dollars canadiens ne porte que sur les impressions et finitions cotées. Le volume possédé inclut les exemplaires partagés. Les suggestions privilégient le stock puis le nombre de combos complétés. **Essayer** remplace un exemplaire en bibliothèque sans modifier le deck. Une suggestion sans impression choisie reste sans prix. **Rétablir la liste** annule l’essai. Quitter l’analyse oublie les changements.

## Résultats de partie

**Résultats** utilise les manches terminées dans le compteur de vie du PC. Le calcul distingue les départs en premier et les autres départs, et regroupe les adversaires par nom de deck. Un duel nul compte dans le dénominateur. Une partie multijoueur peut apparaître dans plusieurs confrontations. Aucune statistique du compte Mythic Tools n’est importée.

## Vérification avec Dina

Avec Dina seule en zone de commandement, les trois exports ont donné 81/100 et le bracket 4. Sur la page Mythic Tools consultée, la puissance affichée était de 59 et le bracket de 4. Les deux barèmes sont indépendants. Les 330 recettes à deux noms manquants et les 318 recettes à effets génériques de Replenish ne définissent pas la même catégorie que les 646 pistes affichées sur le site. Pour retrouver le scénario sur une liste enregistrée avec plusieurs commandants, utiliser la simulation avec le premier commandant si Dina est la première carte. La liste enregistrée reste intacte.

Les trois exports locaux du 25 décembre 2026 contiennent 100 cartes principales, dont Dina, Essence Brewer, et 8 cartes de réserve. La page Mythic Tools consultée indiquait 6 cartes de réserve et 7 pistes. Les fichiers font foi pour les essais locaux. Les impressions réversibles telles que Overgrown Tomb ECL 350 sont rapprochées de leur nom simple.

Avec Dina en zone de commandement, le résultat attendu sur les données testées est une bibliothèque de 99 cartes, 35 terrains, une valeur totale de mana de 178 et une moyenne de 2,74 hors terrains. Il y a 27 sources noires et 24 vertes. Le corpus utilisé retrouve 18 combos complets et 59 à une pièce près. Ces nombres peuvent évoluer avec [les données Scryfall](https://api.scryfall.com/bulk-data/oracle-cards) et [l’export public de Commander Spellbook](https://json.commanderspellbook.com/variants.json.gz).

Pour ouvrir un export sur le PC avec une commandante précisée, sans sauvegarder la liste automatiquement, utiliser depuis le dossier de l’exécutable une commande de la forme suivante.

```powershell
.\DeckLab.App.exe --analyse "C:\chemin\liste.txt" "Dina, Essence Brewer"
.\DeckLab.App.exe --deck "Dina-blood-massacre" "Dina, Essence Brewer"
```

La deuxième commande ouvre une liste déjà enregistrée avec un seul de ses commandants pour la simulation. Le test de référence remplace Brawn par Scurry Oak (23 combos) ou Flourishing Defenses (22 combos). Le barème reste à 81, car la composante combos est déjà plafonnée à 20 points. Les deux options changent le plan de jeu en retirant la source de piétinement.

## Reproduire la validation

Depuis `native`, exécuter `dotnet test Tests --no-restore`. Pour activer en plus le scénario de comparaison des trois exports, définir `REPLENISH_FIXTURES` vers un dossier de test contenant uniquement leurs trois fichiers texte, le cache Oracle nommé `oracle.gz`, l’export Spellbook nommé `variants.gz` et une copie du catalogue `scryfall.sqlite`. Aucun fichier personnel n’est intégré au dépôt. La génération cible uniquement Windows pour cette version.

```powershell
dotnet publish App -f net11.0-windows10.0.19041.0 -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=false
```
