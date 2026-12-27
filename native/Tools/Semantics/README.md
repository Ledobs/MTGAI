# IA locale pour les duels

## Lecture du texte, choix stratégique et arbitrage

* **MTG Roles 1** lit le texte anglais d’une capacité. Le réseau attribue un rôle à chaque mot d’un fragment selon ses deux voisins de chaque côté. Il a 64 unités cachées et un lexique fermé. Un validateur vérifie les rôles, les quantités, les participants et les conditions. Il construit un plan typé que le moteur utilise pour les deux camps. Le score affiché est le minimum des scores de classification, sans garantie de conformité aux règles.
* **Ressources** utilise un second réseau de même architecture. Il distingue les quantités, la dévotion, les zones, le nom choisi, les objets révélés et les comparaisons. Le programme vérifie ensuite les liens entre les rôles et refuse les variables sans valeur ou les destinations manquantes. Le même plan peut servir à un sort ou à une capacité activée. Le domaine du réseau reste limité aux concepts annotés.
* **Autojeu** classe des actions à partir des effets compilés et des informations visibles du siège. Le [rapport](../SelfPlay/README.md) décrit les données et les résultats.
* **Qwen2.5 1.5B Instruct Q4_K_M** est un modèle préentraîné. Le programme lui fournit une position et des coups candidats. La grammaire de sortie contraint sa réponse à un objet JSON contenant uniquement un identifiant de coup. Le moteur vérifie le format et compare le coup aux actions disponibles. Un délai de 15 secondes, une annulation ou une réponse invalide déclenchent le relais local. Après trois relais, le modèle est suspendu pour la manche. Le champ d’explication du studio est séparé et ne peut pas modifier le plan. Il peut contenir des erreurs. Qwen n’a reçu aucun ajustement de ses poids sur des parties de Magic.
* **Le moteur de règles** conserve la priorité, les coûts, les cibles et la résolution. Les capacités encore hors du domaine appris passent par les composants historiques ou restent inconnues. Qwen peut choisir entre des groupes d’attaquants et conserver des bloqueurs. Le mulligan, les blocages, les attaques taxées ou impliquant des planeswalkers et plusieurs choix spécialisés restent automatiques. Une partie terminée ne garantit pas la simulation intégrale des deux listes.

## Entraîner et vérifier

Depuis le dossier `native`, avec Python 3.12 et NumPy 2.2.4, lancer `python Tools/Semantics/train.py`. Le script a une graine fixe et accepte un chemin de sortie facultatif. Les poids sont intégrés à l’assemblage du domaine. Le corpus synthétique contient 1 392 fragments annotés et 1 902 fenêtres distinctes. L’entraînement n’utilise ni collection personnelle ni liste de decks. Les tests séparés dans `SemanticTests.cs` vérifient des recombinaisons, des refus et la résolution en partie. L’exactitude sur les exemples d’entraînement ne mesure pas la généralisation.

Pour le réseau de ressources, lancer `python Tools/Semantics/train.py --resources`. Les 529 fragments annotés de `resources.py` donnent 723 contextes distincts. Les tests de `ComboTests.cs` recombinent les formulations, les couleurs et les destinations sur des cartes fictives. Une erreur de lecture peut produire un plan valide sur le plan technique et incorrect en jeu. Le modèle de langue ne peut ni inventer un plan ni modifier les règles pendant un duel.

Pour ajouter une mécanique, définir son événement, ses paramètres, ses conditions de validité et son effet sur l’état. Ajouter des exemples contrastés au corpus et réserver des formulations indépendantes aux tests. Évaluer les deux sens du changement sur le catalogue Oracle, en particulier les cartes devenues inconnues et les interprétations trop permissives.

## Tester le modèle de jeu

Le script `Install-Opponent.ps1` vérifie les empreintes du [modèle Qwen](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF) et de [llama.cpp](https://github.com/ggml-org/llama.cpp/releases/tag/b13735). Les fichiers sont placés dans `%LOCALAPPDATA%\ReplenishAI`. Le serveur démarre à la demande, écoute sur la boucle locale avec une clé temporaire et s’arrête à la fermeture de l’application. Le tirage de listes publiques est indépendant de ce serveur.

Avec `REPLENISH_FIXTURES` pointant sur les données Oracle locales et `REPLENISH_LLM_TEST=1`, lancer `dotnet test Tests --filter FullyQualifiedName~OpponentTests`. Le test avec modèle vérifie les décisions d’ouverture de trois listes archivées. Le scénario Windows `REPLENISH_DUEL_TEST=random-ai` rejoue un duel avec une graine fixe et la liste de test Dina. Les journaux de test restent locaux. Ils ne servent pas à réentraîner automatiquement le modèle.
