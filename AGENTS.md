# VAYRON — référence du projet

Audit initial établi le 30 novembre 2026 à partir de `C:\Users\torzu\Desktop\vayron.zip`. Mise à jour le 1 décembre 2026 après réception de `C:\Users\torzu\Downloads\Nouveau dossier compressé.zip` : les sources applicatives et manifestes non sensibles ont été restaurés dans ce dossier. `.env`, `data/` (base SQLite/WAL), `.npm/`, `node_modules/` et `.npmrc` n’ont pas été copiés. Aucune archive n’a été modifiée. Le GameUserSettings.ini a ensuite été fourni et examiné sans recopier ses identifiants locaux dans le projet.

## Application Windows — état au 1 décembre 2026

Le projet desktop est sous `desktop/` : `Vayron.sln`, `Vayron.Desktop`, `Vayron.Core` et `Vayron.Core.Tests`. C’est une application C# native WinUI 3 / Windows App SDK, architecture MVVM (`CommunityToolkit.Mvvm`), ciblant .NET 10 et Windows 10.0.17763+. Les versions sont fixées dans les projets (Windows App SDK 2.7.0, toolkit 8.4.2, System.Management 10.0.15). Le SDK local utilisé est .NET 10.0.404.

### Modules et fonctionnalités réellement présentes

- `Vayron.Desktop` : tableau de bord sombre, navigation entre Vue d’ensemble, Énergie, Mémoire RAM, Processus et Fortnite, cartes de diagnostic et sélecteurs de volume fixe et de GPU. La sélection est conservée pendant le rafraîchissement matériel.
- `EnergyPage` + `PowerPlanService` : lit les plans renvoyés par `powercfg.exe`, permet de choisir un plan Windows existant, demande confirmation, mémorise le plan précédent avant changement, vérifie l’état effectif, permet un retour arrière VAYRON et affiche les dernières opérations dans un journal JSONL local. Les commandes sont lancées sans shell, les arguments sont passés séparément, les actions sont sérialisées par mutex local et le journal est borné. Aucun plan n’est créé/supprimé.
- `MemoryPage` + `MemoryInventoryService` : affiche les compteurs RAM système et tente de lire capacité, emplacement, fabricant, type et fréquences de chaque module via WMI ; les numéros de série ne sont pas demandés. Sur la machine de vérification, les 31,9 Go système sont lisibles mais WMI ne fournit pas le détail des modules ; cette absence est affichée sans inférer le nombre de barrettes, le dual channel ou les fréquences.
- `ProcessesPage` + `ProcessMonitorService` : liste en lecture seule les noms de processus, PID, mémoire de travail et CPU échantillonné sur deux lectures espacées d’environ 700 ms ; rafraîchissement périodique et tri par mémoire. Ne collecte ni utilisateur, ni chemin, ni arguments et n’arrête aucun processus. Les processus inaccessibles ou terminés pendant la lecture sont ignorés et comptabilisés. À l’observation UI, quelques processus utilisateur apparaissaient, et 2 processus protégés/inaccessibles étaient signalés comme ignorés.
- `Vayron.Core/Services/SystemSnapshotService.cs` : CPU échantillonné, mémoire, occupation du volume système, uptime et débit réseau agrégé. `HardwareInventoryService.cs` découvre volumes fixes et GPU via WMI ; l’énumération d’affichage Windows sert de repli quand WMI échoue. Elle donne un nom de GPU, pas sa charge, température ou VRAM. Sur la machine de vérification, le GPU affiché est AMD Radeon RX 6600 et un volume C: est détecté. L’inventaire réel dépend des pilotes et droits Windows.
- `FortniteIniParser` : lit/valide `GameUserSettings.ini` (limite 1 Mo, section requise) et n’affiche qu’une liste autorisée de clés non sensibles. Les identifiants de profil ne sont pas présentés.
- `FortniteConfigService` : détecte le fichier du profil Windows même si le chemin LocalAppData est redirigé en environnement empaqueté ; export avec vérification SHA-256 ; sauvegarde, import et restauration avec validation et copie de sécurité. Les opérations modifiant le fichier sont bloquées si le processus Fortnite est détecté. Les remplacements demandent confirmation UI. Le fichier personnel donné par l’utilisateur n’a pas été modifié.
- `Vayron.Core.Tests` contient 21 tests unitaires pour le parseur INI, les sauvegardes/restaurations sur fichiers temporaires, la sélection d’appareils, la résolution du chemin local, l’application/annulation de plan avec exécuteur simulé et la protection contre un changement externe, le calcul/cas incomplet d’inventaire RAM via une source simulée, et la normalisation/plafonnement des mesures CPU de processus. Les tests ne modifient ni le plan Windows ni la RAM réelle ; le service de processus est testé avec des valeurs simulées.

