# Replenish · Windows 0.26.0 et Android 0.5.1

Replenish permet de tester ses decks Magic: The Gathering sur Windows contre une IA locale, de gérer sa collection, de classer ses cartes dans des cartables et de suivre leur valeur en dollars canadiens. Le scanner Android complète la gestion de collection.

En duel, le moteur de règles gère la priorité, la pile, les coûts et les choix pour les effets pris en charge. La stratégie entraînée par autojeu classe les coups possibles. Qwen peut choisir parmi ces coups sur le PC. Les adversaires incluent des listes Moxfield tirées au hasard. La couverture des cartes reste partielle.

Le projet actif se trouve dans [native](native/DeckLab.slnx). Pour construire la version Windows avec le SDK .NET 11 et la charge de travail MAUI Windows, exécute ces commandes PowerShell à la racine du dépôt.

```powershell
pwsh -NoProfile -File .\native\DeckLab.ps1 test
pwsh -NoProfile -File .\native\DeckLab.ps1 windows
```

## Défier l’IA sur PC

En Commander, **Moxfield · adversaire aléatoire** tire une liste compatible dans les résultats directs autorisés ou les archives publiques. L’aperçu identifie la provenance et le nombre de clauses interprétées. Le **seed** reproduit le tirage si le groupe de listes reste identique. Laisse ce champ vide pour un nouveau tirage. Pour retrouver les mains de départ, conserve les mêmes listes, le même ordre de cartes et le même seed. Le joueur qui commence se règle séparément et les décisions peuvent varier.

**Autojeu · stratégie locale** est le choix par défaut. Les deux camps utilisent le même classement des coups pendant les simulations. Les poids issus des parties sont intégrés à la version Windows. Le [bilan de l’entraînement](native/Tools/SelfPlay/README.md) présente les résultats et les limites. **Tactique classique** conserve les choix du moteur sans ce modèle.

**Autojeu + Qwen local** permet au modèle de langue de comparer jusqu’à huit coups candidats, avec la possibilité supplémentaire de passer la priorité en réponse à un objet adverse. Il reçoit sa main et une vue publique du duel qui distingue sorts et capacités sur la pile. Le moteur vérifie le choix et gère les coûts, les cibles et la résolution. Le bouton de relais permet de jouer immédiatement avec la stratégie locale. Le relais se fait automatiquement après 25 secondes au maximum.

Pour préparer un enchaînement, la stratégie relie les effets aux événements qu’ils peuvent déclencher. Elle peut chercher une pièce manquante pendant une recherche autorisée et répondre à sa propre capacité de victoire avec un sort ou une activation. Une victoire dépend toujours de la résolution effective. Chaque liste reste tributaire de la couverture de ses cartes et de ses interactions.

Le duel marque notamment un arrêt à l’entretien, à la pioche et en fin de tour. **Arrêts** permet d’ajuster ces pauses. À la pioche, le bandeau montre la variation de la main du joueur actif et la taille de l’autre main au moment de la pioche. Au nettoyage, seul le joueur actif défausse son excédent. Un effet de carte peut faire piocher ou défausser en dehors de ces étapes.

**Journal IA** indique le seed et le chemin du fichier local dans `%LOCALAPPDATA%\Replenish\Duels`. Chaque série y conserve l’adversaire, le joueur actif, les tailles des mains et bibliothèques (toi puis IA), les pioches normales et celles dues aux effets. Les cartes jouées publiquement peuvent apparaître. Le journal ne contient ni la liste des cartes cachées ni les requêtes à Qwen.

Pour installer le modèle sur un autre PC Windows x64, lance `pwsh -File .\native\Tools\Semantics\Install-Opponent.ps1`. Le téléchargement initial fait environ 1,14 Go. Le [guide des modèles](native/Tools/Semantics/README.md) décrit l’entraînement, les limites et les tests.

Ouvre **Tester le deck → Défier l’IA** avec une liste complète. Replenish utilise les données Oracle de Scryfall et deux copies de jeu temporaires. Les choix de réserve et les résultats restent dans le duel. Ta collection et tes listes enregistrées restent intactes.

