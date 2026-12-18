# Préparation de la reprise historique (W3)
La base historique ne dispose pas d'une preuve de validation exploitable par la nouvelle politique. Ne jamais copier le dump réel dans Git ou la CI. Faire une sauvegarde et une extraction autorisée, locale et chiffrée, puis produire un NDJSON UTF-8 (une ligne par association identifiée ; adapter la cardinalité après co-conception). Exemple fictif :

```json
{"legacyId":"Q-1","question":"Question synthétique","answer":"Réponse historique non vérifiée"}
{"legacyId":"Q-2","question":"Autre question","answer":null}
```
Seules les trois propriétés sont acceptées ; toute propriété de validation historique est rejetée. Les identifiants doivent être stables, uniques par extraction ; un alias de dataset non sensible est requis. Les lignes invalides, clés JSON dupliquées et textes hors limites bloquent le plan entier. Le rapport contient comptages, empreinte SHA-256, aucune question ni réponse. Les collisions potentielles sont signalées sans fusion ; la comparaison Unicode casefold est **un indicateur de revue**, pas la clé canonique .NET.

Simulation sans écriture (aucune IA, aucune base) :
```sh
python modern/migration/prepare_legacy.py --input /chemin/prive/export.ndjson --dataset historique-01
```

Pour générer un fichier préparé, préciser `--staging-output /chemin/prive/staging.ndjson`. Le dossier doit exister, être protégé et hors d'un arbre Git ; fichier non écrasé, droits locaux restrictifs dans la mesure permise par le système. Sur Windows vérifier explicitement les ACL du dossier. Les lignes contenant une réponse deviennent des **propositions en attente de vérification** ; les autres restent en attente humaine. Aucune ligne vérifiée et aucune modification de PostgreSQL. Fichiers limités à 64 Mio/100 000 lignes par lot ; sources plus volumineuses à segmenter avec réconciliation globale des identités.

## Suite nécessaire
Avant import réel : inventorier les tables MySQL et les usages, définir mapping/déduplication multi-lots et propriétaire des questions, maintenir provenance et correspondance legacyId -> ID moderne, gérer réponses multiples, créer un importateur transactionnel/idempotent et test de restauration. À valider en staging authentifié ; humain distinct approuve chaque proposition avec preuve, pas de promotion automatique. Conserver les anciens fichiers suivant une politique de rétention autorisée. Une extraction réelle n'a pas été fournie ni importée à ce stade.
