# Autojeu local · Windows 0.26.0

## Diversification des conditions de victoire

La stratégie locale repart des poids de la version 0.25. Cinq variables mesurent la progression vers un objectif, la possibilité d’atteindre un seuil, le démarrage d’une chaîne, la fermeture d’une boucle et la possibilité de répéter un effet. Les estimations utilisent les plans d’effets interprétés et les ressources visibles du camp qui joue. Seul le moteur de règles attribue la victoire. Les poids de Qwen restent inchangés.

Sur les 102 listes Moxfield admissibles de l’archive, la même partition réserve 21 listes pour le test. Le lot d’entraînement conserve 44 des 81 autres listes après exclusion des conditions de victoire reconnues qui comparent une valeur à la taille de la bibliothèque. Les duels alternent avec des exercices sur 16 listes synthétiques. La sélection repose sur les effets, sans filtre sur les noms de cartes.

| Résultat de l’entraînement | Moxfield | Exercices |
|---|---:|---:|
| Duels lancés | 448 | 448 |
| Victoires par perte de PV | 325 | 280 |
| Blessures de commandant | 18 | 0 |
| Seuil de PV du contrôleur | 0 | 26 |
| Seuil de créatures | 0 | 42 |
| Seuil de PV adverses | 0 | 100 |
| Limite de tours atteinte | 105 | 0 |

Les 791 parties décisives comptabilisent 20 806 décisions, 31 193 étapes de pioche et 26 633 résolutions. Les 168 victoires par seuil viennent toutes des exercices. Ces résultats ne démontrent pas une exploitation de ces objectifs sur les listes réelles.

Sur 80 confrontations de test, chaque paire rejoue les mêmes listes et le même mélange en échangeant les stratégies. Les deux utilisent le moteur actuel. Douze paires inachevées sont exclues. Le nouveau classement obtient 68 victoires et 68 défaites face aux poids de la version 0.25. Aucune paire n’a changé de vainqueur ou de nombre d’actions. Le compteur des décisions impliquant une synergie signale 3 108 choix dans les exercices, aucun dans le lot Moxfield d’entraînement et 42 dans le lot de test. Ce compteur dépend des effets reconnus et des coups disponibles. Le bénéfice en jeu reste à démontrer.

Pour reproduire ce lot depuis `native` avec les sources Oracle locales indiquées par `REPLENISH_FIXTURES`, exécuter

```powershell
dotnet run -c Release --project Tools/SelfPlay -- 71207 896 80 policy26.json 73110 diverse
```

## Historique de la version 0.25.0

## Ce que les parties ont appris au modèle

Le classement de la version 0.24 sert de point de départ. Sept variables supplémentaires décrivent la longueur des chaînes de déclenchements, leur effet sur la victoire ou les PV adverses, les boucles de perte de vie, les liens en main, les paires qui exploitent la taille de la bibliothèque, les objectifs déjà atteints et les déclenchements entrants. La stratégie explore au plus cinq transitions et 96 visites par candidat. Une prévision peut être déjouée par une réponse. Le moteur résout chaque objet de la pile et vérifie lui-même la condition de victoire.

L’archive Moxfield embarquée contient 102 listes admissibles. Le seed 71207 en réserve 21 à l’évaluation. Les 81 autres participent au premier lot. Le deuxième lot utilise 16 listes artificielles de 60 cartes avec des coûts, forces et effets recombinés. Il entraîne seulement les sept nouvelles variables. Ces scénarios multiplient les occasions d’observer des enchaînements de pioche, d’arrivée en jeu, de gain et de perte de vie.

| Mesure | Moxfield | Exercices synthétiques |
|---|---:|---:|
| Parties lancées | 768 | 320 |
| Parties décisives | 688 | 320 |
| Plafond de 110 tours atteint | 80 | 0 |
| Choix entre plusieurs actions dans les parties décisives | 14 201 | 6 976 |
| Résolutions de pile dans les parties décisives | 11 463 | 16 580 |
| Décisions offrant au moins une connexion entre effets, toutes parties | 242 | 1 951 |

Sur Moxfield, 358 victoires sont dues aux PV, 59 aux blessures de commandant et 271 à une condition de victoire explicite. Ces 271 victoires sont réparties sur 35 listes et reposent toutes sur Thassa’s Oracle. Les journaux identifient la condition finale et ne prouvent pas l’usage d’une même séquence pour chaque victoire. Les deux sièges ont obtenu respectivement 118 et 153 de ces victoires. Ils utilisent désormais le même choix de défausse et la même évaluation des recherches dans leur propre bibliothèque. Des différences subsistent pour certaines activations, réponses défensives et décisions facultatives.

## Évaluation sur les listes réservées

Chaque confrontation est jouée deux fois avec les mêmes decks, le même joueur de départ et les mêmes mélanges initiaux. Les coefficients changent de siège. Les deux stratégies partagent le moteur, la planification des combos et les priorités tactiques actuelles. Cette mesure isole le changement de coefficients.

Sur 80 paires, 69 ont abouti dans les deux sens et 11 ont atteint la limite. Le nouveau classement obtient 69 victoires et 69 défaites. Cinq paires ont des nombres d’actions différents et aucune ne change de vainqueur. Ces données ne démontrent aucun gain de force de jeu. Seules 37 décisions parmi les 160 parties de contrôle offraient une connexion entre effets selon les variables suivies.

## Limites et reproduction

Les règles identifient des actions et les contraintes de paiement. Des priorités tactiques favorisent les victoires immédiates et la recherche de pièces complémentaires. Le score appris par REINFORCE s’ajoute à ces priorités. Seules les victoires et défaites terminales donnent un signal d’apprentissage. Les plafonds de 110 tours ou 1 800 actions n’en donnent aucun. Les noms des cartes et les identifiants des listes ne sont pas des variables du classement. Les poids de Qwen et le modèle de part des blessures de commandant restent inchangés. Qwen n’intervient pas dans ces simulations.

Un contrôle a révélé un conflit entre une source de mana et un coût de sacrifice. Le moteur vérifie maintenant le paiement avec la créature réservée avant de proposer le coup. Seul le lot retenu est compté ici. Le scénario du tour 27 fait partie des tests de régression. Les programmes inconnus restent hors du jeu automatique. Les cartes non prises en charge et les décisions absentes du générateur peuvent changer le résultat d’une vraie partie.

Depuis `native`, définir `REPLENISH_FIXTURES` sur le dossier de données Oracle. Les deux commandes utilisent la même séparation des listes avec des seeds de parties distincts.

```powershell
$base = Join-Path $env:TEMP 'replenish-moxfield.json'
$focus = Join-Path $env:TEMP 'replenish-focus.json'
dotnet run -c Release --project Tools/SelfPlay -- 71207 768 0 $base 72128
dotnet run -c Release --project Tools/SelfPlay -- 71207 320 80 $focus 72299 $base
```

Les rapports locaux contiennent les seeds, identifiants, résultats individuels et coefficients. Le fichier complémentaire `.train.json` conserve les poids avant les confrontations de contrôle. Les coefficients intégrés sont dans `Domain/DuelPolicy.cs`. Un nouvel entraînement ne modifie pas automatiquement la version installée.