### État et limites

Le tableau de bord, les pages Fortnite, Énergie, Mémoire RAM et Processus ont été remaniés dans un style sombre cohérent, et le lancement visuel a été confirmé. L’état actuel reste un premier incrément du cahier des charges, pas encore le produit complet. La page Énergie est la première action système réelle ; une confirmation dans l’application est nécessaire avant son exécution. Les tests ont utilisé exclusivement un faux exécuteur ; aucun changement de plan réel ni aucune modification du fichier Fortnite n’a été effectué par les vérifications automatisées. Sur cette machine, le détail des modules RAM WMI est indisponible malgré la mesure système, donc la page signale cette limite. Le moniteur de processus est opérationnel, mais Windows peut refuser l’accès à des processus protégés ; ceux-ci ne sont pas forcés et sont exclus du relevé. Il manque notamment les températures/charges GPU, VRAM mesurée, détail des disques physiques/SMART, historique long, tests mémoire, profils, catalogue d’optimisations, guides BIOS, comptes/licences du client, intégration web/bot, installateur et publication. Il n’y a pas de catalogue de 5 000 optimisations réelles. La page Fortnite déclare explicitement que ses valeurs sont informatives et que ses réglages ne sont pas appliqués automatiquement.

La lecture WMI peut être indisponible ; l’application présente alors le repli et sa limite au lieu d’inventer des mesures. Les compteurs réseau sont agrégés à l’échelle des interfaces actives. Les opérations de sauvegarde/import/export/restauration n’ont été exercées que sur des données synthétiques au moyen des tests ; aucune écriture du fichier Fortnite de l’utilisateur n’a été faite. Le moteur Énergie ne fait confiance qu’aux GUID listés par Windows, sauvegarde le précédent avant la commande, vérifie `getactivescheme` et refuse l’annulation si le plan actif a été changé hors VAYRON.

### Lancement, compilation et tests

Depuis la racine du dépôt (nécessite SDK .NET 10 et accès à nuget.org pour la restauration) :

```powershell
dotnet restore desktop/Vayron.Core.Tests/Vayron.Core.Tests.csproj
dotnet test desktop/Vayron.Core.Tests/Vayron.Core.Tests.csproj
dotnet restore desktop/Vayron.Desktop/Vayron.Desktop.csproj
dotnet build desktop/Vayron.Desktop/Vayron.Desktop.csproj
winapp run desktop/Vayron.Desktop/Vayron.Desktop.csproj
```

Les restaurations par projet sont le chemin vérifié ; `dotnet restore desktop/Vayron.sln` n’a pas été fiable dans cette configuration. Le mode Debug est configuré pour le lancement local dépaqueté et autonome, sans dépendre d’un Developer Mode activé. Le paquet Release/installation et la signature ne sont pas encore validés. La compilation UI doit être relancée après toute modification XAML ; ce jalon a compilé avec 0 erreur et 29 avertissements `MVVMTK0045` dans des ViewModels à champs existants ; les nouveaux ViewModels ajoutés évitent ces avertissements. La dernière exécution de `dotnet test desktop/Vayron.Core.Tests/Vayron.Core.Tests.csproj --no-restore -v:minimal` a réussi : 21 tests, 0 échec. La page Processus a également été ouverte et ses relevés observés dans l’application. Le projet ne revendique pas le support AOT.

