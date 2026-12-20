# Expert — Feuille de route ProjetWCF_SystemExpertWebService
**Base : master; Dev pointe vers le même SHA au contrôle.** Le dépôt contient un HTTP handler ASP.NET ancien, ressources Question/Reponse, EF5 et base MySQL historique. Rôle cible : application métier / persistance durable, API de service.
## Audit statique
- P0 : .NET Framework 4.5.1, Entity Framework 5.0, Newtonsoft.Json 6.0.8, jQuery 2.1.3, binaires NuGet versionnés; build et audit dépendances non démontrés.
- P0 : représentation HTML manuelle et erreurs trop détaillées; configuration de développement à durcir, chaîne de connexion à externaliser, droits de base à vérifier; traitement des méthodes/ressources inconnues à standardiser.
- P1 : négociation de contenu fragile (null, formats, qualité), statut HTTP et longueur du contenu à vérifier, liens dépendants du contexte HTTP, sérialisation et formats divergents.
- P1 : accès DB imbriqué dans la couche HTTP et entités générées; vérifier transactions, cardinalité, concurrence et intégrité des questions/réponses. Dump historique ne constitue pas un jeu de données de production vérifié.
## Lots
1. W0 — Audit reproductible : inventaire des endpoints, migrations, données et usages de format. Co-conception cardinalité + règles d'inférence, menace STRIDE, modèle de données et ADR. Preuve : inventaire et données de test synthétiques, aucune donnée réelle dans CI.
2. W1 — Tests de caractérisation des anomalies (format Accept, ressource/méthode inconnue, erreurs, Unicode, CRUD absent, XSS encodage). Créer solution moderne Domain/Application/Infrastructure/Api en .NET 11. Dépend W0; compilation trois OS, reproduction rouge et correction verte.
3. W2 — Domaine Question/Reponse et ports repository; persistance transactionnelle EF Core selon DB retenue. Endpoints HTTP versionnés, mapping erreurs et DTO. Dépend W1/G2; preuve : tests unitaires et intégration vraie DB, contraintes FK, identifiants stables, concurrence et redémarrage.
4. W3 — Migration historique : import en staging, table d'identifiants, intégrité, sauvegarde/rollback; formats SOAP/HTML/XML/CSV explicitement retenus via adaptateurs. Dépend W2; comptages et fixtures validés.
5. W4 — Autorisation par objet, modèle de menaces, requêtes paramétrées, TLS, limites et télémétrie sans contenu sensible. Dépend ADR identité et W2; tests 401/403/429, DAST, audits.
6. W5 — Conteneurs non-root, scalable sans état, probes readiness/liveness, pool DB, backups, réplicas et restauration; tests k6, SLO/RPO/RTO validés. Dépend W3/W4; aucun déploiement production sans approval.
## Règles communes (Definition of Done)
- Co-conception : atelier métier et UX, parcours et règles métier documentés, maquettes accessibles testées avec utilisateurs, validation des critères avant développement. ADR versionné pour toute décision structurante.
- Agile : sprints de deux semaines proposés, backlog priorisé P0 (blocage/sécurité), P1 (fonctionnalité), P2 (optimisation), démo et rétro. Aucune durée de livraison garantie avant estimation.
- PDCA par anomalie : Plan (reproduire, impact, hypothèse, test rouge), Do (correctif minimal), Check (tests verts, preuve CI, métriques), Act (refactor, prévention, documentation).
- Clean Architecture : Domain sans dépendance d'infrastructure; Application dépend du domaine; Infrastructure et Présentation implémentent les ports; composition à la racine. SOLID, DRY sans abstraction prématurée. Revue obligatoire.
- .NET 11 stable, SDK 11.0.101, runtime 11.0.1 au 17/12/2026; global.json sans préversion, correctifs mensuels, réévaluation du support. Référence : https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core.
- CI par PR et push : restore verrouillé, format/analyseurs, build warnings-as-errors, tests unitaires/intégration/contrat, couverture (cible initiale 80% lignes métier nouvelles, revue des cas critiques), SAST, SCA, secrets, SBOM, artefacts immuables; pas de fusion si échec. TDD red-green-refactor et preuve du test de régression.
- CD : build reproductible, signature/provenance, staging isolé, smoke tests, validation humaine production, déploiement progressif et rollback vérifié. Aucun déploiement réel ni publication store avant autorisation et comptes/signatures disponibles.
- Sécurité : modèle de menace STRIDE et registre des risques, moindre privilège, authentification/autorisation à définir en co-conception, données minimisées, audit sans données sensibles, TLS, validation/encodage, secrets hors Git, remédiation des dépendances, audit indépendant. Pas de conformité certifiée implicite. Ne pas publier de détails de secrets ou de reproduction d'exploits dans les issues publiques.
- Scalabilité verticale : profilage, CPU/mémoire, index, quotas. Horizontale : processus web sans état, données durables partagées, réplicas + équilibrage, tests de concurrence, limites et timeouts; objectifs p95, débit et disponibilité à fixer avec le métier.
- Chaque lot ci-dessous doit être découpé en PR courtes, vérifié par CI et accepté après démonstration.
## Coordination
Global (proposé) : https://github.com/myc1986/APIWebServiceSystemExpertCSharp/blob/expert/roadmap-modernisation/tasks/roadmap-global.md

## Actualisation 18/12/2026
W1/W2 : socle .NET 11, tests trois OS et PostgreSQL, provenance IA stricte, budget zéro, secours humain et réexamen vérifié validés en démonstration. W3 : préparation hors ligne des exports existants mise en place, données fictives uniquement; import transactionnel, extraction réelle et revue restent ouverts. W4/W5 : bloquants avant tout déploiement (identité, propriété des ressources, audit, TLS, tests de charge et restauration). La nouvelle CI du dépôt central n'autorise aucun passage en production.

## W3 — répétition du 20 décembre 2026
Import transactionnel synthétique, rejeu, réconciliation et restauration locale testés.
Voir [la procédure et ses limites](../docs/fr/migration-historique.md).
MySQL natif, CI PostgreSQL 18, identité, revue et migration réelle restent ouverts.
