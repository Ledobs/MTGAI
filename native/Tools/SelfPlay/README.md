# Autojeu local — Windows 0.24.0

## Résultats du lot 71207

Le tirage utilise les 102 listes Moxfield de l’archive embarquée, avec 81 listes pour l’entraînement et 21 autres pour le contrôle. Les identifiants servent à la séparation et à la reproduction des parties. Le classement repose sur les propriétés du jeu.

| Mesure | Résultat |
|---|---:|
| Parties d’entraînement lancées | 512 |
| Parties décisives | 369 |
| Arrêts à la limite de tours | 143 |
| Comparaisons de coups dans les parties décisives | 7 739 |
| Résolutions du sommet de la pile dans ces parties | 6 506 |
| Victoires aux PV | 321 |
| Victoires aux blessures de commandant | 48 |

Les 64 confrontations de contrôle ont été jouées deux fois chacune avec les mêmes listes, le même joueur de départ et les mêmes mélanges initiaux. Seules les politiques ont changé de camp. Sur 33 paires terminées, le classement entraîné obtient 33 victoires et 33 défaites face au classement à coefficients nuls. Les 31 autres paires ont dépassé la limite. Le score appris a changé deux décisions par rapport au classement de référence dans les 128 simulations. Ce résultat ne montre aucun gain de force de jeu.

Un second ajustement par régression logistique estime la part des victoires obtenues aux blessures de commandant, selon les caractéristiques prises en charge de la liste. Aucune partie de contrôle conclue par cette voie n’a permis de vérifier les prédictions positives. Le programme utilise cette hypothèse pour départager des actions et donne aussi un bonus aux synergies déjà visibles. Ces deux ajustements supplémentaires et Qwen ne faisaient pas partie de la comparaison des coefficients.

## Méthode et limites

Les deux sièges utilisent la même politique pour choisir terrains, sorts, cibles proposées et groupes d’attaquants. La politique échantillonne des coups pendant l’entraînement. Après une victoire, la méthode REINFORCE met à jour les coefficients selon la différence des gradients des deux camps et le résultat final. Les parties interrompues ne donnent aucune récompense. Un plafond de 110 tours ou 1 800 actions du pilote évite de considérer une simulation interminable comme une victoire.

Les 19 caractéristiques incluent les couleurs nécessaires en main, la présence de capacités déclenchées, les moyens de les déclencher, la pression sur les PV et les attaques décisives. Les effets non interprétés restent exclus du jeu automatique. Les deux sièges utilisent des procédures différentes pour certains choix secondaires, notamment les activations et les recherches. Les decks dont la victoire repose sur des combos non couverts sont donc sous-représentés. Les parties personnelles et les poids du modèle de langue ne sont pas modifiés.

## Reproduire le lot

Depuis `native`, avec le SDK .NET 11, définir `REPLENISH_FIXTURES` sur le dossier de données Oracle. Le lot initial utilise la copie locale du 25 décembre 2026. L’archive embarquée est identifiée par la révision conservée dans le rapport.

```powershell
$run = Join-Path $env:TEMP 'replenish-training.json'
$routes = Join-Path $env:TEMP 'replenish-victory.json'
dotnet run -c Release --project Tools/SelfPlay -- 71207 512 64 $run
dotnet run -c Release --project Tools/SelfPlay -- fit $run $routes
```

Le premier fichier contient les graines, les listes, les coefficients et les résultats par partie. Le second contient le modèle des conditions de victoire. Les coefficients retenus se trouvent dans `Domain/DuelPolicy.cs` et `Domain/VictoryModel.cs`. Lancer une simulation ne remplace pas les paramètres de l’application installée.