Les SDK, caches et journaux de travail de cette session résident dans `work/` (ignoré par git). `NuGet.Config` à la racine ne contient que la source nuget.org. Ne jamais archiver/committer `work/`, `.env`, bases, journaux, clés de licence ou fichier Fortnite personnel.

### Conventions et contraintes desktop

- Garder C#, WinUI 3, MVVM et la séparation Core/UI ; aucune logique métier ne doit être placée dans le XAML code-behind si elle peut être testée dans Core.
- Le diagnostic est en lecture seule. N’afficher que des mesures réellement obtenues ; signaler les compteurs indisponibles.
- L’inventaire doit garder les sélections utilisateur au rafraîchissement et prendre par défaut le volume système. Ne pas supposer qu’il n’existe qu’un GPU ou un disque.
- Ne jamais écrire dans `GameUserSettings.ini` quand Fortnite tourne. Valider format et emplacement, sauvegarder avant remplacement, vérifier chaque copie, demander confirmation et garder une voie de retour. N’exposer aucune donnée personnelle du fichier dans les logs/écrans.
- Toute optimisation système doit avoir description, compatibilité, niveau de risque, état avant/après, sauvegarde/rollback, confirmation et vérification. Pas de commandes arbitraires distantes ou de faux gains de performance. La gestion des plans d’alimentation ne change que le plan actif ; ne pas étendre silencieusement les modifications à d’autres paramètres Windows.
- Aucune installation, désactivation de service, changement registre/BIOS, paiement, upload ou connexion tierce sans consentement clair de l’utilisateur.
- Garder les textes UI en français, les chemins construits via APIs système et les fichiers texte en UTF-8. Éviter les secrets dans les journaux.

### Étapes recommandées

1. **P0 — robustesse et UX système** : traiter les erreurs de journal/permissions, valider la page Énergie sur plusieurs versions/locales Windows, comprendre pourquoi WMI ne retourne pas les modules RAM dans cet environnement, corriger la configuration de build solution et le warning VSTest.
2. **P1 — monitoring matériel réel** : diagnostiquer/fournir un repli fiable aux détails RAM WMI ; GPU usage/VRAM/température uniquement par API fiable du pilote ; disques physiques/SMART distincts des volumes logiques. Le moniteur de processus est implémenté en lecture seule, sans arrêt de processus.
3. **P1 — profils et persistance locale** : base locale versionnée pour profils, catalogue et historique ; sauvegardes/restaurations documentées.
4. **P2 — moteur d’optimisation** : actions documentées une par une, compatibles, réversibles, testées et confirmées. Commencer par des actions Windows faibles risques ; ne jamais présenter un tweak placebo comme optimisation.
5. **P2 — Fortnite et jeux** : détection réelle des jeux, suivi des processus, profils vérifiés et comparaison GameConfig ; garder les restrictions anti-cheat et la sauvegarde pré-écriture.
6. **P3 — intégrations et publication** : définir l’API/licence entre desktop et site après audit, gérer les comptes côté serveur, puis valider mises à jour, installateur signé et désinstallation en VM.
## Présentation générale

VAYRON est une application Node.js en processus unique réunissant un bot Discord, un site de vente de produits numériques et un panneau d’administration. Les données applicatives principales sont stockées dans SQLite. Supabase est optionnel pour les clés de licence et le stockage des images. PayPal est utilisé pour les paiements automatiques ; le virement bancaire et paysafecard sont validés manuellement par le staff.

Le dépôt fourni ne comprend pas l’application cliente qui consommerait les clés de licence. `supabase/schema.sql` fournit toutefois la fonction RPC de validation destinée à cette future application.

## Architecture constatée

Dans l’archive, les sources sont sous `vayron/` :

