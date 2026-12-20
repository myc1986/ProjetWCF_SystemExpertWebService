# Revue humaine historique — contrat proposé

La revue porte sur une proposition de staging identifiée par UUID et empreinte de contenu. Elle ne modifie pas les données sources. Une réponse absente reste en attente humaine.

## Invariants

- Identité stable issue du mécanisme d'authentification validé, jamais d'un champ fourni par le client.
- Autorisation sur la ressource et séparation entre auteur de proposition et réviseur.
- Décision explicite : accepter, rejeter ou demander correction. Une correction crée une nouvelle proposition à revoir.
- Une décision référence la version exacte du contenu; une modification concurrente invalide la décision obsolète.
- Transaction atomique pour décision et audit; aucun passage automatique dans la base applicative.
- Audit minimal : identifiants internes, version, décision, acteur, date UTC; pas de texte historique dans les logs.

## Recette préalable à toute activation

| Cas | Attendu |
|---|---|
| Acteur non authentifié | Refus |
| Acteur sans droit sur la ressource | Refus |
| Auteur tentant sa propre approbation | Refus |
| Version obsolète ou deux décisions concurrentes | Une seule décision valide, conflit explicite |
| Réponse absente | Pas d'approbation |
| Échec de l'audit | Annulation de la transaction |
| Rejeu de décision | Aucun doublon |
| Correction | Nouvelle revue obligatoire |

Dépendances : ADR identité, politique de propriété et rétention, rapprochement inter-lots. Ce contrat est une proposition de conception, pas une fonctionnalité implémentée ni une autorisation de migration réelle.
