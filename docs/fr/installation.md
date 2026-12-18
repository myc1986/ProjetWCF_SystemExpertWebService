# Installation de la démonstration
SDK 11.0.101; cloner les trois dépôts dans un dossier parent commun, sélectionner les SHA Domaine bbbd91b2a96750eb3791c5c45a48e4a37425dbda et SDK 4d5e84e28bf345843e428917a33266e87aaf7b73.
Depuis ProjetWCF_SystemExpertWebService :
```sh
dotnet build modern/src/Expert.Server -c Release
dotnet run --project modern/tests/Expert.Server.Tests -c Release
python modern/tests/smoke.py
```
Lancer avec ASPNETCORE_ENVIRONMENT=Development, `dotnet run --project modern/src/Expert.Server`. Port 5080 loopback. Windows PowerShell : `$env:ASPNETCORE_ENVIRONMENT='Development'`. Ne jamais exposer ce prototype ni charger de données réelles. En production, artefacts OCI et packages signés par plateforme, à réaliser après la persistance et la sécurité.