- `src/index.js` : point de démarrage ; initialise la configuration et SQLite, lance Express et connecte Discord.
- `src/config.js` : chargement de dotenv, variables d’environnement et valeurs par défaut.
- `src/db.js` : SQLite (`node:sqlite`), schéma et migrations simples.
- `src/bot/` : client Discord, enregistrement des commandes, interactions, planificateur et commandes (modération, tickets, annonces/messages, clés, tirages et mini-jeux).
- `src/web/` : serveur Express, OAuth Discord, sessions/CSRF, routes publiques et staff, services de commandes/paiement/upload/initialisation, vues EJS et ressources CSS/JS.
- `src/licenses.js`, `src/roles.js`, `src/permissions.js`, `src/logger.js`, `src/utils.js` : intégrations et logique partagées.
- `supabase/schema.sql` : table de licences protégée par RLS, RPC `redeem_license` et bucket public d’images.
- `data/` : répertoire créé au lancement ; base `vayron.db` et uploads locaux de secours. Aucun fichier de base n’était fourni dans l’archive.

Le paquet contient 54 fichiers hors dépendances (dont `.env`) et 4 316 entrées sous `node_modules/`. La copie examinée ici exclut ces dépendances et les valeurs de `.env`.

## Technologies et dépendances

- Node.js `>=22.13` (SQLite intégré `node:sqlite` ; CommonJS).
- `discord.js` 14, Express 4, EJS, `dotenv`, `cookie-parser`, `express-rate-limit`, Helmet et Multer.
- SQLite synchrone local avec journal WAL et clés étrangères activées.
- Supabase REST/Storage et PayPal Orders API v2 appelés directement avec `fetch` ; OAuth2 Discord pour la connexion au site.
- Aucun script de compilation, aucune dépendance front-end séparée et aucun script de test n’apparaissent dans `package.json`. Le seul script npm est `start`.

## Fonctionnalités effectivement implémentées

- **Bot Discord** : commandes d’application enregistrées pour le serveur configuré ; vérification des rôles côté exécution ; modération ban/kick/warn/tempban et casier ; levée planifiée des tempbans ; purge de messages et recréation confirmée d’un salon ; tickets privés avec fermeture/réouverture/transcript ; annonces, sondages, informations membres et ping ; mini-jeux ; giveaways persistés dans SQLite et terminés par le planificateur ; gestion des licences si Supabase est configuré.
- **Site** : pages d’accueil, boutique, fiches produit, FAQ, contact, checkout, page de commande et historique des commandes ; connexion Discord OAuth2 ; panneau staff avec dashboard, CRUD produits, commandes, clients et logs.
- **Paiement** : PayPal crée une commande puis capture et vérifie côté serveur le statut, le montant, la devise et l’identifiant de commande ; banque et paysafecard passent par une validation manuelle staff.
- **Livraison** : le prix est lu depuis la base au checkout ; commandes payées, statut de livraison, rôle Discord acheteur et message privé ; création idempotente prévue des clés par `order_id` côté Supabase ; révocation de clé au marquage d’un remboursement.
- **Sécurité déjà présente** : requêtes SQL paramétrées, échappement EJS par défaut, cookies HttpOnly/SameSite, contrôle CSRF sur les POST, rate limiting, Helmet/CSP, accès admin limité aux rôles OWNER/CO-OWNER revérifiés via Discord, vérification des signatures de format d’image, SVG refusé, limite d’upload 4 Mo et RLS sur la table des licences.

Ces constats décrivent l’implémentation statique des sources ; aucun service externe, compte Discord, paiement réel ou déploiement n’a été exécuté pendant l’audit.

## Fonctionnalités incomplètes ou conditionnelles

