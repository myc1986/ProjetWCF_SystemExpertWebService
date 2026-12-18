# Architecture du moteur — incrément de démonstration
```mermaid
flowchart LR
    C[Client SDK] -->|HTTP local v1| P[ASP.NET Core]
    P --> D[Domaine APIQuestionnaireWebExpert]
    P --> R[IQuestionRepository]
    R --> I[Adaptateur mémoire de test]
    R -. à réaliser .-> B[(DB partagée)]
```
Le domaine ne dépend pas du stockage ni du transport. Serveur local uniquement; le stockage en mémoire est perdu au redémarrage. Pour la production : adaptateur relationnel durable, transactions et contraintes, identité OIDC, autorisations, TLS, observabilité OpenTelemetry, sauvegardes/RPO/RTO, réplicas/équilibrage. Tests de concurrence et migrations avant activation. Aucune certification ni capacité de production déclarée.
