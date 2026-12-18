# Banc d'essai IA local
Le banc d'essai utilise uniquement un endpoint loopback sans redirection ni proxy et des cas de test artificiels. Exemple (adapter au modèle effectivement installé) :
```sh
python modern/benchmark/evaluate.py --endpoint http://127.0.0.1:11434/v1/chat/completions --model NOM_DU_MODELE --output benchmark.json
```
Il utilise la consigne du serveur et mesure précision, abstention sur inconnus, faux positifs, erreurs, p95 latence, medianes des tokens et coût estimé facultatif en EUR à partir des prix fournis. En l'absence de compteurs fournisseur, les métriques tokens restent nulles (pas d'estimation inventée). Le rapport ne qualifie jamais automatiquement le modèle : corpus pilote insuffisant; poursuivre avec un corpus représentatif multilingue et autorisé, tests négatifs/sécurité/revue humaine. Comparer plusieurs modèles et reporter les métriques validées dans le catalogue, avec date de péremption. Les modèles externes ne sont pas benchmarkés par cet outil et doivent faire l'objet d'une autorisation et d'un budget distincts. Aucune dépense externe par défaut. Les tests intégrés reposent sur un serveur simulé.