- Le client logiciel qui soumet une clé et un HWID à `redeem_license` n’est pas livré. La protection du HWID côté client est explicitement reconnue comme contournable.
- Licences et stockage Supabase ne fonctionnent que si URL et clé serveur sont configurées et si le schéma/bucket a été appliqué. Sans Supabase, les commandes `/key` et la création de licences échouent ou restent à réessayer.
- PayPal, le virement et paysafecard dépendent de leurs variables/configurations et de la configuration externe correcte. Les flux manuels nécessitent une intervention staff.
- Les images ont un repli sur le disque local, qui exige un stockage persistant en hébergement éphémère.
- Le formulaire Contact écrit le message dans les logs applicatifs/Discord configurés ; il n’envoie pas d’e-mail et ne crée pas de ticket automatiquement.
- Les trois produits de démonstration sont créés désactivés au premier démarrage ; nom, prix, contenu, image et activation nécessitent une configuration dans le panel.
- Le panneau de tickets est publié explicitement par `/ticketpanel`.
- Les mini-jeux de morpion sont conservés en mémoire et ne survivent pas à un redémarrage.

## Bugs, risques et incohérences à traiter

Constats issus de la lecture du code, non confirmés par exécution :

1. **Références de commande trop courtes** : `VAY-` suivi de six chiffres hexadécimaux ne donne que 24 bits et aucune unicité n’est imposée dans SQLite. Des doublons peuvent rendre ambiguë la validation manuelle d’un virement/paysafecard.
2. **État remboursé PayPal réactivable** : le retour PayPal peut appeler `settle()` sur une commande déjà marquée `refunded`; `markPaid()` refuse uniquement les commandes déjà `paid` et peut donc la remettre à `paid` si PayPal renvoie un paiement terminé.
3. **Livraison historique liée au produit courant** : la page commande lit `delivery_type` et `delivery_content` depuis le produit actuel. Une modification ou suppression du produit peut altérer ou faire disparaître la livraison achetée précédemment.
4. **Effacement du casier et tempbans** : `/clearsanction` débannit tout utilisateur ayant une sanction active sélectionnée, même si d’autres tempbans actifs existent pour le même utilisateur.
5. **Tirages concurrents** : terminaison manuelle et planificateur peuvent tenter de terminer simultanément un giveaway ; la mise à jour de statut ne conditionne pas l’état précédent.
6. **Hygiène du paquet** : `.npmrc` active `dangerously-allow-all-scripts=true`, ce qui autorise les scripts d’installation des dépendances ; `node_modules/` est inclus dans l’archive alors que `package-lock.json` permet de le reconstruire.
7. **Fichier de configuration sensible** : l’archive examinée contient un `.env` renseigné. Il n’est pas affiché dans cette analyse. Ne pas redistribuer l’archive ; si elle a été partagée hors d’un emplacement de confiance, renouveler les identifiants concernés. `.gitignore` ignore `.env`, mais pas explicitement les variantes `.env.*`.
8. **Configuration/documentation** : le README demande de copier `.env.example`, mais ce fichier est absent de l’archive. `.npmrc` autorise les scripts sans justification documentée.
9. **Gestion des erreurs de processus** : `src/index.js` journalise `uncaughtException` et continue le processus ; l’état après une exception non récupérée peut être incohérent.
10. **Fiabilité et observabilité** : pas de tests automatisés, pas de lint/typecheck, pas de CI ni de commande de migration dédiée constatés. Les contrôles sont surtout manuels ; les appels aux services externes n’ont pas de délais explicites.

Aucun fichier source manifestement inutilisé n’a pu être confirmé : les modules majeurs sont importés par les points d’entrée et les vues/ressources sont référencées. La présence de dépendances copiées dans `node_modules/` est redondante, mais elles ne sont pas des sources applicatives inutilisées. Aucun historique Git n’était inclus dans l’archive, donc l’état de suivi et les changements antérieurs sont inconnus.

## Services et flux de données

- **Discord** : bot Gateway + commandes REST, rôles Discord, tickets, journaux, messages privés, invitations et OAuth2 `identify`.
- **SQLite** : utilisateurs/sessions, produits, commandes, sanctions, tickets, giveaways et logs. Aucun accès à une base distante n’est constaté.
- **PayPal** : Orders API v2 ; le serveur crée puis capture le paiement et vérifie les valeurs de la capture.
- **Supabase** : clés licence via REST avec clé `service_role` serveur ; validation prévue par RPC pour le client futur ; images envoyées au bucket public `product-images` ou sur disque.
- **Banque/paysafecard** : aucune API de paiement ; instructions visibles à l’acheteur, réception vérifiée manuellement par le staff.
- Google Fonts et CDN Discord sont référencés par les pages web.