* **Commander** se joue ici à deux avec 100 cartes, un ou deux commandants et 40 PV. Le profil historique à 20 PV est une variante maison. **Construit** accepte au moins 60 cartes principales sans commandant. Vérifie les avertissements de format et la couverture Oracle des deux listes avant de commencer.
* En duel, le joueur qui commence saute sa première Draw Step. Le premier mulligan compte. Les cartes remises sous la Library au mulligan ne déclenchent aucun Discard. Les deux côtés appliquent les mêmes règles. Voir les [règles générales de Magic](https://magic.wizards.com/en/rules), sections 103, 504 et 514.
* Choisis une manche ou deux manches gagnantes et décide qui commence, ou laisse le hasard choisir. Entre les manches en construit, **Réserve** permet d’échanger une carte à la fois.
* Garde ta main ou prends un mulligan. Clique sur les cartes à remettre sous la bibliothèque si le plateau le demande. Joue tes terrains et tes sorts par clic ou glisser. Laisse tes sources de mana dégagées pour le paiement automatique.
* Le bouton orange ou **N** fait avancer la partie. Sélectionne les attaquants avant de confirmer. En défense, clique sur l’attaquant adverse puis sur ton bloqueur. Les paires sont numérotées. Le clic droit sur **Dina, Essence Brewer** permet de choisir la créature sacrifiée puis celle qui reçoit les marqueurs.
* **Arrêts** règle les fenêtres de Priority. Clique sur **Stack** pour consulter les spells, les abilities et leurs cibles. Plusieurs créatures peuvent bloquer le même attaquant.
* **Annuler** (Ctrl+Z) et **Rétablir** (Ctrl+Y) restaurent les deux plateaux. Pour remonter plus loin, utilise **Reprendre avant cette décision** dans **Journal IA** ou le clic droit sur une carte jouée. Une reprise après validation en simulation stricte exige de passer en entraînement.
* Dans **Journal IA → Pourquoi cette action ?**, consulte les coûts, les clauses Oracle et les références disponibles. Le panneau répond localement aux questions sur la permission, le paiement et la tactique selon les informations consignées.

### Interpréter une carte

Dans **Défier l’IA** ou le **Journal IA**, clique sur **Interpréter une carte**. Sélectionne son type et colle le texte Oracle anglais, une capacité par ligne. Pour les références à son propre nom, utilise « Prototype » ou le libellé Oracle « this creature ». Tu peux aussi garder l’exemple affiché.

Clique sur **Interpréter**, puis sur **Essayer sur la Stack**. Le duel d’essai commence à la First Main Phase avec un coût de {0}, une créature 2/2 si applicable, trois Forest et un Bear de chaque côté. Il utilise sa propre main et son propre journal. **Retour au texte Oracle** termine cet essai sans modifier la partie en cours.

Dans l’exemple, passe la Priority pour résoudre la créature, puis son trigger. Tu dois voir deux Wolf tokens et deux triggers. Chaque résolution fait gagner 2 PV. Le total passe de 20 à 22 puis à 24. Pour tester une autre combinaison, change le type de token, sa force ou la quantité de vie.

Le [compilateur local](native/Domain/TrainingOracle.cs) décompose les clauses en [événements et conditions](native/Domain/OracleGrammar.cs), [effets](native/Domain/OracleEffects.cs), cibles et coûts. Le [moteur de duel](native/Domain/TrainingInterpreter.cs) utilise ces instructions pour les deux joueurs. Il réévalue les conditions et la validité des cibles à la résolution. L’IA estime aussi les triggers que ses actions peuvent provoquer. Aucun modèle distant ni clé API ne sont nécessaires.

La grammaire couvre une partie du vocabulaire Oracle. Un programme générique peut combiner jusqu’à douze effets avec une seule cible explicite. Certains mécanismes complexes gardent un traitement spécialisé. Les lignes inconnues sont signalées et empêchent l’essai automatique. Un spell dont une partie est inconnue ne joue pas automatiquement le début de son texte. La couverture indique ce que le moteur reconnaît, sans certifier toutes les interactions possibles.

Les [tests de l’interpréteur](native/Tests/InterpreterTests.cs) utilisent des textes indépendants du catalogue. Les tests de catalogue et de replay exploitent aussi les données locales quand la variable `REPLENISH_FIXTURES` pointe vers le dossier contenant `oracle.gz` et la liste Moxfield de test.

### Duels Windows 0.22.0

Dans **Face à l’IA**, une liste de 100 cartes sans commandant déclaré propose les commandants individuels compatibles avec les couleurs de la liste. Choisir une carte réserve sa place en Command Zone uniquement pour la partie. On peut aussi conserver les 100 cartes en construit. Les listes locales de l’IA bénéficient du même choix. Le deck enregistré, ses impressions et la réserve restent inchangés.

En entraînement, les listes hors format sont acceptées à partir de sept cartes principales, avec au plus deux commandants déclarés. Il faut les données Oracle des cartes du duel. Le mode **Test assisté** permet de compléter les effets signalés à la main. Pendant un entraînement, on peut également passer en mode assisté et rejouer l’action en un clic. La simulation stricte garde ses contrôles de format. La couverture Oracle indique les clauses reconnues et ne garantit ni le jeu optimal ni le traitement de toutes les interactions.

Les duels de contrôle utilisent le seed 52080, 40 PV et le joueur en premier. L’adversaire est la liste intégrée [Superior Spiderman](https://moxfield.com/decks/Mt8wIwcy0kie4A1o6pQHog). Le pilote Windows joue les cartes prises en charge et utilise les commandes du duel, sans modifier les bibliothèques ni la main adverse. Les modes d’essai restent isolés des parties enregistrées.

| Duel | Vérifications |
| --- | --- |
| Dina, Essence Brewer | Fierce Guardianship contre Cauldron of Essence. Superior copie Bloodghast, puis une capacité distincte exile la carte. Hapatra ramène la copie à 3/3. Vampiric Tutor place Blood Artist au-dessus de la bibliothèque et Ayara le pioche. |
| Shiko and Narset, Unified | Boros Signet et Skycloud Expanse paient le commandant. Au deuxième sort, Azorius Signet déclenche Third Path Iconoclast et Flurry. Le Soldier arrive et le joueur pioche avant la résolution du sort. Le bilan indique les blessures de commandant. |

Pour rejouer ces scénarios, définir `REPLENISH_FIXTURES` sur le dossier de test contenant Oracle et la liste Dina, puis `REPLENISH_DUEL_TEST` sur `superior` ou `imported`. Dans le second cas, `REPLENISH_IMPORTED` désigne une copie locale JSON des lignes de la liste de test. Le mode `import-lobby` ouvre le choix du commandant. Laisser ces variables absentes pour le jeu normal.

### Duels Windows 0.21.0

Le duel Commander affiche la **Command Zone** de l’IA en haut à gauche et la tienne en bas à droite. Survole un commandant pour l’agrandir de l’autre côté du plateau. Chaque carte conserve sa propre taxe et ses blessures de commandant. Une zone vide indique que le commandant est ailleurs. Les dos de la Hand adverse illustrent son effectif sans exposer son contenu. Le nombre reste exact quand la Hand dépasse sept cartes.

Le replay de Dina reconnaît maintenant les 80 noms distincts de la Command Zone et du deck principal. Le décompte de 146 instructions diffère de celui de la version précédente. Les clauses liées de l’Aura sont compilées ensemble et la face préparée est vérifiée séparément. La reconnaissance syntaxique ne couvre pas toutes les interactions de Magic.

| Carte | Comportement et commandes |
| --- | --- |
| Utopia Sprawl | Choisis une Forest, paie le coût puis passe la Priority. Choisis la couleur à la résolution. Un Tap de cette Forest pour produire du mana ajoute aussi la couleur choisie. L’Aura va au Graveyard si la Forest quitte le Battlefield ou perd le sous-type requis. |
| Plumb the Forbidden | Au lancement, choisis zéro ou plusieurs créatures. Les sacrifices sont payés ensemble. Après un sacrifice, le trigger place une copie par créature sur le Stack. Chaque copie et l’original se résolvent séparément avec **N**. |
| Sudden Spoiling | Cible un joueur. Split second bloque les autres spells et activations hors mana. Les créatures affectées à la résolution perdent leurs capacités et passent à une base de 0/2 jusqu’à la fin du tour. Les counters et les modifications de force/endurance s’ajoutent à cette base. |
| Vraska, Golgari Queen | Clique sur le planeswalker en Main Phase, Stack vide. Une seule activation de Loyalty par tour. Le +2 permet de décliner le sacrifice. Le −3 vérifie la cible non-terrain et sa mana value. Le −9 crée un emblème dont le trigger peut faire perdre la partie. Lors de la déclaration individuelle des attaquants, tu peux attaquer un planeswalker adverse. |
| Stensian Sanguinist | À la déclaration des attaquants, choisis la cible de Deathtouch. Si elle inflige des blessures de combat à un joueur pendant ce combat, résous le trigger de préparation. Clique sur la source Prepared ou sur Exile, puis choisis X pour lancer Exsanguinate en Main Phase. |

Les essais Windows isolés utilisent `REPLENISH_DUEL_TEST` avec `dina21`, `walker21`, `combat21` ou `prepared21` et le dossier de test `REPLENISH_FIXTURES`. Ils utilisent des positions préparées sur des copies des listes. Les [tests de régression](native/Tests/DuelTwentyOneTests.cs) couvrent aussi des noms différents, les cibles qui changent de zone et les refus de paiement. Le moteur reste limité au duel et aux formulations Oracle prises en charge. La copie préparée est représentée par une permission liée à l’instance de la source. Les interactions générales de copie, les changements de contrôle et l’ordre de tous les effets continus ne sont pas simulés intégralement.

### Duels Windows 0.20.0

Dans **Défier l’IA**, lance un tutor depuis ta Hand. Utilise **Payer et passer la Priority · Search Library**. Si tu préfères répondre à ton propre spell, garde la Priority puis appuie sur **N · Pass Priority**. Si le mana était déjà dans ta Mana Pool, utilise N après le lancement. Si l’IA répond, seul le sommet du Stack se résout après deux passes. Un clic sur **Library** permet de reprendre une recherche en attente. La liste est filtrable par nom ou type. Clique sur une carte, lis son texte et confirme la destination.

* **Vampiric Tutor** coûte {B}. Si la Library contient une carte, il faut en choisir une. Le moteur met ce choix à part, mélange le reste puis place la carte sur le dessus et fait perdre 2 PV à la résolution. Le repère **Top · privé** disparaît dès que le dessus change. Le journal masque le nom. Aucune pioche immédiate. La première Draw Step du joueur qui commence est sautée en duel.
* **Worldly Tutor** permet de ne rien trouver. Une créature trouvée est révélée puis placée sur le dessus. **Demonic Tutor** met directement la carte choisie en Hand. Un spell contré ne lance aucune recherche.
* Le plateau manuel reste libre. En duel assisté, si une correction est nécessaire hors recherche, ouvre la Library et choisis **Placer sur le dessus de la Library · sans piocher**. Cette correction est annulable et ne fait perdre aucun PV.

Dans **Journal IA → Pourquoi cette action ?**, sélectionne la ligne de résolution pour comprendre une recherche, ou la ligne du lancement pour identifier le payeur. La réponse extractive locale affiche les faits publics conservés, les clauses et les sources disponibles. Le motif tactique de l’IA est distinct. Les questions ne modifient jamais la partie. Si les sources manquent, utilise **Actualiser les règles et les rulings** dans le journal. Cette commande télécharge les [CR de Wizards](https://magic.wizards.com/en/rules) et les rulings publics Scryfall, et lit le cache Oracle local. Elle est annulable. Le dernier index SQLite FTS5 valide reste disponible hors ligne dans `%LOCALAPPDATA%\Replenish\Rules`. La file locale `unknown.sqlite` regroupe les clauses à examiner. Aucun de ces fichiers n’est versionné.

L’édition vérifiée est celle du 6 novembre 2026. Le moteur recherche les références exactes, les faces, les renvois puis les termes en français ou en anglais avec BM25. Les liens CR ouvrent le document officiel complet. Les questions sur une autre action, les états contemporains absents du journal et les formulations libres complexes peuvent rester sans réponse. Une nouvelle édition exige de vérifier la grammaire et les références. L’index est reconstruit lors d’une actualisation.

Le [bilan par carte](docs/Windows-0.20-audit.md) passe de 73 à 75 noms entièrement reconnus sur 80 pour Dina, soit 137/149 clauses. **Yawgmoth, Thran Physician** et **Priest of Forgotten Gods** utilisent les coûts validés avant les réponses, le choix des cibles, les sacrifices simultanés, le Discard et Proliferate. La protection par sous-type couvre les cibles, les bloqueurs et les blessures dans les interactions simulées. Les attachements complexes et les types de counters absents du plateau restent hors portée. Le duel complet propose les choix avancés. Le petit essai Oracle a moins de contrôles. **Plumb the Forbidden**, **Utopia Sprawl**, **Sudden Spoiling**, **Vraska, Golgari Queen** et **Stensian Sanguinist** restent en mode assisté.

Pour reproduire l’essai isolé, utilise les variables `REPLENISH_FIXTURES` (dossier contenant oracle.gz et l’export MoxField) et `REPLENISH_DUEL_TEST=tutors` dans un processus de test. Les tests documentaires complets lisent aussi `REPLENISH_RULES_FIXTURES` (dossier de test réservé contenant cr.txt et rulings.gz). Le test d’import y génère rules-v1.sqlite. Le test des questions construit cet index au besoin.

### Historique · Duels Windows 0.19.0

Le moteur interprète maintenant les coûts hybrides, certains coûts en X, les sacrifices à l’activation ou à la résolution, le choix entre Discard et paiement de PV, Offspring et les cibles multiples de destruction jusqu’à X. Les triggers de décès conservent les dernières caractéristiques de la créature. Les tests couvrent également les counters −1/−1, Regenerate, Decayed, le calcul de la devotion et la recherche dans la Library du joueur concerné.

* Le compteur **mana direct** comprend la Mana Pool et les sources simples. Le clic droit permet d’activer séparément des sources comme Cabal Coffers, Twilight Mire ou Nykthos. Depuis la 0.20, le paiement automatique essaie jusqu’à deux conversions quand la première ne sacrifie aucune ressource. Pour les autres séquences, produis le mana en avance dans la même étape.
* Pour **Pest Infestation**, choisis X puis de zéro à X cibles distinctes. Avec zéro cible annoncée, le spell peut créer les tokens. Si toutes les cibles annoncées sont devenues illégales, aucun token n’est créé.
* Le [replay Dina](native/Tests/DuelReplayTests.cs) contrôle la reconnaissance des cartes avec les données locales. Les [scénarios de mécanique](native/Tests/DinaMechanicsTests.cs) utilisent des textes indépendants du nom imprimé. Sur les 80 entrées distinctes du deck principal et de la Command Zone testés, 73 sont reconnues. Les sept restantes nécessitent le mode assisté. Ce résultat mesure la compilation des clauses Oracle, sans garantir toutes les combinaisons de cartes.

### Paiements et Stack sur Windows

Chaque joueur utilise ses propres sources et sa Mana Pool. Le journal identifie le payeur et le bandeau du Stack indique qui contrôle le sommet. Un spell adverse en réponse a son propre paiement.

* Pour un effet comme `Counter target creature spell unless its controller pays {2}.`, le moteur vérifie à nouveau la cible à la résolution. Le contrôleur du spell ciblé peut alors payer. Si le paiement est effectué, ce spell reste sur le Stack et les joueurs retrouvent la Priority avant sa résolution.
* Le moteur compte les spells séparément pour chaque joueur à chaque tour. Un spell contré compte comme lancé. Un trigger qui surveille le deuxième spell d’un adversaire arrive au-dessus du spell qui le déclenche.
* **Investigate** crée un Clue. Les tokens Clue et Food utilisent le Stack pour leur activated ability. Un Treasure produit son mana immédiatement. Un trigger de sacrifice éventuel attend la prochaine fenêtre de Priority.

### Cycling, Scry et Surveil sur Windows

Pour activer **Cycling**, fais un clic droit sur la carte dans ta **Hand** et choisis **Cycling**. Le moteur paie le mana et défausse la carte à l’activation. Si l’adversaire contre la capacité, la carte reste au Graveyard et le mana reste dépensé. Les triggers de Cycling ou de Discard vont au-dessus de la capacité de Draw sur la Stack.

Tu peux rejouer la séquence dans **Interpréter une carte** en choisissant **Creature** et ce texte d’essai.

```text
Cycling {1}
When you cycle this card, surveil 2.
Prowess
```

Choisis **Cycling**, puis **Pass Priority**. Déplace les cartes de ton choix au **Graveyard** et ordonne les autres dans **Top**. Pour **Scry**, les cartes écartées vont dans **Bottom**. La première carte de **Top** est la prochaine à piocher. Confirme pour terminer le trigger. Un autre **Pass Priority** permet de résoudre Cycling. L’IA applique ces mêmes règles et ne voit que les cartes qu’elle est autorisée à examiner.

Le moteur [développe les mots-clés](native/Domain/OracleKeywords.cs) Prowess, Exalted et Bushido en triggers. Il distingue la source, la créature qui a déclenché l’effet et une cible explicite. Il vérifie Hexproof et Shroud au ciblage puis à la résolution. Les conditions d’entrée des lands sont vérifiées avant leur arrivée sur le Battlefield.

Les [tests du langage](native/Tests/AbilityLanguageTests.cs) couvrent aussi le combat, les réponses de l’IA et les coûts. Les tests de catalogue peuvent exporter un bilan par carte si `REPLENISH_AUDIT` désigne un chemin de sortie JSONL et si les données de test sont disponibles. Compare deux versions avec le même fichier Oracle. Une clause reconnue reste à valider en situation de jeu.

### Modes et effets combinés sur Windows

Pour tester un choix, sélectionne **Creature** dans **Interpréter une carte** et colle ce texte de test. Conserve les puces sur des lignes séparées.

```text
When this creature enters, choose one —
• Create a 1/1 green Wolf creature token.
• Target creature gets +2/+1 and gains flying until end of turn.
If one or more tokens would be created under your control, twice that many of those tokens are created instead.
```

Résous la créature avec **Pass Priority**. Choisis ensuite le mode du trigger et sa cible éventuelle. Le trigger attend sur la Stack. Si les deux joueurs passent, le premier mode crée deux Wolves en un seul événement. Le multiplicateur ne crée aucun objet sur la Stack. Le second mode permet par exemple de faire passer le Bear de 2/2 à 4/3 avec Flying jusqu’au Cleanup.

* **Choose one / Choose two** fonctionne pour les spells, les activated abilities et les triggers dont les modes sont compris. Les deux modes choisis se résolvent dans l’ordre imprimé, sans Priority entre eux. Le moteur refuse l’ensemble si une combinaison requiert deux cibles indépendantes ou si une option est inconnue. Il accepte jusqu’à huit modes.
* Les conditions **intervening if** se vérifient au déclenchement puis à la résolution. Les [effets continus](native/Domain/OracleContinuous.cs) peuvent dépendre de la vie, de la Hand, des permanents contrôlés ou de City’s Blessing. Les bonus temporaires ne s’étendent pas aux créatures qui arrivent après leur résolution.
* Les [effets de remplacement](native/Domain/TrainingReplacements.cs) gèrent les additions de vie et certaines multiplications de tokens et de counters. Les opérations prises en charge pour un même événement donnent le même résultat dans tout ordre. Les autres combinaisons, les changements de type et les couches complexes restent hors de cette prise en charge. Au-delà de 512 tokens en un événement, la partie demande une intervention manuelle.

Les [tests de composition](native/Tests/CompositionTests.cs) couvrent les deux joueurs, les réponses, les morts simultanées et les choix en cours de résolution. Voir les [règles de Magic](https://magic.wizards.com/en/rules) 601 à 603, 608, 611 à 616 et 704.

### Pass Priority et triggers

Quand le bouton indique **N · Pass Priority**, tu laisses l’autre joueur répondre. Si les deux joueurs passent de suite, seul le sommet de la Stack se résout. Une Stack vide permet alors de changer d’étape. Les choix obligatoires bloquent la progression. Les capacités de mana comme le Tap d’un Swamp se résolvent directement.

Pour essayer **Pest Rescuer**, coche **Upkeep** dans **Arrêts**, puis lance la carte pendant ta First Main Phase. Elle vérifie au début de chaque Upkeep si tu contrôles déjà un Pest creature token. Si tu n’en contrôles pas, son trigger rejoint la Stack et vérifie la condition de nouveau à la résolution. Tu peux répondre avec un instant. Le Pest 1/1 est créé automatiquement si la condition est toujours remplie.

Sacrifie le Pest avec **Culling the Weak**. Son trigger va au-dessus du spell. Si Pest Rescuer est toujours présent à la résolution du trigger, tu gagnes 2 PV en une fois. Avec **Dina, Soul Steeper** et **Enduring Tenacity**, choisis quel trigger doit se résoudre en premier. Si **Veinwitch Coven** a une cible légale, choisis-la au placement du trigger et décide à la résolution si tu paies {B}. Un passage direct en Exile ne déclenche pas Dies.

### Capacités du Graveyard et de l’Exile

Clique sur **Effets** à côté des arrêts de Priority. Le panneau indique les capacités reconnues dans les deux zones de chaque joueur et les conditions manquantes. Il permet aussi de lancer une carte ou d’activer une capacité quand son texte l’autorise. Le moteur vérifie à nouveau le timing, les cibles et le coût au moment de ton action.

* **Brawn** au Graveyard donne Trample à tes créatures, y compris les tokens, tant que tu contrôles une Forest. Une Forest tapped ou un land ayant le sous-type Forest suffit. Une source de mana vert sans ce sous-type ne suffit pas. Les indicateurs et le calcul de combat suivent immédiatement les changements de zone. **Wonder**, **Anger**, **Filth** et **Valor** utilisent le même mécanisme avec leur propre condition.
* **Bloodghast** au Graveyard crée un trigger de Landfall. Tu choisis à la résolution si tu le remets sur le Battlefield. Pour **Teacher’s Pest**, active la capacité depuis le Graveyard en payant {B}{G}. Une réponse qui exile la carte empêche le retour, même si la même carte physique revient au Graveyard avant la résolution.
* **Bojuka Bog** cible un joueur au placement du trigger sur la Stack. Les cartes présentes dans son Graveyard au moment de la résolution passent en Exile. **Tormod’s Crypt** offre un effet comparable avec un coût d’activation.
* **Misthollow Griffin**, **Eternal Scourge** et **Squee, the Immortal** peuvent être lancés depuis l’Exile. Une telle permission laisse en vigueur les autres règles de lancement. Les cartes en Exile face cachée et les permissions temporaires générales ne sont pas simulées.

### Mana, recherche et choix en cours de résolution

La proposition de paiement affiche la couleur de chaque source et le coût en PV éventuel. Avec deux Forest et Llanowar Wastes, Vito coûte {2}{B}. Le terrain produit {B} et inflige 1 damage à son contrôleur. Il peut aussi produire {C} sans infliger de damage. Le moteur évalue les combinaisons et privilégie celles qui préservent les PV. Le clic droit permet de produire du mana à l'avance.

**Worldly Tutor** ouvre une recherche à la résolution. Filtre les créatures par nom ou par type. Le moteur révèle la carte retenue, mélange la Library et la place au-dessus. Un tutor sans restriction exige de trouver une carte si possible. Certaines recherches se terminent en Hand ou sur le Battlefield. Le choix est privé sauf si le texte impose une révélation ou un déplacement vers une zone publique.

Si l'adversaire contrôle **Opposition Agent** quand la recherche commence, il choisit parmi les cartes admissibles et la carte trouvée va en Exile. Si tu contrôles cet effet, utilise **Effets** pour jouer la carte en respectant le timing et les coûts. Voir les [notes de Commander Legends](https://magic.wizards.com/en/news/feature/commander-legends-release-notes).

Pendant une résolution, chaque choix suspend le programme en cours. La partie reprend à l'instruction suivante. Les triggers en attente sont placés sur la Stack avant le retour de la Priority. Pendant la Cleanup Step, seul le joueur actif se défausse jusqu'à la limite applicable. Si des triggers ouvrent une fenêtre de Priority, une nouvelle Cleanup Step suit la fermeture de cette fenêtre.

### Tester Sylvan Library

Lance l’enchantement pendant ta Main Phase et confirme le paiement. Utilise **Pass Priority** pour permettre sa résolution. Au début de ta prochaine Draw Step, la pioche normale précède la mise sur la Stack de sa capacité. Après les réponses, choisis **Draw 2 de plus** ou **Décliner la pioche supplémentaire**. Si l’enchantement est déjà au Graveyard au début de la Draw Step, il ne déclenche rien. S’il quitte le Battlefield après le déclenchement, la capacité reste sur le Stack. Le panneau privé permet de choisir les cartes piochées ce tour-ci encore en main, de payer 4 PV par carte choisie à garder et de régler l’ordre des cartes remises. Le journal public masque les cartes et leur ordre.

Si trois cartes ont été piochées et sont encore en Hand, en garder une au total coûte 0 PV, en garder deux coûte 4 PV, en garder trois coûte 8 PV. Une carte arrivée en Hand sans pioche est exclue. Si une seule carte est admissible après une pioche remplacée, il faut la remettre ou payer 4 PV pour la garder. Voir les [notes de Dominaria Remastered](https://magic.wizards.com/en/news/feature/dominaria-remastered-release-notes).

Le moteur lit les quantités et le coût dans le texte Oracle. Les [tests de mécanique](native/Tests/MechanicsTests.cs) vérifient aussi une variante à trois pioches supplémentaires et 2 PV par carte, les deux ordres de départ et les interactions pendant la Cleanup Step.

### Deck adverse

| Choix | Provenance |
| --- | --- |
| Préconstruit | 5 listes Commander et 6 de 60 cartes issues de [MTGJSON](https://mtgjson.com/api/v5/decks/), disponibles hors ligne. |
| Mes decks | Les listes de la collection qui correspondent à la taille et au nombre de commandants attendus, y compris un match miroir. |
| Moxfield · tirage public | En Commander, tirage dans [l’archive publique cEDH](https://github.com/KonradHoeffner/cedh) après filtrage des listes incomplètes. En cas d’indisponibilité, 102 listes sont incluses. Pour la recherche directe, notamment en 60 cartes, le connecteur facultatif exige un User-Agent approuvé par Moxfield dans `REPLENISH_MOXFIELD_AGENT`. La recherche directe est limitée aux premiers résultats et reste à valider avec un accès autorisé. |
| Tirage parmi mes exports Moxfield | Sélectionne des fichiers texte locaux. Indique explicitement les commandants dans les listes. À défaut, une créature légendaire en première ligne peut être interprétée comme commandant. |
| Archive cEDH hors ligne | Choisis une des 102 copies intégrées. Pour reproduire le premier tour de référence, sélectionne **[cEDH] Rograkh Silas Storm Combo**, le seed `52080` et **L’IA commence**. |

Le nom de l’adversaire et **Voir sur Moxfield ↗** ouvrent la liste publique associée à la copie. **Copier le lien** reste disponible hors ligne si l’adresse est connue. La liste en ligne peut avoir changé depuis la copie.

Les [sources et licences](native/Persistence/TrainingDecks.LICENSE.txt) accompagnent les listes. Aucun contenu de ta collection n’est envoyé pour choisir un adversaire.

### Portée et vérification

Le moteur reconnaît un sous-ensemble des formulations Oracle anglaises. Il traite notamment certaines capacités de pioche, de sacrifice, de mort et de gain de vie. Les cartes à plusieurs faces, de nombreux coûts particuliers, les effets continus et les combos complexes restent partiels ou inconnus. Une action suspendue peut nécessiter de passer en **mode assisté** et d’appliquer les clauses manquantes à la main. L’IA compare les actions disponibles avec des heuristiques. La simulation stricte ne certifie ni la légalité d’un tournoi ni le niveau compétitif d’un deck.

Depuis `native`, lancer `dotnet test Tests --no-restore`. Avec `REPLENISH_FIXTURES` pointant vers le répertoire d’analyse contenant Oracle et l’export texte Moxfield de Dina, le test d’intégration simule les 11 préconstruits. Sur Windows, vérifier aussi le tirage Commander, les sept cartes en main, la séparation des commandants et le retour de la main après le tour adverse.

## Cartes et essai manuel sur PC

Dans **Decks**, ouvre une liste enregistrée. Recherche un nom, un type ou un code d’édition et sélectionne une section pour isoler la réserve. Survole une ligne pour afficher son aperçu à droite dans une fenêtre large. Clique sur la carte pour lire son texte Oracle, son édition et sa valeur en dollars canadiens quand le catalogue les fournit. **Image seule** masque le texte. Pendant la vérification d’un import, le clic sur la ligne conserve son rôle de sélection du commandant.

### Plateau de test Windows

Dans **Tester le deck**, survole une carte pour la lire de l’autre côté du plateau. Appuie sur **V** pour voir le texte Oracle et l’image agrandie. Le **clic droit** affiche les actions disponibles à cet endroit et leurs raccourcis.

| Geste | Résultat |
| --- | --- |
| Glisser une carte | La placer sur le champ de bataille ou la déposer dans une autre zone. Dans la main, la déposer à l’endroit voulu pour la reclasser. |
| Cliquer sur une carte | Jouer depuis la main ou la zone de commandement. Engager ou dégager un permanent. |
| Cliquer sur le dos de la bibliothèque | Piocher. Le clic droit permet aussi de regarder ou de meuler la première carte. |
| Cliquer sur le titre d’une pile | Explorer les cartes dans l’ordre et filtrer par nom, type ou édition. Le mélange se fait sur demande. |
| **Tour suivant** | Dégager les permanents sauf ceux marqués pour rester engagés, puis piocher une carte si possible. |
| **Ctrl+Z** et **Ctrl+Y** | Annuler ou rétablir une action entière, jusqu’à 100 actions. |
| **•••** | Ouvrir la réserve, régler la taille des permanents, consulter les raccourcis ou recommencer. |

Le commandant et la réserve commencent à part. **Mulligan** redistribue sept cartes, dans la limite des cartes disponibles. Place ensuite les cartes voulues sous la bibliothèque via le clic droit. Les coûts, les capacités et les effets restent manuels. Un jeton disparaît quand il quitte le champ de bataille. L’essai reste en mémoire et ne modifie ni l’inventaire ni le deck enregistré.

| Objectif | Commande et effet |
| --- | --- |
| Enlever une carte du deck | **•••** sur la ligne, puis retirer un exemplaire ou la ligne complète. |
| Enlever la réserve ou le deck | **Gérer le deck**. Les exemplaires restent dans la collection. Les cartes liées et rangées dans ce deck retournent dans leur boîte par couleur ou dans **À ranger**. Un emplacement incertain doit être vérifié. |
| Retirer un lien physique | **Cartables → carte → Délier**. Le plan importé est conservé. |
| Supprimer un exemplaire physique | **Cartables → carte → Supprimer cet exemplaire**. Les autres exemplaires et les listes importées sont conservés. |
| Vider un emplacement | **Cartables → emplacement → Gérer** pour reclasser ou supprimer tous ses exemplaires, même ceux masqués par les filtres. |
| Supprimer une partie terminée | Dans l’historique du compteur, choisir une manche et confirmer sa suppression locale. |

Chaque retrait demande confirmation. Les suppressions sont définitives dans l’interface. Les changements de liste et de liens sont inscrits dans le journal avec les positions d’origine des lignes. Android 0.5.1 relaie ces annotations, mais continue d’afficher les anciennes listes, les anciens liens et les decks retirés. Les déplacements et suppressions d’exemplaires physiques se synchronisent déjà. Utiliser le PC pour gérer les listes en attendant la mise à jour mobile.

### Vérifications Windows 0.9

Depuis `native`, utiliser `dotnet test Tests --no-restore`. Le [guide de l’analyse](docs/Analyse-deck-Windows.md) indique les fichiers facultatifs de comparaison. Avec ces trois exports, le test sur bases temporaires vérifie aussi le passage de 108 à 100 cartes rangées dans Dina avec 108 cartes toujours possédées. Il simule le jeu d’une carte, la pioche, la reprise et une nouvelle pioche.

Pour ouvrir directement une liste existante ou sa table d’essai, lancer `DeckLab.App.exe --list "Dina-blood-massacre"` ou `DeckLab.App.exe --practice "Dina-blood-massacre"`. Avec les exemples fournis, vérifier 7 cartes en main, 92 en bibliothèque, Dina seule au commandement et 8 en réserve. Glisser un terrain sur la table et cliquer pour l’engager. Passer le tour puis annuler pour retrouver la main et le terrain engagé. Réduire la fenêtre et vérifier que la main reste visible.

## Analyse

Dans **Decks**, ouvrir un deck ou un aperçu d’import et cliquer sur **Analyser**. Le [guide Windows](docs/Analyse-deck-Windows.md) présente les brackets, le score de puissance, les contrôles de format, la courbe, les simulations de mana, les synergies, les combos et les essais de remplacement avec prix en dollars canadiens. Les essais restent séparés de la collection et de la synchronisation.

Client personnel gratuit en français pour Windows x64 et Android. Le nom affiché remplace Deck Lab. Les identifiants techniques, l’espace de données et la clé Android de développement restent les mêmes. Le catalogue et les taux utilisent des sources publiques facultatives. Aucun serveur à héberger ni abonnement. Coût récurrent logiciel prévu de 0 $ CA sur le matériel existant, sous le plafond de 50 $ CA/an.

## Scanner Android 0.5.1

Dans **Cartables → Scanner**, le téléphone compare l’illustration et le symbole d’édition à 351 références d’Onslaught, même si le titre est illisible. Le catalogue Scryfall local reste nécessaire. Pour les autres séries, le scanner exploite le texte et les indices de bas de carte. Choisir l’édition si elle reste incertaine et vérifier la finition. **Reprendre** permet de refaire la lecture sans rien enregistrer. Voir le [guide du scanner](docs/Replenish-fonctions.md).

La version Android 0.5.1 reste compatible avec le client Windows 0.5.0 pour la synchronisation. La mise à jour conserve la base et l’appairage. Aucun coût supplémentaire.

## Nouveautés 0.5.0

- **Vie** suit la rotation du téléphone. Quatre touches par joueur permettent de modifier les PV de −1, +1, −5 ou +5. **CMD** sépare les dégâts de combat par commandant et partenaire.
- **Decks → Importer** accepte un export texte de ManaBox, Moxfield ou Mythic Tools et le collage. Windows propose la liste seule ou le classement des exemplaires physiques, avec ou sans réserve. Pour une liste existante, choisir **Ajouter à la collection**. Android 0.5.1 conserve l’import de la liste seule. La synchronisation utilise les opérations existantes du journal.
- **Cartables → Scanner** sur Android utilise CameraX et le modèle de reconnaissance de texte de ML Kit embarqué. Le catalogue Scryfall local est nécessaire. Les exemplaires sont enregistrés seulement après confirmation. Vérifier l’édition proposée et sélectionner manuellement la finition. Aucun abonnement supplémentaire.
- [Mode d’emploi et limites](docs/Replenish-fonctions.md).

## Nouveautés 0.4.0

- **Séries** depuis l’écran des cartables. Filtrer, classer, vérifier la valeur et repérer les numéros manquants. Une même impression papier avance une série une seule fois, quelle que soit la finition. Les exemplaires distincts restent valorisés individuellement.
- **Vie** propose deux à huit joueurs, des dispositions adaptées à la table, des minuteries, le choix des decks et du premier joueur, les marqueurs, les dés, une sauvegarde et les statistiques locales. Les parties utilisent un fichier SQLite séparé, `games.sqlite`, sur chaque appareil. Aucune migration de la collection ni modification des échanges entre les appareils.
- Voir le [guide, les vérifications et la couverture fonctionnelle](docs/Replenish-fonctions.md) pour le détail des ajouts et des fonctions restant à développer.

## Catalogue, images et prix

1. Installer au minimum la version 0.5.0 sur **les deux appareils** avant de synchroniser. Sur Android, ouvrir **Replenish-0.5.1.apk** et choisir **Mettre à jour**, sans désinstaller. Au premier lancement sans Internet, l’ajout manuel, les decks et la synchronisation locale restent accessibles.
2. La première ouverture connectée lance le téléchargement automatique. Sur Android, utiliser le Wi-Fi. Aux ouvertures suivantes la version est vérifiée et la bibliothèque est actualisée si une nouvelle publication existe. Les images arrivent à la consultation et restent en cache. Prévoir environ 55 Mo de transfert et de l’espace pour la base temporaire et les images. Le bouton **Actualiser** vérifie la date du fichier et recharge le taux. Une mise à jour quotidienne suffit. Les cotes de plus de 24 h sont signalées dans le catalogue, la fiche et les statistiques.
3. Pour l'importation hors ligne, télécharger [Default Cards](https://scryfall.com/docs/api/bulk-data) puis choisir **Fichier local** avec le nom d'origine `default-cards-AAAAMMJJhhmmss.jsonl.gz`. Le taux précédent est conservé. Sans taux, les cotes en dollars américains restent visibles sur la fiche et le sous-total CAD exclut les valeurs non convertibles. **Actualiser** connecté à Internet pour obtenir le taux.
4. Dans **Catalogue**, chercher par exemple un nom anglais avec un code d'édition ou un numéro. Sélectionner l’impression et, si nécessaire, la finition. Une boîte par couleur est proposée automatiquement. La couleur réelle de la carte prime sur l'identité couleur du commandant. Si les couleurs sont propres à chaque face, le recto sert au rangement. Les cartes multicolores et incolores ont leur propre boîte. Les noms sont triés alphabétiquement dans chaque emplacement. Un cartable ou un emplacement saisi manuellement a priorité. Vérifier le rangement puis toucher **Enregistrer**. Pour une carte absente du catalogue, choisir la boîte ou préciser un emplacement en saisie libre.
5. Pour une ancienne carte, la correspondance par nom anglais, édition (code ou nom complet) et numéro doit être unique. Si plusieurs finitions sont possibles, la cote reste inconnue jusqu'à confirmation. Ouvrir la fiche et choisir **Associer une impression** ou **Changer d’impression** pour conserver l’identité de l’exemplaire. Une référence explicite qui manque localement ne sera jamais remplacée automatiquement par une autre.
6. Dans **Wi-Fi**, lancer la synchronisation sur Windows puis Android. L'identifiant de l'impression et la finition choisis, les affectations, les emplacements, les estimations manuelles et les marqueurs de retrait du journal sont échangés. Un retrait retire la carte de toutes les listes sans supprimer les decks. Les deux bases de catalogue et leurs images restent indépendantes. Des dates de catalogue ou des taux différents peuvent expliquer un écart entre les appareils.

### Sources et limites

- [Scryfall Default Cards](https://scryfall.com/docs/api/bulk-data) donne les impressions papier en anglais ou dans leur langue disponible pour les exclusivités. La recherche porte sur les noms disponibles dans cet export. Le jeu complet de traductions françaises n’est pas inclus. Le numéro reste une chaîne. La base publique `scryfall.sqlite` est construite par lecture progressive du JSONL compressé, puis remplacée après validation. La base personnelle n'est jamais remplacée par l’importation.
- Les [prix Scryfall](https://scryfall.com/docs/api/cards) sont des estimations. La finition détermine le champ USD, parmi `usd`, `usd_foil` et `usd_etched`. La conversion multiplie le prix par le dernier [taux indicatif USD/CAD de la Banque du Canada](https://www.bankofcanada.ca/rates/exchange/daily-exchange-rates/) via [Valet](https://www.bankofcanada.ca/valet/observations/FXUSDCAD/json?recent=1), avec arrondi au cent par exemplaire. Aucune correction pour l’état, les taxes ou le marché canadien local. La date des cotes correspond à la publication de l’export. Les prix absents ne valent jamais zéro. Dans les totaux, une estimation manuelle prime sur la cote. L’évolution historique porte sur les estimations manuelles uniquement.
- [Règles de Scryfall](https://scryfall.com/docs/api) et [limites de débit](https://scryfall.com/docs/api/rate-limits) vérifiées le 24 décembre 2026. Les recherches sont locales. Le serveur Scryfall reçoit une requête pour le manifeste du catalogue, puis le téléchargement public si nécessaire. Les [images complètes](https://scryfall.com/docs/api/images) demandées à cards.scryfall.io lors de la consultation sont mises en cache dans `card-images`. Ces requêtes révèlent les URL des images demandées au fournisseur. Aucune liste, aucun emplacement ni aucune estimation manuelle ne lui est envoyé. Avant le premier chargement d'une image, une connexion est requise. Le cache d'images n'a pas de purge automatique.
- Replenish est un projet de fan non officiel. Magic: The Gathering et les images de cartes sont la propriété de Wizards of the Coast. Données et images via Scryfall.

### Vérifications 0.5.1

Les 34 tests automatisés passent. Les compilations Android et Windows ont réussi. Sur un Samsung physique, deux lectures successives de Gravel Slinger ont proposé Onslaught nº 33 avec concordance de l’illustration et du symbole. Aucun ajout pendant les essais. Sur les images de référence de Biorhythm, le symbole d’Onslaught nº 247 est reconnu et celui de la 9e édition ne valide pas Onslaught malgré le dessin commun.

Sur les 351 images de référence utilisées pour construire l’index, 347 illustrations sont reconnues, dont 287 avec le symbole. Il s’agit d’un contrôle de cohérence sur les mêmes fichiers. L’éclairage, la mise au point, la langue et l’angle de prise de vue peuvent modifier les résultats sur le téléphone.

Pour reconstruire l’index sous Windows depuis `native`, fournir un catalogue local et les images recto Scryfall de taille normale nommées `<identifiant Scryfall>.jpg`. Le dernier argument facultatif sert à tester une image. Vérifier la couverture avant de remplacer l’index embarqué.

```powershell
dotnet run --project Tools/PrintIndex -c Release -- catalogue.sqlite ONS dossier-images ons.rpl essai.jpg
```

### Vérifications 0.5.0

Les 30 tests .NET ont réussi. Ils incluent l’import avec réserve et finition, les entrées invalides, les rectos des cartes doubles, la comparaison au stock, la lecture simulée de texte, la distinction entre commandants et partenaires et une double synchronisation locale avec une liste de 500 lignes entre deux lots d’ajouts. Les trois exports de référence de Dina ont chacun donné 100 cartes principales, 8 cartes de réserve, une brillante et 88 lignes sur 88 identifiées avec le catalogue local en lecture seule.

Windows x64 et Android ont été compilés. L’aperçu par collage sur Windows a affiché les images et la répartition 99 / 1 / 8 après sélection de Dina, sans enregistrement. L’APK de développement contient le modèle de texte latin. Son certificat correspond à celui de la version 0.4.0.

À vérifier sur le S24+ après mise à jour sans désinstallation.

1. Dans **Vie**, lancer une partie à deux puis essayer à quatre ou huit. Modifier chaque compteur de 1 et 5 dans les deux sens. Tourner le téléphone pendant le tour. Vérifier les sièges, l’horloge et le journal. Depuis 40 PV, entrer 5 dégâts de commandant puis 1 du partenaire. Vérifier 34 PV et CMD 5/21. Annuler deux fois et vérifier 40 PV et CMD 0/21.
2. Dans **Decks**, ouvrir un export et sélectionner Dina avant l’enregistrement. Vérifier 99 cartes à piocher, une commandante, 8 en réserve et le stock physique inchangé. Après synchronisation, vérifier le même résultat sur l’autre appareil.
3. Dans **Cartables**, autoriser la caméra, tester une impression récente avec code lisible et une ancienne réimpression. Vérifier le refus d’autorisation, le retour d’arrière-plan, l’édition, le numéro, la finition, la quantité et le rangement automatique. Pour une carte déjà saisie, utiliser **Reprendre** ou **Retour** pour éviter un doublon. Ni la précision de la caméra ni les changements d’orientation sur appareil réel ne sont couverts par les tests automatisés.

### Vérifications 0.4.0

Le 25 décembre 2026, les 23 tests .NET ont réussi. Les quatre nouveaux tests couvrent le comptage par série et la valeur des doubles, le contrôle du manifeste avec taux indisponible, les marqueurs par source et la reprise avec horloges, annulation et résultats de manches. La compilation Windows x64 autonome et le paquet de développement Android ont réussi. Le certificat de signature Android correspond à celui de la version 0.3.0.

Sur Windows, l’ouverture a actualisé le catalogue local puis un nouveau lancement a conservé le même fichier. Le test des séries a confirmé la navigation depuis « Dans ma collection » vers une série et le filtre « Acquises » avec une image et des cotes. Un duel d’essai a vérifié les variations de cinq PV dans les deux sens. L’essai physique de la version 0.4 sur le téléphone et la synchronisation entre les deux appareils réels restent à faire.

### Vérifications antérieures de la version 0.3.0

19 tests automatisés réussis. Les nouveaux essais couvrent les finitions, l’arrondi, les couleurs, la priorité de la valeur manuelle, les prix absents, la conservation du catalogue après erreur, les cartes recto verso et le retrait d’un exemplaire lors d’une modification concurrente hors ligne. Un essai sur deux bases locales reliées en TLS vérifie la réception du retrait et de la nouvelle impression, puis une seconde synchronisation sans doublon. Les essais du catalogue réel sur Windows incluent le téléchargement, l’indexation de 111 148 impressions papier, la recherche multiéditions, la consultation de deux images complètes et l’affichage du taux daté. La validation de cette mise à jour sur le S24+ et la reprise de la synchronisation physique restent à faire.

Les commandes ci-dessous sont à lancer dans le dossier native, après restauration et configuration des variables du SDK décrites dans DeckLab.ps1. Fermer l’application avant de publier. Pour préserver le chemin du pare-feu, le répertoire windows-05 testé a été installé sous le nom windows-ui. Le raccourci existant reste valide.

```powershell
dotnet test Tests --no-restore -m:1 --nologo
dotnet publish App -f net11.0-windows10.0.19041.0 -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=false -p:ArtifactsPath="$env:LOCALAPPDATA\DeckLabDev\uiout" -o "$env:LOCALAPPDATA\DeckLabDev\windows-05" --no-restore
$env:JAVA_TOOL_OPTIONS = '-XX:ActiveProcessorCount=3 -Xmx2200m'
dotnet build App -f net11.0-android -c Debug --no-restore -m:2
```

## Historique du passage depuis Deck Lab

1. Terminer toute synchronisation et fermer l'ancienne fenêtre Windows. Conserver toutes les bases et les applications installées. Ouvrir la nouvelle version Windows ci-dessous. Son chemin a changé. Si Windows demande une autorisation réseau, choisir uniquement le réseau domestique privé.
2. Sur Android, ouvrir **Replenish-0.5.1.apk** et choisir **Mettre à jour**. Ne pas désinstaller l'ancienne version. Si Android refuse la mise à jour, s'arrêter et vérifier la signature.
3. Vérifier les cartables et le statut **Appareil lié** dans Wi-Fi sur les deux appareils. Mettre à jour les deux clients avant de saisir un prix ou un type de deck. L'ancien client ignore ces champs au chargement et refuse les nouveaux événements au transfert. Le format SQLite reste au schéma 1. La synchronisation ne remplace pas une sauvegarde.

## Parcours de vérification historique de l'aperçu 0.2.0

- **Cartables** regroupe les exemplaires par dernier emplacement physique connu, y compris ceux placés dans un deck. Ajouter une carte avec un nom de cartable crée ce rangement à l'affichage. Ouvrir **Toute la collection** pour rechercher, filtrer et alterner entre liste et grille. Les monogrammes indiquent l'absence de photo. La fiche permet de consulter les liens, de déplacer la carte et de saisir une estimation.
- **Decks** liste les decks par nom. Ouvrir un deck, puis **Type** pour lui attribuer un format ou une catégorie libre. Revenir à la liste et choisir **Par type**. Les decks existants restent non classés jusqu'à cette saisie. Le type n'entraîne aucune validation de règles.
- **Stats** montre la somme des dernières estimations manuelles en CAD, le nombre d'exemplaires évalués et la répartition par emplacement. L'anneau indique la couverture des prix. Essayer deux estimations successives sur un exemplaire fictif partagé. Vérifier que son prix compte une seule fois et que la variation correspond à la différence entre première et dernière estimation. Les prix inconnus sont exclus. Cette variation n'est ni un rendement réalisé, ni une cotation de marché. Les estimations et types sont datés et échangés par le journal existant. En cas de saisies concurrentes, la date UTC la plus récente prévaut, puis l'identifiant d'événement en cas d'égalité.
- **Tester** ouvre une table manuelle. Choisir un deck contenant des exemplaires liés. Jouer et reprendre une carte en la touchant, piocher si la bibliothèque n'est pas vide, puis redistribuer. Seuls les liens existants alimentent la main de départ de sept cartes maximum. Quitter efface cet essai sans déplacement physique.
- L’ancien compteur en mémoire a été remplacé dans la version 0.4.0 par la sauvegarde locale décrite plus haut.
- Android demande le portrait pour la gestion et le paysage pour la table de test. Le compteur actif suit le capteur d’orientation. Windows conserve une fenêtre redimensionnable. Vérifier sur le S24+ le retour au portrait, les contrôles à quatre et le défilement horizontal de la main.

Le projet actif est [native/DeckLab.slnx](native/DeckLab.slnx). Le prototype TypeScript antérieur reste séparé. Ne pas utiliser npm pour lancer le client natif. Les deux applications ont des bases distinctes. Aucun transfert depuis le prototype n’est prévu dans cette version.

## Démarrage sur ce poste

Depuis la racine du dépôt, dans PowerShell 7.

```powershell
# Version Windows autonome déjà publiée. Garder les fichiers voisins avec l’exécutable.
& "$env:LOCALAPPDATA\DeckLabDev\windows-0.22.0\DeckLab.App.exe"

# Localiser l’APK de démonstration, signé avec la clé de développement du poste.
Get-Item "$env:LOCALAPPDATA\DeckLabDev\out\bin\DeckLab.App\debug_net11.0-android\ca.decklab.personal-Signed.apk"
```

Pour Android, transférer l’APK signé sur son téléphone et l’ouvrir avec l’installateur du système, ou connecter un seul appareil de test autorisé par USB et exécuter la commande suivante.

```powershell
pwsh -NoProfile -File .\native\DeckLab.ps1 install-android
```

Android 7.0 ou plus récent, appareil ARM64 ou émulateur x64. L’APK cible Android 17. L'accès au réseau local est demandé si nécessaire lors de la connexion. L'APK Debug sert à des essais privés. Conserver la même clé pour les mises à jour. Ne pas désinstaller une version contenant des données à conserver.

## Développer et reproduire les builds

Outils du poste placés dans `%LOCALAPPDATA%\DeckLabDev` pour ne pas remplacer le SDK système. Le script utilise automatiquement le SDK local, le JDK et le SDK Android, avec repli sur les outils configurés si les répertoires locaux sont absents. Les sorties et les intermédiaires Windows sont dans le sous-dossier `out`, hors de OneDrive. Prévoir un seul checkout actif à la fois avec ce chemin de compilation.

Sur une nouvelle machine Windows, installer le [SDK .NET 11 x64](https://dotnet.microsoft.com/download/dotnet/11.0) et préparer les outils suivants. La première installation et la restauration des dépendances demandent Internet. L’application installée fonctionne sans Internet.

```powershell
dotnet workload install maui-windows maui-android
# Seulement si vous acceptez la licence du SDK Android. Cette commande installe le SDK et le JDK.
pwsh -NoProfile -File .\native\DeckLab.ps1 dependencies
```

[Licence Android](https://developer.android.com/studio/terms) · [Installation des dépendances Android](https://learn.microsoft.com/en-us/dotnet/android/getting-started/installation/dependencies)

```powershell
pwsh -NoProfile -File .\native\DeckLab.ps1 test
pwsh -NoProfile -File .\native\DeckLab.ps1 windows
pwsh -NoProfile -File .\native\DeckLab.ps1 android
pwsh -NoProfile -File .\native\DeckLab.ps1 publish-windows
```

Les commandes de compilation correspondantes, avec le SDK 11.0.101, le JDK et le SDK Android disponibles dans l’environnement, sont les suivantes.

```powershell
Set-Location native
dotnet test Tests --nologo
dotnet build App -f net11.0-windows10.0.19041.0 -c Debug
dotnet publish App -c Release -f net11.0-windows10.0.19041.0 -r win-x64 --self-contained true -p:PublishReadyToRun=false -p:ArtifactsPath="$env:LOCALAPPDATA\DeckLabDev\uiout" -o "$env:LOCALAPPDATA\DeckLabDev\windows-ui"
dotnet build App -f net11.0-android -c Debug
```

## Essai Windows et Android sur Wi-Fi privé

1. Démarrer une seule instance par appareil. Brancher les deux appareils sur le même réseau domestique de confiance, avec le profil Windows **Privé**. La connexion Internet peut être coupée pendant l'essai. Laisser le Wi-Fi allumé pour les transferts. Éviter les réseaux invités qui isolent les clients.
2. Sur Windows, dans une base vide, choisir **Créer l’exemple fictif**. Vérifier Northern Beacon, LAB 007a, Classeur A. Noter l’identifiant affiché. Avec une collection existante, choisir un exemplaire de test dans **Cartables**.
3. Ouvrir **Wi-Fi** sur les deux appareils. Sur Windows, toucher **Appairer**. Sur Android, saisir l’adresse IPv4 affichée ou coller le texte complet du QR lu par le téléphone. Toucher **Appairer**. Comparer les deux groupes de caractères sur les écrans et confirmer des deux côtés uniquement si chaque groupe correspond exactement.
4. Appuyer sur **Synchroniser maintenant** sur Windows puis sur Android dans les deux minutes. L’appairage seul n'envoie aucune carte. Laisser les deux applications ouvertes au premier plan jusqu’au succès. Vérifier l’identifiant et l’emplacement dans **Collection** sur Android.
5. Couper le Wi-Fi du téléphone. Créer les decks Alpha et Bravo avec **+ Deck**. Choisir **Associer** pour les deux. L’emplacement doit rester Classeur A. Le montage simultané signale une unité manquante sans achat automatique.
6. Choisir **Placer ici** dans Alpha et confirmer. Bravo indique « À récupérer dans Alpha ». Fermer et rouvrir le client Android hors ligne. Les deux liens sont conservés.
7. Reconnecter le Wi-Fi et répéter l'étape 4. Sur Windows, vérifier le dernier emplacement identifié, son horodatage et sa provenance. Déplacer vers Bravo puis synchroniser à nouveau. Alpha doit maintenant indiquer « À récupérer dans Bravo » sur les deux appareils.
8. Répéter deux fois la synchronisation. Aucune duplication. Pour retirer une association réseau, choisir **Révoquer** sur chacun des deux appareils. La collection demeure intacte.

### Dépannage

- Le PC ouvre temporairement le port TCP 48731 sur une interface IPv4 privée portant le profil Privé, uniquement à la demande. L'application ne modifie aucun profil ni règle réseau. Si Windows le demande, autoriser l’application seulement sur le réseau privé de confiance. Aucune redirection sur le routeur.
- Si l’adresse du PC a changé, saisir sa nouvelle adresse sur Android. Un seul appareil partenaire est pris en charge. La découverte automatique mDNS est reportée. L’adresse privée sert à trouver l’appareil, son certificat vérifié sert à l’authentifier.
- Après une coupure, relancer le même mode des deux côtés. Les lots validés restent sur disque. Si la confirmation initiale a été interrompue sur un seul écran, révoquer le lien incomplet puis recommencer.
- Un refus de jumelage ou une empreinte différente ne doit jamais être ignoré. Les certificats locaux ont une validité de cinq ans. La rotation des clés n’est pas encore automatisée.

## Architecture et limites

- [Domain](native/Domain) contient les objets métier et contrats C# sans MAUI. Le deck minimal représente sa liste de liens dans cette tranche. La création de versions et les lignes indépendantes du stock relèvent du futur deckbuilder.
- [Persistence](native/Persistence) contient les migrations SQL embarquées, les transactions et le journal local. Le fichier `personal.sqlite` est dans `FileSystem.AppDataDirectory`. Le couple deck et exemplaire est unique. Le même exemplaire peut figurer dans d'autres decks. L'emplacement provient d'une observation physique distincte.
- [Sync](native/Sync) échange les événements par lots de 64 sur des connexions TLS mutuellement authentifiées. Les identités et les empreintes de confiance passent par le stockage sécurisé du système. Aucun fichier SQLite actif n’est copié. À l’appairage, comparer les empreintes dérivées des certificats des deux appareils. Le QR contient une adresse et l’empreinte publique du PC. L’écoute s’arrête après une connexion ou expiration.
- Chaque opération porte un UUID, une origine, un compteur, une horloge vectorielle et une date UTC. Les changements causaux remplacent une observation antérieure. Deux déplacements concurrents restent visibles, triés par horodatage. Un déplacement confirmé après réception des deux propositions les remplace. Le traitement complet des conflits est prévu au 1.2.
- [App](native/App) regroupe les écrans XAML, les ressources françaises, les permissions et le stockage sécurisé. La vue de démonstration charge le petit inventaire en mémoire. Aucune performance à 50 000 exemplaires n’est annoncée. Les achats, ventes, échanges, référentiels et moteurs de jeu restent hors périmètre.
- La base locale contient les données de démonstration en clair dans l’espace applicatif. La synchronisation ne remplace pas une sauvegarde. Sauvegarde et restauration vérifiables sont prévues au 1.3. Utiliser uniquement des exemples fictifs.

## Vérification de Replenish 0.2.0

Les 14 tests automatisés ont réussi le 24 décembre 2026, dont les essais sur deux bases SQLite simulant des saisies concurrentes de prix et de types de decks, la déduplication, les valeurs inconnues, les mains de 0, 2 et 10 exemplaires liés et l'annulation des changements de points de vie. Le paquet Android de développement a été compilé avec zéro erreur et zéro avertissement. L’identité de signature correspond à celle du paquet de démonstration du poste. Le nom affiché est Replenish, le numéro de version est 2 et le paquet demeure ca.decklab.personal.

Commandes de vérification après restauration, depuis le dossier native avec les variables d'environnement du script DeckLab.ps1.

```powershell
dotnet test Tests --no-restore -m:1 --nologo
dotnet build App -f net11.0-android -c Debug --no-restore -m:2
$apk = "$env:LOCALAPPDATA\DeckLabDev\out\bin\DeckLab.App\debug_net11.0-android\ca.decklab.personal-Signed.apk"
& "$env:JAVA_HOME\bin\java.exe" -jar "$env:ANDROID_HOME\build-tools\37.0.0\lib\apksigner.jar" verify --print-certs $apk
& "$env:ANDROID_HOME\build-tools\37.0.0\aapt.exe" dump badging $apk
```

La fenêtre Windows autonome a été ouverte avec le titre Replenish. Vérifications visuelles réalisées sur les cartables, les prix absents, la sélection du deck, la main de deux cartes, le déplacement virtuel vers le champ de bataille et le démarrage d'un duel à 20 points. La version Android doit encore être essayée sur le téléphone.

## Vérification initiale de la démonstration 1.1

- Sept tests xUnit réussis. Transactions, intégrité, double affectation interdecks, réouverture, concurrence, véritable connexion TLS en boucle locale, rejet d’un appareil non reconnu, transfert bidirectionnel, interruption après COMMIT et deux reprises. Le PC et le téléphone sont représentés par deux bases indépendantes et des sockets dans le même processus de test.
- Windows x64 compilé et publié. Écran de collection et refus d’écoute sur le profil public vérifiés avec la version Release. APK Debug compilé et signatures v2 et v3 vérifiées avec apksigner.
- L'utilisateur a confirmé l'appairage et la synchronisation de deux exemplaires et des liens partagés entre Windows et un Samsung S24+ avec la version 1.1 de démonstration. Pour l'aperçu 0.2.0, rejouer le parcours sur les deux appareils.

Replenish est un projet personnel gratuit et non officiel. L'exemple livré est fictif. Aucun visuel officiel ni catalogue commercial n’est requis pour cet incrément.
