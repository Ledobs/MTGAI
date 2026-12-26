# Deck Lab · conception et plan de livraison

## 1. Étude des projets

Lecture des dépôts et de la documentation publique le 24 décembre 2026. Aucune reprise de code, de données de jeux de tests, d'interface ou de ressources graphiques de ces projets.

| Source et licence affichée | Idées retenues | Limites pour Deck Lab |
|---|---|---|
| [XMage](https://github.com/magefree/mage) · [MIT](https://github.com/magefree/mage/blob/master/LICENSE.txt) | Séparer le client, les éditions et le serveur de règles. Reproduire une situation depuis un état initial, utile pour tester des interactions. | L'implémentation de chaque carte et l'hébergement de parties arbitrées alourdiraient le MVP. |
| [Forge](https://github.com/Card-Forge/forge) · [GPL-3.0](https://github.com/Card-Forge/forge/blob/master/LICENSE) | Noyau de jeu partagé entre plusieurs interfaces. Modéliser le format séparément du paquet et de la stratégie de l'IA pour ouvrir la porte au limité. | Ni moteur ni scripts de cartes intégrés. Distribuer un logiciel dérivé peut entraîner des obligations de licence et de fourniture du code source. |
| [Cockatrice](https://cockatrice.github.io/) · [GPL-2.0](https://github.com/Cockatrice/Cockatrice) | Bibliothèques distinctes pour cartes, listes, protocole et serveur. Table libre, actions explicites et zones privées, avec contrôle des informations visibles par le serveur. | Pas de reprise du protocole ou du client natif. Les déplacements manuels ne garantissent pas une partie légale. |
| [Proliferate](https://github.com/cmiles7888/Proliferate/blob/main/README.md) · [GPL-3.0](https://github.com/cmiles7888/Proliferate) | Passer du deck à un lot de tests sur une version fixe. Séparer les paramètres des résultats et comparer les variantes. | La passerelle vers Forge et son IA restent hors périmètre. Une fréquence de bonnes mains ne prédit pas un taux de victoire. |
| [magic-the-gathering](https://github.com/VincenzoGalante/magic-the-gathering) · aucune licence explicite repérée à la racine | Le pipeline Scryfall sépare extraction, typage et vue la plus récente. Conserver l'horodatage des observations pour les graphiques. | Pas de réutilisation sans autorisation. Prefect, BigQuery et dbt sont excessifs pour un poste hors ligne. Aucun arbitrage de jeu. |
| [CubeShuffle](https://github.com/philipborg/CubeShuffle) · [AGPL-3.0](https://github.com/philipborg/CubeShuffle) | Groupes et piles physiques, distribution guidée. Rendre le mode de brassage explicite et testable. | Garder le tirage uniforme pour les probabilités. Ne pas importer son code, notamment pour un futur service réseau. |

Les licences indiquées sont celles identifiées à la racine. Vérifier les fichiers, dépendances et exceptions sur une révision précise avant toute intégration. Une licence logicielle ne couvre pas les illustrations.

### Choix d'architecture

Client web React/TypeScript adaptatif, ressources compilées avec esbuild et servies par le même processus Node que l'API HTTP. SQLite via node:sqlite (expérimental sous Node 22), transactions locales et clés étrangères. Installation web par manifeste. Après installation, le processus local suffit sans Internet. Un téléphone autonome demanderait un stockage embarqué et une réplication, à étudier avec le scan. Pas de compte, serveur distant, CDN ou synchronisation implicite.

- Domaine pur pour les règles de construction, les probabilités, les disponibilités et la conversion de prix. L'API valide les entrées et la couche SQLite garantit l'exclusivité des réservations.
- Catalogue local enrichissable. La syntaxe complète passe par la [recherche Scryfall](https://scryfall.com/docs/api/cards/search) sur action explicite. [Limites](https://scryfall.com/docs/api/rate-limits) de deux recherches par seconde, cache 24 h minimum, identification et temporisation sur 429. Pour une collection massive, prévoir un flux local de [données en vrac](https://scryfall.com/docs/api/bulk-data), sans requête par ligne.
- Prix en cents CAD. Taux USD/CAD fourni par l'utilisateur. Conserver les prix inconnus comme tels. Une source canadienne pourra fournir directement des cents.
- [Politique Wizards](https://company.wizards.com/en/legal/fancontentpolicy) et [conditions Scryfall](https://scryfall.com/docs/api) à revoir avant diffusion et avant le multijoueur. Gratuit, non officiel, attribution visible, identité graphique originale. Aucune image de carte officielle embarquée. Revoir séparément les droits pour tout simulateur public.

## 2. Modèle de données

Modèle logique cible. Une ligne de deck représente une carte demandée, même en l'absence de stock. Une affectation est facultative. Un exemplaire précis ne peut occuper qu'une place active, tous decks confondus. Une version conserve un instantané sans réserver à nouveau la collection.

```mermaid
erDiagram
  CARTE ||--o{ IMPRESSION : existe
  IMPRESSION ||--o{ EXEMPLAIRE : identifie
  EMPLACEMENT ||--o{ EXEMPLAIRE : range
  IMPRESSION ||--o{ PRIX : cote
  CARTE ||--o{ PLACE : demandee
  DECK ||--o{ PLACE : contient
  EXEMPLAIRE o|--o| PLACE : reserve
  DECK ||--o{ VERSION : fige
  VERSION ||--o{ PARTIE : teste
  LISTE ||--o{ ENTREE : regroupe
  CARTE ||--o{ ENTREE : souhaite
  EXEMPLAIRE o|--o{ ENTREE : propose
  EXEMPLAIRE ||--o{ PRET : concerne
  CARTE { int id PK
          string nom
          string oracle_id
          string legalites }
  IMPRESSION { string edition
               string numero
               string langue }
  EXEMPLAIRE { int id PK
               string finition
               string etat
               int achat_cad
               string notes }
  PRIX { int cents_cad
         string source
         datetime observation }
  PLACE { int id PK
          int exemplaire_id UK
          string zone }
  VERSION { int id PK
            datetime date
            string snapshot }
  PARTIE { int id PK
           string adversaire
           string resultat
           string notes }
```

Projection MVP simplifiée. Édition, numéro, langue et emplacement sont des attributs de l'exemplaire. L'estimation du catalogue sert de référence par nom pour les achats. Une estimation individuelle peut la remplacer pour la collection. Les cartes saisies hors ligne ont un nom normalisé et des métadonnées éventuellement inconnues. Les listes d'achats se déduisent des places. Versions, parties, prêts et autres listes sont des extensions futures. Avant réplication, introduire des identifiants globaux et une résolution explicite des conflits d'affectation.

## 3. Incréments et critères de sortie

1. **MVP local**. Tester les limites de construction, les prix et les calculs de main. Puis persister collection et decks, importer et exporter les CSV, rechercher, affecter et libérer les exemplaires. Vérifier hors ligne une carte demandée deux fois, un conflit entre decks et l'achat manquant. Les contrôles s'appuient sur les [formats](https://magic.wizards.com/en/formats) et les [données de légalité](https://scryfall.com/docs/api/cards), avec avertissement si inconnues.
2. **Solo**. Figer les versions, zones manuelles et journal d'actions annulables, mulligan de Londres, simulations reproductibles sur plusieurs milliers de mains. Comparer les fréquences aux distributions exactes puis intégrer les couleurs et le tour de jeu. Compléter sources de mana, rampe, substitutions et échanges de listes de decks.
3. **Table et suivi**. Serveur WebSocket autoritaire pour les déplacements et la confidentialité des mains, reprise après déconnexion, journal par version et matchup. Ajouter des règles par cas testés. Synchronisation PostgreSQL facultative.
4. **Assistance et budget**. Souhaits, échanges, prêts, adaptateurs de prix canadiens, plafond d'achats, propositions expliquées et adversaire simple. Étudier OCR et scan sur appareil, puis interface anglaise. Ne transmettre aucune collection à un service IA sans consentement.