## Conventions de développement

- Garder le style CommonJS et les dossiers fonctionnels existants ; charger les paramètres via `src/config.js` plutôt que lire directement les variables ailleurs.
- Utiliser des requêtes SQLite préparées pour toute donnée dynamique et conserver les migrations rétrocompatibles dans `src/db.js`.
- Dans Express, protéger toute mutation POST avec le middleware CSRF global, vérifier l’autorisation côté serveur et valider/borner les entrées.
- Utiliser les vues EJS avec échappement `<%=` pour les données. Ne pas passer de contenu utilisateur à `<%-`.
- Dans les interactions Discord, vérifier le serveur et les rôles côté serveur ; limiter les mentions via `allowedMentions`.
- Préserver l’idempotence des opérations de paiement/livraison/licence et journaliser les actions staff sans écrire de secrets dans les logs.
- Écrire les fichiers texte en UTF-8. Les messages utilisateur du projet sont en français.

## Règles de sécurité

- Ne jamais afficher, copier dans les rapports, committer ou journaliser les valeurs de `.env`, tokens, clés OAuth/API, clé Supabase, identifiants PayPal ou coordonnées bancaires.
- Ne pas inclure `.env`, bases de données, journaux, uploads, clés de licence réelles, `node_modules/` ou données de production dans un commit ou une archive partagée.
- Garder la clé Supabase `service_role` exclusivement côté serveur ; la table des licences ne doit pas être rendue lisible directement au client. Le client de licence doit appeler seulement la RPC prévue avec une clé publique.
- Conserver CSRF, limites de débit, cookies sûrs en production, CSP, contrôle de rôle Discord et validation de fichiers ; ne pas faire confiance aux valeurs de prix ou d’autorisation provenant du navigateur.
- Ne pas valider manuellement un paiement sans preuve indépendante de réception ; le statut administrateur ne remplace pas un remboursement réel côté prestataire.
- Limiter les permissions du bot au strict nécessaire et placer son rôle au bon niveau. Utiliser HTTPS en production et un volume persistant pour SQLite et les uploads locaux.
- Éviter d’autoriser globalement les scripts de lifecycle npm ; contrôler toute nouvelle dépendance avant installation.

## Lancement, tests et compilation

Depuis le dossier `vayron/` contenant `package.json` :

1. Installer Node.js 22.13 ou supérieur.
2. Créer/configurer `.env` manuellement : aucun `.env.example` n’est inclus dans l’archive. Les noms attendus sont définis dans `src/config.js` ; ne jamais publier leurs valeurs.
3. `npm install`
4. Pour les licences/images Supabase, exécuter `supabase/schema.sql` dans le projet Supabase. Configurer les identifiants Discord et redirections OAuth2 conformément au README.
5. `npm start`

Il n’existe pas de script de compilation ni de script de test dans `package.json`. L’analyse de référence n’a exécuté ni installation, ni application, ni test, ni paiement ; toute validation ultérieure doit se faire en environnement de développement avec des identifiants sandbox et une base de test. Pour la production, configurer `NODE_ENV=production`, `BASE_URL` HTTPS, le port fourni par l’hébergeur, un volume persistant et des sauvegardes de `data/vayron.db`.

## Contraintes pour les modifications futures

