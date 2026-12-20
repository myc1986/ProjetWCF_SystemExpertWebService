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

## Répétition W3 sur données fictives

Le modèle de stockage de `ProjetAppWCF_Interface2037/SystemExpert.edmx` relie
`questions.question_id` à zéro ou plusieurs `reponses.question_fid`.
Les deux contenus ont une limite historique de 500 caractères. Aucune colonne
n’établit l’identité du demandeur ni une validation humaine. Le script
`modern/migration/export_mysql.sql` ordonne les associations par identifiants
et conserve chaque réponse sous la clé q:<question_id>:r:<reponse_id> (suffixe
none si absente). Une réponse orpheline invalide le lot. Rapprocher le total
avec le nombre de réponses plus le nombre de questions sans réponse.
Tester sur un instantané MySQL fictif cohérent en lecture seule, avec le client
en UTF-8, sans en-tête et sans échappement supplémentaire. Les tests SQLite
vérifient la logique relationnelle, sans garantir la compatibilité MySQL native.

### Importer et rapprocher

Depuis modern/migration, dans un environnement Python isolé avec PostgreSQL local
jetable dédié, base et rôle expert_test, mot de passe de test fourni via libpq.
Le serveur et son journal doivent rester isolés. Utiliser uniquement des données
synthétiques hors Git. Le préfixe du lot ne garantit pas la nature du contenu.

```sh
python -m pip install -r requirements-staging.txt
export PGHOST=127.0.0.1 EXPERT_STAGING_TEST=1
python -m unittest discover -v
python stage_postgres.py --input /chemin/prive/export.ndjson --dataset synthetic-01
python stage_postgres.py --input /chemin/prive/export.ndjson --dataset synthetic-01 --apply
```

La commande relit l’export original avec prepare_legacy. Le premier passage
écrit puis annule la transaction. Le second conserve le lot. COPY dans un schéma
séparé permet de vérifier les contraintes PostgreSQL réelles à faible coût.
Un simple fichier ne permettait pas de tester transactions et concurrence.
Écrire dans expert_question aurait perdu les réponses multiples et mélangé
l’historique non approuvé aux demandes courantes. Aucun accès à cette table.

Un lot possède une empreinte sur les octets source. Le rejeu compare chaque
champ issu de l’export et conserve les UUID de staging. Une divergence bloque
la transaction. Les imports sont sérialisés, avec délai de verrouillage de 5 s.
Un UUID de staging ne vaut ni identité utilisateur ni identifiant métier final.
Aucune fusion entre lots ni validation automatique.

### Retour arrière et preuve locale du 20 décembre 2026

Avant une répétition, sauvegarder la base jetable avec pg_dump -Fc. Restaurer
avec pg_restore --exit-on-error --single-transaction dans une seconde base vide.
Comparer les lignes triées par dataset et line_no, UUID compris, et les totaux
par état avant toute bascule. En cas d’écart, conserver la précédente base intacte
et isoler la nouvelle. Ne jamais écraser la seule copie.

PostgreSQL 16.2, Python 3.12 et psycopg 3.3.10 ont permis de tester l’échec en
cours de copie, le rejeu concurrent et les altérations. Un lot de 100 000 lignes
a été importé, sauvegardé (schéma expert_staging), restauré dans expert_restore
et comparé octet par octet sur la table item. 50 000 lignes par état, aucune
approbation, rejeu sans nouvelle insertion. La CI PostgreSQL 18 reste à confirmer.

Avant reprise réelle, vérifier le schéma MySQL déployé, autoriser l’extraction,
définir propriété, confidentialité, rétention, dédoublonnage inter-lots et
revue par une personne distincte avec trace de la décision. Le passage dans
la base applicative reste bloqué.
