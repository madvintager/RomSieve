# Réglages et profils

Cette page décrit les préférences, les options avancées, les réglages que RomSieve garde, les profils, les mises à jour
et RetroAchievements.

## Préférences

La barre en haut de la fenêtre contient le menu **Profil**, avec **Enregistrer comme profil…** et **Charger un profil…**
(voir les profils nommés, plus bas), et le bouton **Préférences…**, qui ouvre la fenêtre des préférences. Ses
changements s'appliquent aussitôt ; **Fermer** la referme.

* **Interface** :
  * **Langue** : English, Français ou Español. Au premier lancement, RomSieve prend la langue du système (l'anglais pour
    une autre langue). Toute l'interface bascule aussitôt, y compris les lignes déjà écrites dans le journal des
    opérations et les statuts du tableau.
  * **Thème** : *Clair*, *Sombre*, ou *Système* (suit le réglage du système d'exploitation).
* **Mises à jour** : **Vérifier les mises à jour au démarrage** et **Vérifier maintenant** (voir [les nouvelles
  versions](#nouvelles-versions)).
* **Analyse des fichiers** : **Calcul des CRC** (voir les réglages de performance, plus bas). Contrairement aux autres
  préférences, c'est une option de tri : elle est enregistrée dans les profils, et charger un profil peut la modifier.
* **RetroAchievements** : la clé de votre compte et le téléchargement des données que compare le cadre RetroAchievements
  de la page Filtres (voir [RetroAchievements](#retroachievements), plus bas).
* **À propos** : la version de RomSieve et sa licence (logiciel libre sous GNU GPL v3, fourni sans aucune garantie).
  **Licences des composants tiers** ouvre `THIRD-PARTY-NOTICES.txt`, livré à côté de RomSieve : les mentions de droits
  d'auteur et les textes des licences des composants qu'il contient (voir [l'installation](installation.md)). Si aucune
  application ne l'ouvre, RomSieve donne son chemin, pour l'ouvrir avec un éditeur de texte.

![La fenêtre des préférences](../images/fr/preferences.png)

![Le thème sombre](../images/fr/window_dark.png)

## <a id="options-avancees"></a>Options avancées

Dans l'étape *Collection*, le bouton **Options avancées**, à droite de *Scanner récursivement les sous-dossiers*, ouvre
un panneau par-dessus la page avec les réglages d'identification dont la plupart des collections n'ont pas besoin :
**Inspecter les archives (ZIP, 7z, RAR)**, **Vérifier le SHA-1**, **Vérifier le contenu des archives** et **Identifier
les CHD par leur nom**. **Vérifier les fichiers copiés** est une case de l'étape *Sortie*, sous *Conflits*. Cliquez en
dehors du panneau pour le refermer.

Le bouton indique combien de ces options diffèrent de leur valeur par défaut, par exemple **Options avancées (2
modifiées)**, et son infobulle les nomme : une option qui agit ne passe pas inaperçue.

## Réglages enregistrés

Vos dossiers, filtres, choix 1G1R, modèle d'arborescence, langue, thème et disposition de la fenêtre sont enregistrés
dans `config.json` à la fermeture de RomSieve et avant chaque tri réel, et restaurés au lancement suivant (voir
[l'emplacement des fichiers de RomSieve](installation.md#emplacement-des-fichiers-de-romsieve)). RomSieve s'ouvre
toujours sur l'étape **Collection**, quelle que soit l'étape affichée à sa fermeture.

Pour revenir aux réglages par défaut, fermez RomSieve et supprimez `config.json`.

Un `config.json` illisible (modifié à la main et devenu un JSON invalide, par exemple) ne bloque pas RomSieve : il
s'ouvre avec les réglages par défaut et le signale par un avertissement dans le journal. Comme ces réglages remplaceront
le fichier à la fermeture, RomSieve en garde d'abord une copie à côté, `config.unreadable-<date>-<heure>.json`. Pour
retrouver vos réglages, fermez RomSieve, corrigez la copie et renommez-la `config.json`. Si même la copie est impossible
(fichier verrouillé par un autre programme), RomSieve ne remplace pas le fichier de toute la session.

## <a id="profils-nommes"></a>Profils nommés

Un profil enregistre les **options de tri** des étapes de réglage (dossiers, DAT, mode, filtres, 1G1R, modèle...) sous
un nom, pour passer d'une collection ou d'une configuration à l'autre en un clic. Il n'enregistre ni la langue, ni le
thème, ni la disposition de la fenêtre, mais il enregistre le **Calcul des CRC** de la fenêtre des préférences, qui est
une option de tri : charger un profil peut le modifier.

* **Enregistrer comme profil…** : enregistre les options actuelles. La boîte de dialogue s'ouvre dans le dossier
  `profiles` à côté de `config.json` ; donnez un nom au profil (par exemple `Amiga 1G1R.json`). RomSieve affiche ensuite
  la commande qui l'utilise en [ligne de commande](command-line.md) : `romsieve-cli run --profile "Amiga 1G1R"`.
* **Charger un profil…** : remplace les options des étapes par celles d'un profil. Une option absente du fichier prend
  sa valeur par défaut. Charger un profil avec d'autres dossiers sources oublie les choix 1G1R manuels ; les mêmes
  sources dans un autre ordre ne sont pas d'autres sources.

Les profils sont de simples fichiers JSON, au même format que `config.json` : vous pouvez les copier sur un autre
ordinateur, les versionner ou les modifier à la main. Seuls les profils du dossier `profiles` sont utilisables avec
`--profile` ; un profil enregistré ailleurs peut tout de même être chargé depuis l'interface.

Un profil enregistré par une version précédente de RomSieve se lit comme `config.json` : voir [Configuration d'une
version précédente](#configuration-dune-version-precedente).

Un nom de profil peut contenir des lettres, des chiffres, des espaces, des tirets et des parenthèses, mais aucun des
caractères `/ \ : * ? " < > |` ni aucun nom réservé de Windows (`CON`, `NUL`...).

## <a id="configuration-dune-version-precedente"></a>Configuration d'une version précédente

`config.json` et les profils portent la version de leur format, `config_version`. Un fichier qui ne l'a pas (écrit à la
main) est lu au format actuel : une option qui lui manque garde sa valeur par défaut. Un fichier d'une version
précédente est mis au format actuel à sa lecture, sans changer le résultat d'un tri. Il garde donc, pour trois options,
une autre valeur qu'une nouvelle configuration :

| Option | Nouvelle configuration | Configuration d'une version précédente |
|---|---|---|
| [Filtrer aussi les fichiers absents du DAT](filters.md#fichiers-absents-du-dat) | cochée | décochée |
| [Machine ZX Spectrum](filters.md#machine-zx-spectrum) | *ZX Spectrum 128K, +2* | *Toutes les machines* |
| [Catégories du DAT](filters.md#jeux-applications-et-add-ons) | `Add-Ons` exclue | aucune catégorie exclue |

Un fichier écrit par une version plus récente de RomSieve est lu avec un avertissement, dans le journal de l'interface
ou dans la sortie de la ligne de commande. Les options que cette version ne connaît pas sont ignorées, et le
`config.json` qu'elle enregistre ne les contient plus.

## Nouvelles versions

RomSieve peut vous signaler la publication d'une nouvelle version sur GitHub :

* **Vérifier maintenant**, dans la fenêtre des préférences, vérifie aussitôt : la fenêtre des
  [nouveautés](#notes-de-version) s'ouvre, ou RomSieve vous indique que vous avez déjà la dernière version.
* **Vérifier les mises à jour au démarrage** (activé par défaut) vérifie au lancement de RomSieve, en arrière-plan, si
  la dernière vérification date de plus de 6 heures. Rien ne s'affiche si aucune nouvelle version n'est disponible, ni
  si GitHub est injoignable : une vérification qui échoue est retentée au lancement suivant.

Quand une nouvelle version est disponible, un bandeau apparaît en haut de la fenêtre. RomSieve se souvient de cette
version : le bandeau revient à chaque lancement, sans nouvelle vérification, tant que la version n'est ni installée ni
ignorée.

* **Voir les nouveautés** affiche [ce qui change](#notes-de-version) dans la nouvelle version.
* **Ignorer** masque le bandeau et n'annonce plus cette version au démarrage ; la suivante sera annoncée. **Vérifier
  maintenant** l'affiche toujours.
* La croix masque le bandeau jusqu'au prochain lancement.

### Notes de version

La fenêtre **Nouvelle version de RomSieve** affiche les notes de la nouvelle version, et celles de chaque version
publiée depuis la vôtre si vous en avez sauté, la plus récente en tête. Les notes sont en anglais, quelle que soit la
langue de l'interface, et leur texte peut être sélectionné et copié. Elles sont lues sur GitHub à l'ouverture de la
fenêtre ; si GitHub est injoignable, la fenêtre le dit.

* **Ouvrir la page de la version** ouvre la page de la version dans votre navigateur, avec ses téléchargements.
* **Ignorer cette version** a le même effet que **Ignorer** dans le bandeau.
* **Plus tard** ferme la fenêtre ; le bandeau reste.

RomSieve ne télécharge et n'installe jamais rien de lui-même. Une vérification demande seulement à l'API de GitHub la
dernière version publiée, et la fenêtre la liste des versions ; la requête transmet la version de RomSieve et aucune
information sur votre collection. Les préversions ne sont pas annoncées. Décochez **Vérifier les mises à jour au
démarrage** pour que RomSieve n'accède à Internet que si vous le lui demandez.

## RetroAchievements

La section **RetroAchievements** des préférences télécharge les données que comparent les options du cadre
[RetroAchievements](filters.md#retroachievements) de la page Filtres : pour chaque système, les jeux qui ont des succès
et les empreintes des dumps qu'ils reconnaissent.

1. Créez au besoin un compte sur [retroachievements.org](https://retroachievements.org).
2. **Où trouver ma clé ?** ouvre la page des réglages de votre compte, qui donne sa clé de l'API web (*Web API Key*).
   Copiez-la dans **Clé de l'API**, où elle s'affiche masquée.
3. **Mettre à jour les données** télécharge les systèmes des DAT No-Intro du tri, que nomme la phrase sous le bouton, ou
   tous les systèmes que RomSieve compare avec **Tous les systèmes**. La progression s'affiche système par système, et
   **Arrêter** interrompt la mise à jour en gardant les systèmes déjà téléchargés ; fermer les préférences l'arrête
   aussi.

La liste des systèmes téléchargés donne ensuite la date et le nombre de jeux de chacun, et la ligne sous le titre la
date des plus anciens.

RomSieve n'accède à RetroAchievements que par ce bouton, ou par la commande
[`retroachievements update`](command-line.md#options-de-retroachievements) : jamais au lancement, ni pendant une
simulation ou un tri. Pour ménager le service, une mise à jour demande un système à la fois, avec une pause entre deux,
ne redemande pas un système téléchargé il y a moins de 24 heures, et s'arrête au premier refus. Le bouton est grisé,
avec sa raison dans son info-bulle :

* sans clé ;
* quand RetroAchievements a demandé d'attendre : jusqu'à la date qu'il a donnée, une heure à défaut ;
* sans système à télécharger : aucun DAT No-Intro d'une [plateforme couverte](filters.md#dat-couverts), et **Tous les
  systèmes** décochée ;
* quand chaque système voulu a été téléchargé il y a moins de 24 heures : l'info-bulle donne la date de la prochaine
  mise à jour possible.

Une mise à jour qui échoue le dit sous le bouton (clé refusée, attente demandée, erreur du serveur, pas de réponse), et
les systèmes déjà téléchargés gardent leurs données. Les jeux et leurs empreintes changent peu : le journal d'une
simulation ne conseille une mise à jour qu'au-delà de 30 jours.

* **La clé** est gardée en clair dans `retroachievements.json`, à côté des réglages (lisible par vous seul sous Linux),
  jamais dans `config.json` ni dans un profil, et n'apparaît dans aucun message. Elle est enregistrée à la fermeture des
  préférences et au début d'une mise à jour ; videz le champ pour la retirer.
* **Les données** sont gardées dans `retroachievements_cache.json`, à côté du cache des sommes de contrôle (voir
  [l'emplacement des fichiers](installation.md#emplacement-des-fichiers-de-romsieve)), et ne sont jamais élaguées : un
  système que vous ne demandez plus garde ses données.
* **Tous les systèmes** est gardée d'une session à l'autre, mais n'est pas un réglage de tri : un profil ne la change
  pas.

## Réglages de performance

Deux options n'agissent que sur la vitesse, jamais sur le résultat :

* **Calcul des CRC**, dans la fenêtre des préférences : nombre de fichiers analysés en même temps (1 pour un disque dur
  mécanique, davantage pour un SSD ou un NAS).
* **Inspecter les archives (ZIP, 7z, RAR)**, dans les options avancées de l'étape *Collection* : désactivez-la si vos
  archives ne contiennent pas de ROMs, pour gagner du temps.

Trois autres options échangent de la vitesse contre de la sûreté : **Vérifier le SHA-1** et **Vérifier le contenu des
archives** (options avancées de l'étape *Collection*), et **Vérifier les fichiers copiés** (étape *Sortie*) (voir
[Conventions de nommage et fichiers DAT](naming-conventions-and-dats.md) et [Destination et
transferts](destination-and-transfers.md)).