- Ne pas considérer le README comme preuve de fonctionnement : vérifier le code et tester séparément chaque intégration dans un environnement contrôlé.
- Ne pas modifier les schémas Supabase/SQLite ou les états de commande sans migrations compatibles et stratégie de reprise des données.
- Ne pas casser les noms de variables/configuration, les commandes Discord, les `customId` de composants, les URLs OAuth, les routes web ni les statuts attendus par les vues.
- Ne pas stocker de données de carte ou de codes de paiement manuels. PayPal doit rester la source de vérité pour son flux.
- Ne pas ajouter de secret par défaut, ne pas introduire d’endpoint qui expose la clé serveur Supabase et ne pas inclure de dépendances installées dans les livrables.
- Avant toute modification opérationnelle, travailler sur une copie de la source extraite et protéger une sauvegarde de la base réelle.

## Prochaines étapes recommandées

### P0 — Sécurité et intégrité des paiements

- Retirer `.env` et `node_modules/` des archives/versionnements ; vérifier les destinataires de toute archive précédente et renouveler les identifiants si nécessaire.
- Remplacer la référence courte par une référence aléatoire plus longue, avec contrainte UNIQUE et gestion de collision.
- Empêcher toute transition `refunded -> paid` et rendre les transitions de paiement explicites et atomiques.
- Retirer `dangerously-allow-all-scripts=true` ou documenter/autoriser uniquement les paquets nécessaires.

### P1 — Fiabilité des commandes et livraisons

- Figurer un instantané des informations de livraison dans la commande à l’achat afin que les modifications/suppressions de produits ne changent pas les commandes passées.
- Corriger la suppression du casier lorsque plusieurs sanctions actives/tempbans sont présentes ; vérifier aussi les courses concurrentes de fin de giveaway.
- Ajouter des délais/reprises bornés aux appels Discord, PayPal et Supabase, et traiter proprement les arrêts après exception fatale.
- Fournir un `.env.example` sans valeur secrète et actualiser le README pour correspondre aux fichiers réellement livrés.

### P2 — Vérification et exploitation

- Ajouter des tests automatisés unitaires et d’intégration couvrant autorisations, CSRF, commandes, états PayPal, remboursements, livraisons, licences et migrations SQLite.
- Ajouter lint/typecheck/CI et une migration/version de schéma explicite ; documenter les procédures de sauvegarde/restauration.
- Définir si Contact doit notifier une équipe (salon Discord ou e-mail) et rendre le comportement/texte explicite.
- Développer puis auditer l’application cliente de licences, notamment la génération HWID et les limites de la vérification uniquement côté client.

## État complémentaire de l’application desktop (2 décembre 2026)

Le dépôt contient maintenant `desktop/Vayron.sln`, une application Windows WinUI 3 en .NET 10, organisée en `Vayron.Core` (services et modèles), `Vayron.Desktop` (interface et view models) et `Vayron.Core.Tests` (tests MSTest). L’interface utilise une navigation sombre avec accent bleu, dans l’esprit d’un tableau de bord gaming. Elle a été réorganisée autour du tableau de bord, des optimisations, du matériel, des jeux, des profils, de Fortnite et de la licence. Il s’agit d’une direction visuelle propre à VAYRON ; aucun élément graphique propriétaire FPS Doctor n’est inclus.

Fonctions desktop dont une implémentation est présente dans le code : mesures Windows du CPU/RAM/réseau/stockage avec sélection de GPU et de volume ; liste de processus ; lecture des plans d’alimentation et création/activation réversible d’un plan `VAYRON OPTIMIZER | Performance` ; inventaire mémoire ; découverte des jeux Steam/Epic ; application directe d’un INI Fortnite choisi après sauvegarde vérifiée ; profils utilisateur ; catalogue de 30 fiches dont 8 actions HKCU réversibles et 22 guides ; page Tout-en-un pour les réglages réellement exécutables à faible risque ; historique local ; console CMD intégrée à l’application ; écran de clé obligatoire à l’ouverture et verrouillage des autres pages tant que la validation serveur échoue/expire. La route desktop du serveur vérifie aussi le rôle client Discord de l’utilisateur associé à la clé avant d’autoriser l’accès. Les changements classés Modéré ou plus créent d’abord un point de restauration Windows via élévation UAC et sont bloqués si la création échoue ou est refusée.

