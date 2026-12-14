# Portal AI Host : guide de l'utilisateur

Portal AI Host fait tourner un modèle d'IA sur votre PC et le partage avec vos applications Portal. Vos questions et vos
fichiers restent sur vos propres machines. Ce guide décrit chaque partie de l'application, à quoi servent ses paramètres et quoi faire quand quelque chose ne fonctionne pas.

Les endroits où une image doit être placée sont signalés par `[screenshot: ...]`.

## Ce que comprend la version Store

- Téléchargez et exécutez des modèles de conversation et de texte sur votre PC, avec un budget mémoire et un emplacement (carte graphique, mémoire ou processeur).
- Partagez-les avec les applications Portal de ce PC, avec une invite d'autorisation pour chaque application.
- Un onglet HomeLab qui vérifie si vos serveurs et appareils domestiques répondent, et une page Applications pour les applications compagnon Portal.
- Jumelez d'autres appareils de votre réseau domestique et utilisez les modèles de ce PC depuis un ordinateur portable.
- Page Appareils : mettez un appareil en pause, définissez des limites quotidiennes, des heures calmes, les modèles qu'il peut utiliser, le mode jeu.
- Deux modèles à la fois pour un appareil de confiance.
- Notifications, rapports d'erreur (activés par défaut, désactivables) et vos données conservées sur vos propres machines.

- Création d'images et de vidéos, export MP4 et assemblage de séquences, agrandissement de vidéos, sur les PC Intel et AMD (x64).
- Voix : transcription vocale, réponses parlées et nouvelle voix créée à partir d'un court enregistrement, uniquement si la personne a donné son accord.
  Les voix nécessitent un PC Intel ou AMD (x64).
- La clé d'accès au relais (section 13), maintenant que le service relais est mis à jour.

**Pas encore sur les PC Arm :** création d'images et de vidéos, outils vidéo et voix. La conversation et le partage de modèles fonctionnent comme sur n'importe quel PC.
Le son dans les vidéos MP4 utilise l'encodeur audio fourni avec Windows ; si votre PC ne l'a pas, ajoutez le Windows Media
Feature Pack dans Paramètres > Système > Fonctionnalités facultatives.

**Recherche dans les bibliothèques photo par sens :** les applications qui utilisent le Host peuvent lui demander de décrire des images et des mots dans un espace partagé, ce qui permet de chercher dans une bibliothèque photo selon ce qu'il y a sur les photos, dans plusieurs langues. Tout cela se passe uniquement sur ce PC et nécessite un PC Intel ou AMD (x64).

## Sommaire