Ne pas présenter comme terminés : inventaire GPU avancé (température/fréquence/VRAM), test mémoire (VAYRON ouvre `mdsched.exe`), réglages BIOS (guides seulement), télémétrie FPS en jeu, garantie de gain, updater, installateur de production et création de compte Discord depuis l’application desktop. La vérification du rôle utilise le compte Discord déjà associé à la clé Supabase par le serveur ; aucun flux de connexion OAuth natif séparé n’est encore implémenté. Le bouton d’aide ouvre Discord avec l’identifiant fourni, mais le routage exact vers le salon nécessite de confirmer qu’il s’agit du serveur ou de fournir aussi l’identifiant du serveur si c’est un salon. Le client de licence nécessite un site accessible en HTTPS, la route serveur déployée et le schéma `supabase/schema.sql` appliqué. L’application refuse d’envoyer clé et empreinte vers l’adresse HTTP publique actuellement utilisée. La mise à jour SQL doit être examinée et testée sur une instance de développement avant production.

### Développement desktop

- Cible actuelle : Windows 10.0.17763 minimum, .NET 10, WinUI 3 / Windows App SDK, C# nullable et MVVM Toolkit. Ouvrir `desktop/Vayron.sln` dans Visual Studio ou lancer `dotnet run --project desktop/Vayron.Desktop` sur Windows avec le SDK .NET adéquat.
- Tests : `dotnet test desktop/Vayron.sln` ; certaines fonctions Windows (registre, WMI, plans d’alimentation, WinUI et découverte de vrais jeux) demandent une validation manuelle sur une machine de développement.
- Publication : profils x64 et ARM64 dans `desktop/Vayron.Desktop/Properties/PublishProfiles`. Aucun installateur signé ou pipeline updater ne doit être considéré livré sans artefact de publication et essai de mise à jour.
- Toute action système doit rester opt-in, expliquer son effet et son risque, sauvegarder l’état antérieur, vérifier le résultat et proposer une restauration protégée contre les changements externes. Ne jamais désactiver Defender, Windows Update, le pare-feu, les services essentiels ou les protections anti-triche. Aucun réglage Fortnite ne doit être modifié pendant que le jeu est en cours ; conserver et offrir une restauration du fichier d’origine.
- Toute action desktop d’un risque supérieur à Faible doit créer un point de restauration Windows avant la première écriture et s’arrêter si Windows refuse ou ne confirme pas sa création. Ne jamais ignorer l’échec d’élévation UAC ou prétendre qu’un point a été créé sans succès confirmé.
- La console CMD intégrée est un véritable processus `cmd.exe` caché et interactif sous les droits courants, sans élévation automatique. Elle peut exécuter des commandes arbitraires comme une invite normale ; ne jamais passer une commande provenant du réseau à ce processus.
- Toute sélection de disque/GPU doit viser le périphérique réellement choisi et être conservée au rafraîchissement. Ne jamais simuler les valeurs de télémétrie indisponibles.
- Ne pas utiliser le vrai compte PayPal, de vraies clés, ni le vrai Supabase pour les essais. Aucun secret serveur ne doit entrer dans le client desktop.

### État de validation au 2 décembre 2026

Une compilation WinUI x64 intermédiaire a réussi avec .NET 10.0.404 en sortie isolée (`desktop/Vayron.Desktop/work/vayron-build/bin`) pour éviter d’écraser des DLL utilisées par l’instance VAYRON déjà ouverte. Un contrôle `node --check src/web/routes/desktop-api.js` a réussi avant les dernières modifications de réponse `ticket_url`. Les changements les plus récents du client de licence, de la console CMD et du point de restauration n’ont pas pu être recompilés : le lanceur Windows a échoué avant ouverture du shell (`CreateProcessSecurityEnvironment`, HRESULT `0x8007000A`). Le build précédent signalait des avertissements de nullabilité et AOT. Aucun test MSTest, test d’intégration Supabase/Discord, essai d’élévation UAC ni parcours visuel n’a été exécuté.