1. [Démarrage rapide](#1-démarrage-rapide)
2. [Configuration requise, installation, mise à jour, désinstallation](#2-configuration-requise-installation-mise-à-jour-désinstallation)
3. [Se repérer dans l'application](#3-se-repérer-dans-lapplication)
4. [Modèles](#4-modèles)
5. [Applications et autorisations](#5-applications-et-autorisations)
6. [Essayer](#6-essayer)
7. [Paramètres de performances](#7-paramètres-de-performances)
8. [Notifications](#8-notifications)
9. [Permettre à d’autres appareils d’utiliser l’IA de ce PC](#9-permettre-à-dautres-appareils-dutiliser-lia-de-ce-pc)
10. [Appareils sur ce PC](#10-appareils-sur-ce-pc)
11. [Contrôle des modèles et deux modèles à la fois](#11-contrôle-des-modèles-et-deux-modèles-à-la-fois)
12. [Utiliser votre PC à la maison depuis un portable (mode client)](#12-utiliser-votre-pc-à-la-maison-depuis-un-portable-mode-client)
13. [Hors de chez vous : le relais et la clé d’accès au relais](#13-hors-de-chez-vous--le-relais-et-la-clé-daccès-au-relais)
14. [Confidentialité et rapports d’incident](#14-confidentialité-et-rapports-dincident)
15. [Où vos données sont stockées, sauvegarde et suppression](#15-où-vos-données-sont-stockées-sauvegarde-et-suppression)
16. [Raccourcis clavier](#16-raccourcis-clavier)
17. [Dépannage et FAQ](#17-dépannage-et-faq)
18. [Ce qui arrive plus tard](#18-ce-qui-arrive-plus-tard)
19. [Assistance](#19-assistance)

---

## 1. Démarrage rapide

1. Installez Portal AI Host depuis le Microsoft Store, puis ouvrez-le.
2. La fenêtre de bienvenue vérifie votre PC (mémoire, carte graphique, espace disque libre) et recommande un modèle. Choisissez
   **Démarrer avec les paramètres recommandés**, ou **Télécharger** pour choisir le modèle vous-même. **Choisir plus tard** passe cette étape.
3. Cherchez l’icône de la barre d’état près de l’horloge. Portal AI Host y attend, discrètement. Cliquez dessus pour un aperçu rapide de l’état.
4. Ouvrez **Essayer** et posez une question courte pour vérifier que le modèle fonctionne.
5. La première fois qu’une application Portal veut utiliser l’IA, une invite vous demande de l’autoriser ou de la refuser.

[screenshot: la fenêtre de bienvenue avec le modèle recommandé]

Sur un portable, si vous préférez utiliser l’IA de votre PC à la maison, choisissez **Utiliser mon PC à la maison** dans la fenêtre de bienvenue. Voir
[la section 12](#12-utiliser-votre-pc-à-la-maison-depuis-un-portable-mode-client).

**Gratuit ou payant :** Portal AI Host est gratuit. Aucune fonctionnalité de ce guide ne nécessite de compte, de connexion ou d’achat.

---

## 2. Configuration requise, installation, mise à jour, désinstallation

### Prérequis

| | Minimum | Recommandé |
|---|---|---|
| Windows | Windows 11 (21H2, build 22000) ou version ultérieure, x64 ou Arm64 | Identique |
| Mémoire | 8 GB | 16 GB ou plus (32 GB ou plus pour les gros modèles) |
| Graphismes | Aucun (le modèle fonctionne alors sur le processeur, ce qui est plus lent) | Une Carte graphique Vulkan avec 8 GB de mémoire vidéo ou plus (AMD, NVIDIA ou Intel) |
| Espace disque libre | 5 GB | 25 GB |

Les modèles pèsent de 2 à 20 GB chacun. Les PC Arm64 font tourner le modèle sur le processeur. Une connexion Internet ne sert qu'à télécharger
les modèles et au relais ; une fois le modèle sur votre PC, il fonctionne hors ligne.

### Installer

Installez l'application depuis le Microsoft Store. Rien d'autre n'est nécessaire : pas de Python, pas de ligne de commande, pas d'autre logiciel. Le moteur d'IA
fait partie de l'application.

### Démarrer avec Windows

**Paramètres > Général > Démarrer avec Windows** (désactivé par défaut, à l'exception de la fenêtre de bienvenue « Démarrer avec les paramètres recommandés », qui l'active).
Lorsqu'il est activé, Portal AI Host attend dans la zone de notification dès que vous vous connectez, pour que les applications puissent s'en servir tout de suite.
- Si l'indicateur précise qu'il n'est disponible que dans l'application installée, vous utilisez une copie de développement.
- Si vous l'avez désactivé dans le Gestionnaire des tâches (Applications de démarrage), réactivez-le là-bas.
- Si votre organisation le définit, l'indicateur est verrouillé.

### Mettre à jour

Le Microsoft Store met l'application à jour. Après une mise à jour, **Nouveautés** s'ouvre une fois. Vous pouvez le rouvrir depuis le menu de l'application.
Les modèles restent là où ils sont, quelle que soit la mise à jour.

### Désinstaller

Retirez l'application dans **Paramètres de Windows > Applications**. Les modèles du dossier par défaut sont stockés dans les données de l'application elle-même et sont
supprimés avec elle. Un dossier de modèles personnalisé que vous avez choisi n'est pas touché. Consultez la
[section 15](#15-où-vos-données-sont-stockées-sauvegarde-et-suppression) avant de désinstaller si vous voulez conserver quoi que ce soit.

---

## 3. Se repérer dans l'application

Le côté gauche liste ces pages. Quand la fenêtre est étroite, la liste se replie derrière le bouton de menu.

| Page | À quoi elle sert | Raccourci |
|---|---|---|
| Accueil | État, le modèle actif, l'utilisation de la mémoire, l'application qui utilise l'IA en ce moment | Ctrl+1 |
| Modèles | Télécharger, utiliser et supprimer des modèles. Deux onglets : **Modèles** et **Téléchargements** | Ctrl+2 |
| Appareils et applications | Autoriser ou supprimer les applications Portal, les mettre en pause, définir leur priorité | Ctrl+3 |
| Appareils de ce PC | Les ordinateurs portables et les téléphones associés à ce PC (voir [section 10](#10-appareils-sur-ce-pc)) | Ctrl+4 |
| Essayer | Poser une courte question au modèle | Ctrl+5 |
| HomeLab | Mes serveurs domestiques sont-ils en ligne ? (voir [HomeLab](#homelab--mes-services-à-la-maison-répondent-ils-)) | |
| Applications | Trouver et ouvrir les applications compagnes Portal qui fonctionnent avec le Host | |
| Paramètres | Tout ce qui est configurable | Ctrl+, |
| À propos | Version, licences et commentaires | F1 |

Le menu de l'application contient Paramètres, Raccourcis clavier, Nouveautés et À propos.

**Onglet Téléchargements.** Les modèles que vous téléchargez, ainsi que les téléchargements terminés ou échoués, se trouvent dans l'onglet **Téléchargements** de la page Modèles, ce qui laisse Accueil concentré sur ce qui est en cours. Un petit badge sur l'onglet indique quand quelque chose est en cours.

**Page Applications.** Elle liste les applications compagnes Portal installées sur ce PC, avec un bouton pour ouvrir chacune d'elles, et suggère celles que vous n'avez pas encore. **Actualiser** relance la vérification, et **Rétablir les suggestions ignorées** fait réapparaître les suggestions que vous avez fermées.

**Paramètres** s'ouvre sur une page d'accueil avec des cartes d'état en direct et un champ de recherche, puis une courte liste de rubriques : IA de ce PC, Vitesse et mémoire, Modèles et stockage, Autres appareils, Apparence et confort, Confidentialité, Fonctionne avec et Accès des outils. Les options moins courantes se trouvent sous **Réglages avancés**, et chaque rubrique comporte un bouton **Rétablir les valeurs par défaut**. Les anciens noms utilisés dans ce guide correspondent à ces rubriques : Performances se trouve dans Vitesse et mémoire, Apparence dans Apparence et confort, et Général, Notifications et Paramètres système se trouvent avec le champ de recherche.

**Bandeau de mise à jour.** Dans la version du Store, un bandeau en haut vous signale quand le Microsoft Store propose une version plus récente, avec un bouton qui ouvre la page du Store. Fermez-le pour le masquer. L'application elle-même ne télécharge ni n'installe rien.

**Accueil** indique si l'IA est Prêt, Réponse en cours, Préparation du modèle, au repos (le modèle se réveille dès qu'une
application en a besoin) ou si elle n'a pas encore de modèle. **EN CE MOMENT** montre quelle application reçoit une réponse
et à peu près combien de mots par seconde. Il indique aussi la mémoire et la mémoire graphique utilisées par le modèle, ainsi
qu'un bouton **Charger maintenant** / **Décharger maintenant**. **AUJOURD'HUI** compte les requêtes de chaque application. Une
carte d'état indique « Tout va bien » ou liste ce qui demande votre attention, avec une correction en un clic comme Charger le
modèle, Redémarrer le moteur, Vérifier les fichiers ou Ouvrir les paramètres de performances.

[screenshot: la page Accueil lorsqu'une application utilise le modèle]

L'icône de la zone de notification ouvre une petite fenêtre contextuelle : modèle, mémoire, dernière requête et file d'attente,
avec **Ouvrir l'application** et **Décharger le modèle**.

[screenshot: la fenêtre contextuelle de la zone de notification]

Si le programme hôte n'est pas en cours d'exécution, Accueil propose **Démarrer Portal AI Host**. S'il s'est fermé de façon
inattendue plusieurs fois, une barre **Mode sécurisé** vous explique qu'il a démarré avec des réglages prudents. Vos applications
fonctionnent quand même ; redémarrez le PC si le problème se reproduit.

---

## 4. Modèles

Un modèle est l'IA qui fait le travail. **Modèles** (Ctrl+2) affiche ce que vous avez et ce que vous pouvez ajouter.

### Modèle recommandé

Au premier lancement et sur la page Accueil, l'appli recommande « le meilleur modèle pour ce PC », avec une explication simple,
fondée sur votre mémoire, la mémoire graphique et l'espace disque libre. Quand un meilleur modèle devient disponible, un bandeau affiche **Un meilleur modèle est disponible**.
Votre modèle actuel reste en place jusqu'à ce que le nouveau soit prêt, et c'est vous qui décidez quand retirer l'ancien.

### Télécharger un modèle

1. Ouvrez **Modèles**. Choisissez un modèle dans la section **Modèles que vous pouvez ajouter**.
2. Appuyez sur **Télécharger**. Un bandeau indique la progression et le temps restant.
3. **Suspendre** et **Reprendre** à tout moment. **Arrêter** supprime la partie déjà téléchargée (après une confirmation).
4. L'hôte vérifie les fichiers téléchargés avant de les utiliser.
5. Quand c'est terminé, appuyez sur **Utiliser ce modèle**.

La progression de chaque téléchargement est affichée dans l'onglet **Téléchargements** de la page Modèles. Les téléchargements peuvent être repris après un redémarrage et sont vérifiés fichier par fichier. Un téléchargement demande assez d'espace disque libre ; sinon,
la page indique ce qu'il manque et propose **Changer de dossier dans les paramètres**. Le PC reste éveillé pendant le téléchargement
(Paramètres > Performances, activé par défaut).

[screenshot: Page Modèles avec un téléchargement en cours]

Un modèle marqué « Celui-ci risque d'être trop volumineux pour ce PC » peut quand même être téléchargé, mais il risque de tourner lentement ou de ne pas tenir.

### Détails, Vérifier les fichiers, Télécharger à nouveau, Retirer

- **Détails** indique à quoi sert le modèle, ce qu'il faut garder à l'esprit, la mémoire dont il a besoin, sa licence, la date de la dernière
  utilisation et l'espace qu'il occupe.
- **Vérifier les fichiers** revérifie un modèle présent sur le disque. Ne supprime jamais rien. Un modèle endommagé est marqué **Endommagé**.
- **Télécharger à nouveau** (pour un modèle endommagé) supprime la copie endommagée et le retélécharge. Rien d'autre n'est supprimé.
- **Retirer** retire un modèle de ce PC après une confirmation qui indique l'espace libéré. Si le modèle est en cours d'utilisation, l'hôte le
  décharge d'abord et demande lequel utiliser ensuite. Seuls les fichiers téléchargés par l'hôte sont supprimés.

### Ajouter votre propre modèle

**Ajouter un modèle** vous permet de choisir un fichier `.gguf`. L'hôte en crée sa propre copie dans le dossier des modèles. Votre fichier d'origine
n'est jamais modifié ni déplacé. La ligne est marquée **Ajouté par vous**, et l'hôte ne peut pas estimer la mémoire nécessaire ; essayez-le donc et voyez. **Retirer** sur un tel modèle ne supprime que la copie de l'hôte.

### Utiliser les modèles déjà présents sur ce PC (sur place, en lecture seule)

Portal AI Host peut aussi détecter les modèles `.gguf` que vous avez déjà dans d'autres applis, sans les copier :

- **Vérification automatique au démarrage :** une vérification rapide en arrière-plan (jusqu’à 3 secondes) recherche Ollama, LM Studio,
  le cache Hugging Face, Jan, GPT4All, ComfyUI et les dossiers que vous avez ajoutés dans les emplacements connus. Les modèles trouvés affichent un badge de source (par exemple
  **Depuis Ollama** ou **Depuis LM Studio**).
- **Rechercher des modèles :** sur la page **Modèles**, analyse vos lecteurs pour y détecter des fichiers `.gguf` et `.safetensors` d’au moins
  100 Mo (jusqu’à 60 secondes, avec une barre de progression et un bouton **Annuler**). Windows, Program Files, `$Recycle.Bin`, les dossiers système
  et les espaces réservés du nuage OneDrive sont ignorés.
- **Parcourir les modèles** et **Paramètres > Modèles > Autres dossiers de modèles :** choisissez un dossier à surveiller pour y détecter des modèles, ou consultez
  et retirez les dossiers surveillés dans les Paramètres.
- **Lecture seule et en place :** les fichiers détectés ne sont jamais copiés, déplacés, renommés, modifiés ni supprimés. Les formats non pris en charge
  (comme les fichiers `.safetensors` ou les fichiers `.gguf` destinés uniquement à la diffusion) apparaissent grisés, avec la raison dans une info-bulle. Si un fichier
  disparaît du disque, il est marqué **Manquant** ; choisir **Retirer de la liste** se contente d’oublier le chemin.
### Préréglages LoRA et Rapide (Lightning)

- **Filtre LoRA :** sur **Modèles**, choisissez la puce de filtre **LoRA** pour afficher les adaptateurs LoRA. Les fichiers LoRA locaux
  (`.safetensors`, `.ckpt`, `.pt`) trouvés dans vos dossiers `loras` (Host `<models>\loras` et ComfyUI `models\loras`) sont
  affichés en lecture seule et en place, sans copier, déplacer ni modifier les fichiers d’origine.
- **Correspondance avec le modèle de base :** chaque LoRA indique la famille de modèle de base à laquelle il est destiné (par exemple `SDXL`, `Wan 2.1`, `Wan 2.2`
  ou `Qwen-Image`). Les tâches de génération d’images et de vidéos prennent en charge jusqu’à 8 LoRA d’une intensité `0.0`–`2.0` et bloquent, avec une erreur,
  les paires de modèles de base incompatibles avant l’exécution.
- **Préréglage Rapide (Lightning) :** les modèles d’image et de vidéo pris en charge affichent un interrupteur **Rapide (Lightning)** sur **Modèles**, et
  les tâches image/vidéo acceptent `speed_preset: "fast_lightning"`. L’utilisation de `speed_preset: "fast_lightning"` définit les étapes et le CFG
  sur les valeurs documentées du LoRA (4 étapes, CFG 1.0, échantillonneur `euler` pour SDXL, Wan 2.1 et Wan 2.2 ; ainsi que Qwen-Image
  dans les versions Personal) et ajoute le LoRA Lightning correspondant lorsqu’il est trouvé dans vos dossiers `loras`.
- **Licences Store et Personal :** les entrées de catalogue et les préréglages non commerciaux ou dont la licence est incertaine (comme Qwen-Image
  Lightning sous licence Qwen Research License) ne sont disponibles que dans les versions Personal et sont exclus du catalogue de la version Store
  ainsi que des préréglages Lightning ; les fichiers LoRA détectés localement restent visibles en lecture seule.

### Libérer de l’espace

**Libérer de l’espace** recense les restes créés par l’application elle-même : les téléchargements inachevés qui ne peuvent pas être repris, les anciennes copies laissées après le
déplacement de vos modèles et les modèles qu’un contrôle a trouvés endommagés. Vous validez avant que quoi que ce soit ne soit supprimé. Les modèles que vous utilisez et les fichiers que
vous avez ajoutés vous-même n’y figurent jamais. Les téléchargements inachevés que vous pouvez encore reprendre sont conservés une semaine.

### Dossier des modèles et déplacement de vos modèles

**Paramètres > Dossier des modèles** définit la destination des nouveaux téléchargements. Laissez-le vide pour utiliser le dossier par défaut ; saisissez un chemin complet, par exemple
`D:\Models`, puis appuyez sur Entrée. Les modèles déjà téléchargés ne sont ni déplacés ni supprimés. Ils restent où ils sont et continuent d’apparaître dans la liste.
Pour les déplacer, acceptez **Y déplacer mes modèles**. Ils sont copiés, vérifiés, puis ce n’est qu’ensuite que les anciennes copies sont supprimées. Le
modèle en cours d’utilisation est déchargé pendant l’opération, et **Annuler le déplacement** laisse tout à son emplacement d’origine.

### Budget mémoire et barres

Les barres du **Budget mémoire** de la page Modèles affichent la RAM et la mémoire graphique : la quantité utilisée par les modèles chargés, la quantité réservée pendant le chargement d’un modèle et la quantité libre par rapport à vos limites (voir
[la section 7](#7-paramètres-de-performances)). Un chargement qui dépasserait votre limite mémoire est refusé, avec une explication claire, avant que quoi que ce soit ne soit interrompu.

[screenshot: les barres du Budget mémoire avec deux modèles chargés]

### Emplacement : Carte graphique, mémoire ou processeur uniquement

L’endroit où un modèle s’exécute se définit dans **Paramètres > Performances > Exécuter sur** (Automatique, Carte graphique, Processeur). Un modèle qui ne tient pas dans la
carte graphique s’exécute en partie sur le processeur (plus lentement). Voir aussi l’emplacement propre à chaque modèle dans
[la section 11](#11-contrôle-des-modèles-et-deux-modèles-à-la-fois), qui comprend **processeur uniquement**.

### Limites et gratuit contre payant

- Tous les modèles de la liste sont gratuits pour un usage commercial (licences Apache 2.0 ou MIT) ; chaque modèle affiche sa propre licence.
- Les modèles sont téléchargés depuis les pages de leurs éditeurs sur Hugging Face. L’hôte n’accepte qu’une liste de modèles de confiance et signée.
  S’il ne parvient pas à charger cette liste, un bandeau affiche **Liste de modèles indisponible** ; les modèles déjà présents sur ce PC continuent de fonctionner.

### Dépannage

- *Aucun modèle n’apparaît à télécharger :* vérifiez votre connexion Internet et appuyez sur **Réessayer** dans Accueil.
- *Le téléchargement s’arrête :* appuyez sur **Reprendre** ; si l’espace libre est insuffisant, libérez de l’espace ou changez de dossier.
- *Le modèle « est peut-être trop volumineux » :* choisissez-en un plus petit, ou réduisez la charge dans Paramètres > Performances.

---

## 5. Applications et autorisations

Ouvre **Appareils et applications** (Ctrl+3).

- **En attente de votre réponse :** une application qui a demandé à utiliser l'IA apparaît ici, ainsi que dans une invite (« Autoriser
  Voice Portal à utiliser l'IA sur ce PC ? »). Choisis **Autoriser**, **Ne pas autoriser** ou **Décider plus tard**. L'invite indique si
  l'application est une Application Portal vérifiée, une application installée qui n'est pas une application Portal, ou si elle n'est pas
  vérifiée (elle précise alors d'où elle est exécutée ; ne l'autorise que si tu l'as lancée toi-même).
- **Applications pouvant utiliser votre hôte IA :** chaque application autorisée affiche ses demandes du jour et la date de sa dernière
  utilisation.
  - **Suspendre** refuse les nouvelles demandes jusqu'à ce que tu reprennes ; l'application garde son accès.
  - **Priorité** (Élevée, Normale, Faible) détermine qui passe en premier quand plusieurs applications demandent en même temps. Les demandes
    interactives passent avant les traitements par lots, et une demande qui attend longtemps remonte dans la file, pour qu'aucune application
    à faible priorité ne soit jamais mise de côté.
  - **Retirer l'accès** bloque l'application jusqu'à ce que tu l'autorises de nouveau. **Annuler** s'affiche un instant.

Les applications doivent demander l'autorisation avant d'utiliser l'hôte. L'hôte n'écoute que sur ce PC, sauf si tu actives le partage avec
d'autres appareils (section 9).

[screenshot: page Appareils et applications avec une application en attente et une application autorisée]

Développeurs : l'hôte propose une API locale compatible OpenAI à `http://127.0.0.1:41870` (chat completions avec streaming, embeddings, liste
des modèles). Voir `api-v1.md`.

**Où c'est stocké :** les applications autorisées et leurs jetons sont conservés dans le dossier de données de l'hôte, protégé pour ton
utilisateur Windows. Retirer l'accès d'une application supprime son jeton.

### Accès des outils

L'accès des outils permet à un script, à un éditeur ou à un programme en ligne de commande de ce PC d'utiliser l'IA ici, sans passer par une
application. Il est désactivé par défaut. Ouvre **Paramètres > Accès des outils**, active-le et choisis **Créer le jeton**. Vérifie le nom et
les limites (ce que le jeton peut faire et, si tu veux, à partir de quand il cesse de fonctionner), puis crée-le. Le jeton n'est affiché
qu'une seule fois, alors copie-le dans l'outil. Les jetons fonctionnent uniquement sur ce PC, jamais depuis d'autres appareils. **Révoquer**
bloque l'outil immédiatement ; le jeton reste dans la liste, grisé.

### Fonctionne avec

« Fonctionne avec » permet à cette application d'utiliser les modèles d'autres applications qui fonctionnent déjà sur ce PC, comme Ollama, LM Studio ou Jan. L'option est désactivée par défaut. Ouvrez **Paramètres > Fonctionne avec**, activez **Utiliser mes applications existantes**, puis choisissez **Chercher à nouveau** pour voir lesquelles de ces applications sont en cours d'exécution. Choisissez **Ajouter** à côté de celles que vous voulez, ou **Ajouter manuellement** pour saisir une adresse comme 127.0.0.1:8080. Ces applications passent par l'adresse qu'elles publient sur ce PC, et seules les adresses situées sur ce PC sont acceptées. Si une application demande une clé d'API, collez-la une seule fois : elle reste sur ce PC, protégée pour votre compte Windows, et n'est jamais affichée à nouveau. Chaque application indique si elle est en cours d'exécution et combien de modèles elle possède, et ce que chaque modèle peut faire est décrit en clair ; quand l'application ne le dit pas, on lit « Non signalé par cette application », et vous pouvez cocher vous-même la capacité si vous savez que le modèle la possède. Ensuite, ouvrez **Appareils et applications** et activez **Utiliser les modèles d’applications que vous lancez, comme Ollama** pour chaque application que vous autorisez ; elle est désactivée par défaut. **Retirer** supprime uniquement la connexion, et rien n'est supprimé de l'autre application. Cette application n'est pas affiliée à celles-ci ; leurs noms servent uniquement à indiquer lesquelles elle peut utiliser.

### Éditeurs et applications de chat (MCP), réservé à la version personnelle

La version personnelle inclut un petit programme, `portal-ai-host-mcp.exe`, qui permet aux éditeurs et aux applications de chat prenant en charge MCP d'utiliser les modèles de ce PC. Ouvrez **Paramètres > Accès des outils**. Dans la carte **Éditeurs et applications de chat (MCP)**, choisissez **Créer le jeton pour MCP** (elle coche chat et embeddings, et vous la vérifiez avant que le jeton ne soit créé), puis choisissez **Copier la config** et collez le texte dans les paramètres MCP de l'application. Placez votre jeton à l'endroit où le texte indique « collez votre jeton d'outil ici » : le texte copié ne contient jamais de jeton. La carte indique où se trouve le programme ; s'il n'est pas à côté de l'application, il est fourni avec la version personnelle. Le programme n'accède qu'à ce PC, et **Révoquer** sous Accès des outils le bloque immédiatement.

---

## 6. Essayer

**Essayer** (Ctrl+4) permet de vérifier que le modèle fonctionne. Tape une courte question, puis appuie sur **Demander** (ou Ctrl+Enter). **Arrêter** met fin à la
réponse, **Effacer** vide la page. Des questions suggérées te sont proposées. L'affichage indique le temps nécessaire pour obtenir les premiers mots ainsi que la vitesse en
jetons par seconde. Rien de ce que tu tapes ici n'est enregistré.

[screenshot: Essayer avec une réponse et la ligne de chronométrage]

---

## 7. Paramètres de performances

**Paramètres > Performances** évite que l'IA ne ralentisse votre PC. Les changements s'appliquent aussitôt ; un modèle qui n'y tient plus est
rechargé avec les nouvelles limites ou déchargé (il reste sur le disque). **Rétablir les valeurs par défaut** remet la section à zéro.

| Paramètre | À quoi il sert | Valeur par défaut |
|---|---|---|
| Performances | Un préréglage : **Silencieux** (environ moitié moins de vitesse, le PC reste réactif), **Équilibré** (bonne vitesse, vos programmes passent d'abord), **Rapide** (réponses les plus rapides, les autres programmes peuvent ralentir), **Personnalisé** | Équilibré |
| Mémoire maximale pour l'IA | L'IA n'utilise jamais plus de mémoire que cela | 80 % de la mémoire du PC |
| Toujours laisser libre | Mémoire gardée libre pour vos autres programmes | Définie par le préréglage |
| Exécuter sur | **Automatique** (carte graphique quand elle aide), **Carte graphique** (le plus rapide, si le modèle y tient), **Processeur** (plus lent, laisse la carte graphique libre pour les jeux) | Automatique |
| Mémoire graphique pour l'IA | Une limite à la mémoire graphique que l'IA peut utiliser | Définie par le préréglage |
| Cœurs du processeur | Moins de cœurs gardent votre PC réactif | Défini par le préréglage |
| Priorité | **Faible** (votre travail d'abord) ou **Normale** | Faible |
| Utilisation maximale du processeur | Un plafond sur l'utilisation du processeur | Aucune limite (100 %) |
| Ralentir quand | L'IA passe à la priorité la plus basse et n'utilise au maximum que la moitié de votre processeur, puis revient à la normale une fois terminé. Choisissez parmi : un jeu ou un programme en plein écran est lancé, le PC fonctionne sur batterie, une app Portal est occupée par une tâche en direct comme la dictée | Programme en plein écran, batterie et app occupée sont activés |

**Planification des lots en arrière-plan** (dans la rubrique Vitesse et mémoire) gère les tâches mises en file d'attente : mettez-les en pause tant que le PC
fonctionne sur batterie, tant qu'un jeu ou un traitement graphique lourd tourne, et éventuellement lancez-les seulement la nuit, entre des heures que
vous choisissez. Le chat interactif, la dictée et les apps que vous utilisez n'attendent jamais. Les tâches d'images et de vidéos qui tournaient
au moment du redémarrage du Host reprennent ensuite.

Sous **Libérer la mémoire en cas d'inactivité**, dans **Paramètres > Général**, vous choisissez **Garder le modèle chargé**, **Après 5 minutes** ou
**Après 10 minutes** (10 minutes par défaut, 5 sur batterie). Le modèle se recharge la prochaine fois qu'une app en fait la demande. Le garder chargé
répond plus vite, mais occupe de la mémoire en permanence.

Les info-bulles du curseur indiquent si la mémoire choisie permet à un modèle d'être entièrement sur la carte graphique, en partie sur le processeur, ou
seulement sur le processeur, et proposent un modèle plus petit quand le modèle actuel n'y tient plus.

[screenshot: Paramètres > Performances]

**Dépannage :** des réponses lentes sur un PC équipé d'une carte graphique signifient généralement que le modèle ne tient que partiellement dans la carte graphique. Choisissez un modèle plus petit, ou augmentez la valeur Mémoire graphique pour l'IA. Si votre PC ralentit pendant l'utilisation, choisissez Silencieux ou réduisez Utilisation maximale du processeur.

---

## 8. Notifications

**Paramètres > Notifications** permet de contrôler les messages courts de Windows qui s’affichent quand quelque chose a besoin de vous et que la fenêtre est fermée. Ils restent silencieux tant qu’un programme en plein écran est au premier plan, et ne se répètent jamais plus d’une fois toutes les quelques minutes.

| Option | Signification |
|---|---|
| Un téléchargement de modèle se termine ou échoue | Activé par défaut |
| Une application demande une autorisation | Activé par défaut |
| Le moteur d’IA s’arrête ou une vérification échoue | Activé par défaut |
| Un appareil s’associe ou se connecte à distance | Activé par défaut (les alertes de la [section 10](#10-appareils-sur-ce-pc)) |

Vous pouvez en désactiver chacun séparément. **Réinitialiser par défaut**, sur la même page, les rétablit tous.

---

## 9. Permettre à d’autres appareils d’utiliser l’IA de ce PC

**Paramètres > Autres appareils.** Désactivé par défaut. Quand il est activé, votre propre ordinateur portable ou un autre PC de votre
réseau domestique peut demander à utiliser l’IA de ce PC. Un appareil doit d’abord être associé à l’aide d’un code, et chaque application
de cet appareil a toujours besoin de votre autorisation.

### Associer un appareil

1. Activez **Autoriser d’autres appareils à utiliser l’IA de ce PC**. Windows peut demander d’autoriser une règle réseau.
2. Appuyez sur **Associer un appareil**. Un code et un code QR apparaissent, et **Copier le lien** copie un lien d’association.
3. Sur l’autre appareil, ouvrez son application Portal (ou Portal AI Host en mode client, [section 12](#12-utiliser-votre-pc-à-la-maison-depuis-un-portable-mode-client)), choisissez de vous connecter à un PC, puis scannez le code, saisissez-le ou collez le lien.
4. L’appareil vérifie qu’il parle bien à ce PC avant d’envoyer quoi que ce soit, puis affiche le nom du PC et une empreinte à confirmer.

Le code ne fonctionne qu’une fois, pendant 5 minutes, pour un seul appareil. Les tentatives erronées l’épuisent ; créez-en un nouveau avec
**Associer un appareil**. **Annuler l’association** met fin à l’opération.

[screenshot: le code d’association et le code QR]

### Appareils associés

Chaque appareil associé est listé avec son heure de dernière utilisation et un bouton **Retirer**. Supprimer un appareil coupe son accès
immédiatement, et ses requêtes en cours se terminent. Il faut le réassocier pour qu’il revienne. Au maximum **16** appareils peuvent être associés.

### Autres paramètres de cette carte

- **Joindre aussi ce PC hors de chez vous** (le relais), voir la [section 13](#13-hors-de-chez-vous--le-relais-et-la-clé-daccès-au-relais). Par défaut : activé dès que les autres appareils sont activés.
- **Clé d’accès au relais**, voir la section 13. Par défaut : désactivé.
- **Les appareils peuvent remplacer les modèles**, voir la [section 11](#11-contrôle-des-modèles-et-deux-modèles-à-la-fois). Par défaut : désactivé.

**Ce qui passe par le réseau :** les requêtes et les réponses circulent chiffrées entre vos propres appareils. La connexion du réseau
domestique utilise un certificat que l’appareil a épinglé lors de l’association. Rien ne part vers un de nos serveurs, sauf, en option,
le relais aveugle (section 13).

**Dépannage :** *Un appareil ne trouve pas ce PC :* vérifiez que les deux sont sur le même réseau, que ce PC est réveillé et que l’hôte est
en cours d’exécution. *Le code est « incorrect » ou « épuisé » :* créez-en un nouveau. *« Pas sur votre réseau domestique » :* associez
d’abord une fois à la maison.

---

## 10. Appareils sur ce PC

La page **Appareils de ce PC** affiche une carte par ordinateur portable associé. C’est ici que vous voyez ce que fait chaque portable et que vous pouvez le limiter.

[screenshot: Appareils sur ce PC avec deux cartes d’appareils]

### Ce qu’affiche une carte

- L’état (En ligne, Inactif, Hors ligne), la route (Réseau domestique ou Relais (à distance)) et la dernière connexion.
- Ce qu’il exécute en ce moment, et ce qui est en attente.
- Les requêtes et les jetons du jour, avec un histogramme sur 7 jours, par application.
- Le modèle utilisé, qui l’a chargé, la vitesse en jetons par seconde et le délai avant le premier octet.

### Commandes

| Commande | Ce qu’elle fait |
|---|---|
| Suspendre / Reprendre | Suspend tout l’appareil, ou l’une de ses applications. Le portable reçoit une réponse « en pause » claire et utilise sa solution de repli, si vous en avez défini une. |
| Renommer | Modifie le nom affiché pour l’appareil |
| Limites | Priorité, limites quotidiennes, heures calmes et modèles autorisés (ci-dessous) |
| Contrôle des modèles (interrupteur) | Permet à cet appareil de charger et de décharger des modèles. Voir [la section 11](#11-contrôle-des-modèles-et-deux-modèles-à-la-fois) |
| Reprendre | Décharge le modèle que cet appareil a chargé. C’est le choix de Ce PC qui reprend la main. Aucun fichier de modèle n’est touché. |
| Oublier | Supprime l’appareil. Son accès cesse immédiatement et son historique d’utilisation est effacé. Les modèles ne sont pas touchés. |

**Limites** (sous le bouton **Limites** de la carte, puis **Enregistrer**) :

- **Même priorité que les applications de ce PC.** Désactivé (par défaut) : les applications de Ce PC passent en premier. Activé : l’appareil attend dans la même file.
- **Requêtes par jour** et **Jetons par jour.** Par défaut : aucune limite. Une fois le quota épuisé, l’appareil est invité à revenir après minuit, heure de Ce PC.
- **Heures calmes**, avec **De** et **Jusqu’à** (heure de Ce PC). L’appareil ne reçoit aucune réponse pendant ces heures. Par défaut : désactivé.
- **Modèles que cet appareil peut utiliser.** Par défaut : tous les modèles.

### Mode jeu

En haut de la page. **Par défaut : désactivé.** Lorsqu’il est activé, les appels provenant d’autres appareils reçoivent l’information que Ce PC est occupé pendant que vous jouez, et les jeux gardent la carte graphique. Ce PC compte comme « en jeu » quand Windows signale un jeu en plein écran, ou quand un autre programme maintient le moteur 3D de la carte graphique occupé à 40 % ou plus pendant environ 10 secondes ; les jeux en fenêtré ou en fenêtré sans bordure comptent donc aussi. Le décompte s’arrête environ 30 secondes après la fin de la charge. Si les compteurs graphiques ne sont pas disponibles sur votre PC, seule la vérification du plein écran est utilisée. Le portable bascule alors en solution de repli, comme réglé dans ses propres paramètres.

### Alertes

Une notification Windows apparaît lorsqu’un nouvel appareil s’associe, et lorsqu’un appareil se connecte via le relais à distance. Désactivez-les dans **Paramètres > Notifications > Un appareil s’associe ou se connecte à distance**.

### Données

Les chiffres d'utilisation sont de simples comptages (nombre de requêtes et de jetons par application et par jour, conservés pendant 7 jours). Aucun texte de demande ni de réponse n'est enregistré.
**Oublier** supprime le fichier d'utilisation de cet appareil, et rien d'autre.

## 11. Contrôle des modèles et deux modèles à la fois

Par défaut, un ordinateur portable apparié utilise le modèle que ce PC a chargé. Vous pouvez en donner davantage à un appareil.

### Contrôle des modèles

**Paramètres > Autres appareils**, sur la ligne de l'appareil : **Contrôle des modèles** (désactivé par défaut). S'il est activé, l'ordinateur portable peut :
- charger et décharger sur ce PC les modèles installés,
- choisir où un modèle s'exécute (Automatique, Carte graphique, mémoire système ou processeur uniquement),
- choisir lequel des modèles de ce PC chacune de ses propres applications utilise.

Il ne peut jamais télécharger, supprimer, vérifier ou importer des modèles, modifier les paramètres ni toucher à vos fichiers, que l'autorisation soit accordée ou non.
Désactivez-le et le prochain appel de l'appareil est refusé. Supprimer l'appareil supprime l'autorisation, et un nouvel appariement ne la
rétablit pas.

Le PC indique qui a chargé quoi : « Chargé par <device> : <model> (Carte graphique) ». **Reprendre** (sur la carte et dans Paramètres)
décharge le modèle qu'un appareil a chargé. Le choix propre à ce PC revient et se charge à la prochaine demande.

### Deux modèles à la fois

Avec le Contrôle des modèles, un ordinateur portable peut garder un second modèle chargé sur ce PC, par exemple un sur la Carte graphique et un dans la
mémoire système.
- Votre modèle reste dans le premier emplacement. Le modèle d'un appareil va dans le second, donc l'appareil ne repousse jamais le vôtre juste pour obtenir le
  sien.
- Chaque emplacement a sa propre file d'attente, de sorte que deux modèles peuvent répondre en même temps. Une demande qui nomme le second modèle lui est
  adressée ; tout le reste va au vôtre.
- Avant le chargement, l'hôte calcule ce que l'autre emplacement utilise déjà par rapport à vos limites. Un second modèle qui ne rentre pas est refusé
  (« mémoire insuffisante »). Rien ne s'arrête en silence.
- Vos choix l'emportent toujours. Si vous choisissez un autre modèle, en déchargez un, ou si votre modèle a besoin de la mémoire, le modèle de l'appareil est
  arrêté et l'appareil en est informé.
- Le second modèle d'un appareil n'est jamais gardé chargé indéfiniment ; il se décharge comme les autres lorsqu'il est inactif.
- **processeur uniquement** exécute un modèle sans couches graphiques, en utilisant environ la moitié du processeur, par exemple un modèle d'appoint sur le
  processeur pendant qu'un autre utilise la Carte graphique.

[screenshot: Page Modèles avec deux modèles chargés par différents propriétaires]

### Les appareils peuvent remplacer les modèles

**Paramètres > Autres appareils > Les appareils peuvent remplacer les modèles** (désactivé par défaut). Désactivé : un appareil ne peut pas décharger un modèle que vos
propres applications utilisent. Activé : il le peut, et vos applications rechargent leur modèle à leur demande suivante. Avec deux appareils, le premier à charger
garde son modèle.

---

## 12. Utiliser votre PC à la maison depuis un portable (mode client)

Le mode client permet à Portal AI Host, sur un portable, d’utiliser l’IA d’un autre de vos PC au lieu d’exécuter un modèle
lui-même. Les applications du portable fonctionnent comme avant.

### Configuration

1. Sur le PC à la maison, activez **Autoriser d’autres appareils à utiliser l’IA de ce PC** puis appuyez sur **Associer un appareil** ([section 9](#9-permettre-à-dautres-appareils-dutiliser-lia-de-ce-pc)). Appuyez sur **Copier le lien** et envoyez le lien au portable.
2. Sur le portable, ouvrez **Paramètres > PC à la maison** (ou choisissez **Utiliser mon PC à la maison** dans la fenêtre d’accueil).
3. Dans **Où s’exécute l’IA**, choisissez **Utiliser mon PC à la maison**. Une fenêtre **Utiliser mon PC à la maison** s’ouvre. Collez le lien avec **Coller le lien**, appuyez sur **Suivant**, vérifiez le nom et l’empreinte du PC, puis **Jumeler**. Nommez le portable.
4. Accueil affiche maintenant le nom du PC et un état : **Connecté - réseau domestique**, **Connecté - via le relais**, **Connexion...** ou **Injoignable**.

[screenshot: la fenêtre d’association sur le portable]

### Paramètres (Paramètres > PC à la maison)

| Paramètre | Choix | Par défaut |
|---|---|---|
| Où s’exécute l’IA | Ce PC / Utiliser mon PC à la maison | Ce PC |
| Si le PC à la maison est injoignable | **Aucun** (les applications utilisent leur propre IA intégrée) / **Utiliser le modèle de ce portable** (chargé à la demande) | Aucun |
| Connexion hors de chez vous | **Automatique** / **Manuel** (un interrupteur **Utiliser le relais** s’applique alors à cette session uniquement et se réinitialise à la fermeture de l’application) | Automatique |

- La première fois que le PC à la maison est injoignable, on vous demande une seule fois quoi faire ; vous pouvez changer ce choix ici à tout moment.
- **Associer le PC** associe de nouveau le PC ; **Dissocier** oublie le PC (les modèles et les téléchargements restent tels quels) ; **Changer de PC** (sur Accueil) ouvre ces paramètres ; **Exécuter l’IA ici** (sur Accueil) quitte le mode client et conserve l’association enregistrée.
- Si le PC à la maison accorde le contrôle des modèles, **Modèles sur <nom du PC>** apparaît, avec les boutons Charger, Décharger et de placement, ainsi que **Modèle du PC pour chaque application**. Sans cela, la page affiche « Demandez au propriétaire de <nom du PC> d’activer le contrôle des modèles pour ce portable ».
- Un portable en mode client n’accepte pas les connexions venant d’autres appareils et ne peut pas servir d’étape vers votre PC à la maison.

### Ce qui arrive aux modèles du portable lui-même

Quand vous passez en mode client, le modèle chargé sur le portable est déchargé pour libérer de la mémoire. Les fichiers de
modèles, les téléchargements et le dossier des modèles ne sont pas touchés. En sortant du mode client, le modèle se recharge
quand c’est nécessaire.

### Dépannage

- **Injoignable :** vérifie que le PC domestique est allumé et qu'il est sur le même réseau, ou active le relais.
- **« Ce portable a été supprimé du PC » :** c'est le PC domestique qui l'a supprimé. Choisis **Associer de nouveau**.
- **« L'identité de <PC> a changé » :** le certificat du PC ne correspond plus à ce que le portable a enregistré. Si tu ne s'y attendais
  pas, ne jumele pas de nouveau. Sinon, dissocie, puis jumele de nouveau.
- **Échec du jumelage à distance :** jumelle d'abord une fois à la maison ; le lien de jumelage doit pointer vers une adresse de ton réseau domestique.
- **En pause, heures calmes, une partie en cours ou un quota quotidien épuisé :** le PC explique la raison au portable ; le portable applique sa solution de repli.

**Où il est stocké :** le portable conserve son jumelage dans le dossier de données de l'hôte, sous `client\`. La clé de l'appareil et les jetons
sont protégés pour ton utilisateur Windows. **Dissocier** les supprime. Les sauvegardes du dossier ne peuvent pas être restaurées pour un autre utilisateur Windows.

---

## 13. Hors de chez vous : le relais et la clé d’accès au relais

Le relais permet à un appareil appairé de joindre votre PC depuis n’importe où. **Paramètres > Autres appareils > Joindre aussi ce PC hors de chez vous.**

- Votre PC se connecte à un petit service de relais. Le relais ne transmet que des octets chiffrés qu’il ne peut pas lire, et il ne conserve aucun contenu. Chaque appareil doit quand même être appairé et signe chaque requête.
- La ligne d’état affiche **Joignable hors de chez vous**, **Réseau domestique uniquement**, **Connexion au relais...** ou **Impossible de joindre le relais**.
- Il fonctionne sur le port web habituel, donc la plupart des réseaux d’entreprise l’autorisent.
- **Appareils d’entreprise :** le contenu professionnel va atterrir sur votre PC personnel. Vérifiez d’abord les règles de votre employeur.

### Clé d’accès au relais

**Paramètres > Autres appareils > Clé d’accès au relais** (désactivée par défaut). Quand elle est activée, seuls les appareils appairés avec la clé présente dans le code d’appairage peuvent joindre ce PC par le relais, ce qui empêche des inconnus d’occuper les emplacements relais réservés à votre PC.

- Activez-la **avant l’appairage**. Les appareils déjà appairés doivent être appairés à nouveau pour utiliser le relais (le réseau domestique continue de fonctionner).
- **Nouvelle clé** génère une clé toute neuve après une confirmation. Chaque appareil appairé doit être appairé à nouveau pour utiliser le relais ; à la maison, rien ne change. Supprimer un appareil ne change pas la clé, donc utilisez **Nouvelle clé** après avoir supprimé un appareil auquel vous ne faites pas confiance.
- Si le fichier de clé ne peut pas être utilisé, le relais reste désactivé plutôt qu’ouvert, et le réseau domestique continue de fonctionner. Un fichier de clé endommagé est mis de côté sous un nom `.bad` et n’est jamais écrasé.
- Si l’interrupteur ne veut pas rester activé, il se peut que le service de relais ait besoin d’une mise à jour de son côté. Remettez alors l’interrupteur en position désactivée.

**Limites :** le relais limite la vitesse et la quantité de données qu’un appareil peut envoyer, pour qu’un seul appareil ne sature pas le service. Un usage normal reste très en dessous de ces limites.

---

## 14. Confidentialité et rapports d’incident

- **Aucune analyse ni suivi d’utilisation.** Seul un rapport d’incident peut quitter votre PC, et seulement si vous le laissez activé.
- **Vos textes restent sur vos machines.** Les invites et les réponses ne sont jamais enregistrées ni consignées par l’hôte. Les journaux ne contiennent que des compteurs,
  des durées et des états.
- **Les rapports d’incident sont activés par défaut, et vous pouvez les désactiver.** Si la fenêtre ou l’hôte en arrière-plan plante, un bref rapport
  nous aide à corriger le problème. Désactivez-les à tout moment dans **Paramètres > Confidentialité > Envoyer les rapports d’incident** ; l’envoi cesse immédiatement. La
  fenêtre de bienvenue propose le même choix, coché par défaut, avant que quoi que ce soit ne soit envoyé.
  - **Envoyés :** le type d’erreur et son origine (noms des fonctions et des modules), les versions de l’application et de Windows, s’il s’agit
    d’une version du Store, et si l’erreur vient de la fenêtre ou de l’hôte.
  - **Jamais envoyés :** les invites ou les réponses, tout ce que vous saisissez, les noms de fichiers ou de dossiers, le nom de votre ordinateur ou de votre compte utilisateur, les applications
    qui utilisent l’hôte, ou votre adresse IP. Le texte de l’erreur n’est pas inclus.
  - **Conservés 90 jours**, puis supprimés.
  - **Ce qui est envoyé** (Paramètres > Confidentialité) ouvre la page de confidentialité.
- **Tout est chiffré** quand ces données quittent ce PC pour l’un de vos autres appareils.
- **Politique de confidentialité :** À propos > **Politique de confidentialité**.
- Des questions, ou une demande de suppression d’un rapport : mindthaapp@gmail.com.

[screenshot: Paramètres > Confidentialité avec l’interrupteur des rapports d’incident]

---

## 15. Où vos données sont stockées, sauvegarde et suppression

Tout se trouve dans le dossier de données propre à l’application. **À propos > Ouvrir le dossier de données** l’ouvre.

| Quoi | Où (dans le dossier de données) | Sauvegarder ? |
|---|---|---|
| Modèles téléchargés | `models\`, ou `Portal AI Host Models\` dans le dossier que vous avez choisi dans Paramètres | Facultatif. Ils peuvent être téléchargés à nouveau. Ils sont volumineux. |
| Paramètres | `settings.json` | Oui |
| Applications autorisées et leurs jetons | Le magasin d’applications de l’hôte | Non portable (protégé pour votre utilisateur Windows) |
| Appareils associés, limites, statistiques d’utilisation | Le magasin d’appareils de l’hôte et un petit fichier de statistiques par appareil | Non portable |
| Association de l’ordinateur portable (mode client) | `client\` | Non portable. Associez de nouveau sur un nouveau PC. |
| Journaux | `logs\` (rotation automatique, limitée à 10 Mo) | Non |
| Fichier de découverte pour les applications | `discovery\host.json` | Non |

**Sauvegarde :** fermez Portal AI Host, puis copiez le dossier de données. Les paramètres et les modèles peuvent être restaurés en les recopiant. Les autorisations
des applications, les associations d’appareils et les jetons sont protégés pour votre utilisateur Windows et votre PC ; sur un nouveau PC, vous devez donc autoriser
à nouveau les applications et réassocier les appareils.

**Suppression :**
- *Un modèle :* **Modèles > Retirer**. Seuls les fichiers téléchargés par l’hôte sont supprimés.
- *Fichiers résiduels :* **Modèles > Libérer de l’espace**.
- *Un appareil :* **Oublier** (Appareils sur ce PC) ou **Retirer** (Paramètres).
- *L’accès d’une application :* **Retirer l’accès** (Appareils et applications).
- *Tout :* désinstallez l’application. Le dossier de modèles personnalisé que vous avez choisi reste en place ; supprimez vous-même son dossier `Portal AI Host Models`
  si vous voulez qu’il disparaisse.

L’application ne supprime jamais quoi que ce soit qu’elle n’ait pas créé, n’écrase jamais vos fichiers, et un modèle que vous avez ajouté vous-même n’est retiré que
sous forme de la copie de l’hôte (votre fichier d’origine reste intact).

---

## HomeLab : mes services à la maison répondent-ils ?

L'onglet HomeLab est un tableau de bord en lecture seule pour les serveurs et les appareils que vous faites tourner chez vous, comme un serveur multimédia ou un NAS. Il se contente de vérifier si chacun d'eux répond. Il ne démarre, n'arrête et ne modifie jamais quoi que ce soit sur eux.

- **Ajouter un service** prend un nom, un groupe facultatif, le type de vérification et l'adresse. Une vérification de page web exige une adresse http:// ou https://. Une vérification de port exige un port. Une vérification par ping utilise le port si le ping est bloqué.
- Chaque carte affiche un point et un mot (En ligne, Lent, Ne répond pas, En pause, Pas encore vérifié). Survolez une carte pour connaître le temps de réponse et la dernière date à laquelle elle était en ligne. Appuyez sur Enter sur une carte pour la modifier, sur Delete pour la supprimer (on vous demande d'abord confirmation), sur Alt+Up et Alt+Down pour la déplacer.
- Les services sont vérifiés environ une fois par minute, quelques-uns à la fois, avec un délai d'expiration de 5 secondes. Un service passe à « Ne répond pas » après deux vérifications qui échouent de suite. Vous recevez une notification par panne, et les vérifications sont mises en pause pendant qu'un jeu ou une application en plein écran est lancé.
- Seules les adresses de votre réseau domestique sont acceptées par défaut. Pour une adresse publique, cochez « Cette adresse est en dehors de chez moi ».
- La liste est conservée dans homelab.json, dans le dossier de données de l'hôte. Elle ne contient jamais de mots de passe ni de jetons ; un fichier qui en contient un n'est pas lu, et l'onglet l'indique.

## 16. Raccourcis clavier

| Touches | Action |
|---|---|
| Ctrl+1 | Accueil |
| Ctrl+2 | Modèles |
| Ctrl+3 | Appareils et applications |
| Ctrl+4 | Appareils de ce PC |
| Ctrl+5 | Essayer |
| Ctrl+, | Paramètres |
| F1 | À propos |
| Ctrl+Enter | Demander, sur Essayer |
| Esc | Fermer Nouveautés ou une boîte de dialogue |

La liste se trouve aussi dans le menu de l'application > **Raccourcis clavier**.

Apparence : **Paramètres > Apparence** propose le thème (par défaut : le réglage de Windows), le matériau de la fenêtre (Mica), les coins
(Arrondis), la densité (Standard), la taille du texte (Normale) et les animations (Suivre Windows). Le contraste élevé de Windows utilise toujours des
couleurs système unies.

---

## 17. Dépannage et FAQ

**L'hôte indique qu'il n'est pas en cours d'exécution.** Appuyez sur **Démarrer Portal AI Host** dans l'écran Accueil. S'il ne démarre pas, redémarrez le PC ; si cela ne
marche pas, réinstallez-le depuis le Store.

**« Un autre utilisateur Windows de ce PC exécute déjà Portal AI Host. »** Demandez à cet utilisateur de le fermer, ou connectez-vous sous son compte.

**Les réponses sont lentes.** Voir la section 7. Un modèle trop volumineux pour votre mémoire graphique fonctionne en partie sur le processeur.

**Une application indique qu'aucune IA n'est disponible.** Vérifiez que l'application est autorisée (Appareils et applications), qu'elle n'est pas en pause, et qu'un modèle est
installé et n'est pas trop volumineux pour le PC.

**La première réponse est lente, les suivantes sont rapides.** Le modèle était au repos. Il se charge à la première demande. Choisissez **Conserver le
modèle chargé** dans Paramètres > Général pour éviter ce phénomène.

**Mes données sont-elles envoyées quelque part ?** Non. Les requêtes et les réponses restent sur vos appareils. Seuls les rapports d'erreur peuvent quitter vos appareils (section 14), et
vous pouvez les désactiver.

**Puis-je l'utiliser sans Internet ?** Oui, une fois qu'un modèle est téléchargé.

**Est-ce que ça coûte quelque chose ?** Non.

**Quel modèle choisir ?** Celui que nous recommandons. Prenez-en un plus petit si votre PC manque de réactivité, un plus grand si vous voulez de meilleures réponses et que vous avez la mémoire nécessaire.

**Le téléchargement reste bloqué sur « Vérification du téléchargement » ?** Patientez. Les gros fichiers prennent une minute à vérifier.

**L'appairage affiche « trop d'appareils ».** La limite est de 16 appareils. Retirez-en un.

**Où se trouve l'icône dans la zone de notification ?** Cliquez sur la flèche près de l'horloge pour afficher les icônes cachées.

Si vous êtes toujours bloqué, utilisez **À propos > Copier la version**, puis écrivez à mindthaapp@gmail.com et collez la version dans votre
message.

---

## 18. Ce qui arrive plus tard

Ces fonctions sont prévues, mais elles ne sont pas encore dans l'application.

- **Catégories de modèles sur la page Modèles :** regroupées par usage (discussion et rédaction, code, raisonnement, vision, embeddings, voix)
  avec des filtres et une recherche.
- **Le choix du modèle qui répond**, et les modèles qui sollicitent de l'aide les uns les autres, dans AI Portal.
- **Version macOS.**

---

## 19. Assistance

- **Commentaires et idées :** À propos > **Envoyer des commentaires ou suggérer une idée**.
- **Questions d'assistance et de confidentialité :** mindthaapp@gmail.com.
- **Version :** À propos l'affiche, et **Copier la version** la place dans le presse-papiers pour l'inclure dans votre message.
- **Licences :** Portal AI Host inclut llama.cpp (licence MIT), qui fait tourner les modèles sur votre PC. Les modèles sont
  téléchargés sous leurs propres licences (Apache 2.0 ou MIT). Voir À propos.
