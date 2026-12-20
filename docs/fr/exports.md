# Exports

Le menu **Exporter**, à droite de la barre d'actions, est disponible après une simulation ou un tri, et dès qu'un
fichier DAT est choisi pour le DAT filtré du catalogue, l'audit du catalogue et le choix des fichiers d'un torrent. Ses
premières entrées exportent les résultats de la dernière exécution ; les trois dernières, sous un trait, n'ont besoin que
du DAT. Chacune n'est active que si son export est possible, et
le menu lui-même dès que l'une d'elles l'est. Aucun export n'est jamais écrit sur le DAT lu : choisir son fichier
comme cible est refusé, pour que le DAT reste entier.

![Le menu Exporter, avant toute simulation](../images/fr/export_menu.png)

## Rapport (JSON, CSV)...

Enregistre le résultat de la dernière exécution :

* **JSON** (`.json`) : chaque fichier avec son statut, sa raison, son titre, sa somme de contrôle et son chemin cible,
  plus les statistiques ; adapté aux scripts et à l'archivage.
* **CSV** (`.csv`) : le même tableau, à ouvrir dans un tableur.

Chaque fichier qu'un DAT reconnaît nomme aussi son DAT (champ `dat`, dernière colonne du CSV), avec un DAT seul comme
avec un [lot de DAT](#lot-de-dat) ; avec un lot, le JSON détaille en plus ce qui a été trouvé de chaque DAT.

Une [version patchée](patches.md) nomme son patch, son format et sa ROM d'origine (champs `patch`, `patch_format` et
`patched_from` du JSON ; trois dernières colonnes du CSV, présentes seulement quand l'exécution a des versions
patchées). Un jeu sur disque patché par plusieurs patchs les donne tous dans le même champ, séparés par ` | `, dans le
même ordre pour les trois.

## DAT de votre collection...

Génère un fichier DAT des ROMs de votre source que la dernière exécution a **retenues**, pour que d'autres
gestionnaires de ROMs puissent contrôler votre collection triée :

* **Logiqx XML** (`.xml`), le format le plus largement reconnu ;
* **ClrMamePro** (`.dat`).

Un fichier identifié par le DAT reprend sa taille et ses sommes de contrôle dans le DAT, sans être relu ; celles des
autres fichiers sont calculées pendant l'export. Une version patchée est écrite comme un fichier non identifié, dans un
jeu à son nom, avec ses propres sommes de contrôle : celles du fichier écrit par le tri, ou, après une simulation,
celles du résultat du patch, appliqué de nouveau dans un fichier temporaire. Avec un DAT MAME, chaque set retenu est écrit comme sa machine du DAT
(ROMs, disques, parent et BIOS), sans lire les archives ; un set merged est écrit avec les clones dont son archive
contient les ROMs. Le message final compte les fichiers du DAT comme un gestionnaire de ROMs : une ROM que MAME liste
plusieurs fois sous le même nom dans une machine compte pour une. Pendant l'export, une barre de progression montre les fichiers
déjà traités, et **Arrêter l'export** l'interrompt sans rien écrire. L'entrée est disponible dès qu'au moins un fichier
est retenu.

Le DAT suit les cases de la table : tant que des jeux sont décochés
([Trier une partie de la simulation](simulation-table.md#trier-une-partie-de-la-simulation)), il ne décrit que les jeux
cochés et les sets MAME dont ils ont besoin, les mêmes fichiers que ceux qu'écrirait **Trier la sélection**. Avec tous
les jeux cochés, il décrit toute la simulation.

## Miss List (TXT, CSV, fixdat)...

Liste les ROMs du DAT qui **manquent** à votre collection. Il faut un DAT et une exécution terminée. Trois formats sont
proposés :

* **Texte** (`.txt`) : un court en-tête (nom et version du DAT, totaux) puis un nom de ROM manquante par ligne ;
* **CSV** (`.csv`) : à ouvrir dans un tableur ;
* **Fixdat Logiqx XML** (`.xml`) : un DAT standard qui ne contient que les ROMs manquantes, regroupées par jeu avec leurs
  relations parent / clone. Chargez-le dans un autre gestionnaire de ROMs pour chercher exactement ce qui vous manque.

Les ROMs des jeux reconnus seulement par le nom d'un CHD (voir
[Conventions de nommage et fichiers DAT](naming-conventions-and-dats.md#fichiers-chd)) ne sont ni trouvées ni
manquantes : elles ne sont pas listées.

## DAT filtré du catalogue (sans source)...

Génère le DAT des jeux du **catalogue** (le fichier DAT choisi à l'étape Collection) que vos réglages gardent, **sans
simulation et sans lire la source** : les filtres, les langues et les pays, le 1G1R et, pour MAME, les filtres des
machines, les catégories, les notes et le volume s'appliquent aux jeux du DAT comme à une collection complète nommée
d'après lui. Chargez le résultat dans un gestionnaire de ROMs pour constituer ou
contrôler une collection des seuls jeux que vous voulez : RomSieve lui-même ne reconstruit jamais un set.

Les deux exports DAT décrivent des choses différentes :

| | DAT de votre collection | DAT filtré du catalogue |
|---|---|---|
| Il faut | Une exécution terminée | Un fichier DAT |
| Il décrit | Les fichiers de votre collection que l'exécution a retenus (les seuls jeux cochés, si certains sont décochés) | Les jeux du DAT que vos réglages garderaient |
| Vainqueur 1G1R | La meilleure version parmi celles que vous avez | La meilleure version du DAT |

Avec les mêmes réglages et une collection complète, les deux gardent les mêmes jeux. Sinon, ils diffèrent : les mêmes
réglages ne choisissent pas parmi les mêmes versions. Par exemple, avec les priorités FR, puis EU, puis US, et une
source qui n'a que *Zelda (USA)*, le DAT de votre collection nomme *Zelda (USA)* et le DAT filtré du catalogue *Zelda
(France)*, que vous n'avez pas ; un jeu absent de votre source ne figure que dans le second. Le DAT filtré du catalogue
décrit donc la collection à atteindre, à charger dans un gestionnaire de ROMs, et le DAT de votre collection ce que vous
avez. Quelques réglages sont sans effet sur le DAT filtré du catalogue :

* **Sets complets uniquement**, l'emprunt de disques propres et le critère « set multi-disques complet » : tout jeu du
  catalogue est complet.
* Les vérifications faites sur les fichiers (SHA-1, en-têtes copieurs, CHD lus) et les choix 1G1R manuels de la table
  des résultats.
* **Volume** (MAME) : la taille d'un set est celle de ses ROMs telle que le DAT la donne, avant compression, et ses CHD
  ne comptent pas, le DAT ne donnant pas leur taille.

Chaque jeu est écrit en entier, avec toutes ses ROMs (et les pistes d'un disque). Un set MAME est écrit comme sa machine
du DAT, à la manière d'un set non-merged : les sets dont il a besoin (devices dont il ne liste pas les ROMs) sont gardés
avec lui. Une relation vers un jeu écarté (le parent d'un clone gardé, le BIOS d'un jeu gardé) est retirée, le jeu se
suffisant alors à lui-même. L'en-tête du DAT garde son nom, suivi de « (RomSieve) », et sa version. Le format suit l'extension choisie : `.xml`
pour Logiqx XML, `.dat` pour ClrMamePro, `.txt` pour la [liste des noms de ses jeux](#liste-des-noms-des-jeux) (les DAT
d'un lot et ceux des listes de logiciels MAME s'écrivent dans un dossier : voir plus bas). Le pied de fenêtre montre
l'étape en cours, et **Arrêter l'export** l'interrompt sans rien écrire ; quand les réglages ne gardent aucun jeu, aucun
fichier n'est écrit.

### Liste des noms des jeux

Choisissez le type de fichier **Liste des noms des jeux (*.txt)** pour écrire, au lieu du DAT, les noms des jeux qu'il
contiendrait, un par ligne : les mêmes jeux, choisis de la même façon. La liste est faite pour un script qui la compare
aux fichiers d'une collection, pour trouver les jeux qui manquent et ceux qui n'ont rien à y faire.

* Chaque ligne est le nom d'un jeu tel que le DAT le donne, qui est aussi le nom de son fichier sans son extension dans
  un set No-Intro, Redump ou TOSEC : `Tetris (World) (Rev 1)` pour `Tetris (World) (Rev 1).gb` ou `.zip`. Un set ou un
  logiciel MAME est nommé par son nom court (`sf2`), comme son archive. Un jeu de plusieurs disques a un nom par disque,
  comme dans le DAT : un script qui compare la liste à une collection triée en sous-dossiers multi-disques ou en
  playlists doit regarder dedans.
* Les noms sont triés par point de code sans tenir compte des majuscules, puis en en tenant compte, pour que deux listes
  se comparent ligne à ligne. Le fichier est en UTF-8 sans indicateur d'ordre des octets, chaque ligne terminée par le
  saut de ligne du système : un fichier batch (cmd) qui lit des noms accentués ou dans d'autres écritures lance
  d'abord `chcp 65001`.
* Avec un lot de DAT ou des listes de logiciels MAME, RomSieve demande d'abord s'il faut écrire des **DAT filtrés** ou
  des **Listes des noms (.txt)**, puis le dossier : une liste par DAT ou par liste de logiciels à sa racine, nommée
  comme son DAT avec `.txt` (`Nintendo - Game Boy (RomSieve).txt`, `megadriv.txt`). Quand le dossier contient déjà des
  fichiers `.txt`, RomSieve les nomme et demande avant d'écrire : chaque liste remplace le fichier de son nom. Les DAT
  du dossier ne sont pas touchés.

Pour savoir pourquoi chaque jeu est gardé ou écarté, l'[audit du catalogue](#audit-du-catalogue-sans-source) fait le
même choix et le montre jeu par jeu. Avec un lot de DAT, il dit aussi quels jeux partagent leurs ROMs avec d'autres DAT
du lot. Un tri n'écrit un tel fichier qu'avec le premier DAT du lot qui le connaît, si bien que le DAT de votre
collection, même complète, peut différer sur ces jeux du DAT filtré du catalogue.

## Audit du catalogue (sans source)...

Montre ce que vos réglages font de chaque jeu du **catalogue**, sans lire la source ni écrire de fichier : les mêmes
choix que le DAT filtré du catalogue (section précédente), mais jeu par jeu, avec leurs raisons.
Il sert à relire vos réglages avant un tri : vérifier les choix du 1G1R, voir quels jeux un filtre écarte, trouver les
doublons d'un pack de DAT. L'entrée est disponible dès qu'un DAT est choisi à l'étape Collection, sans simulation.

![L'audit du catalogue](../images/fr/catalog_audit.png)

La fenêtre lance l'audit à son ouverture, avec les réglages du moment (filtres, langues et pays, 1G1R, DAT cochés dans
**Choisir les DAT…**), sans les choix 1G1R faits à la main dans la table. Le pied montre sa progression, DAT par DAT
pour un lot ; **Arrêter** l'interrompt, et fermer la fenêtre aussi. Une fois l'audit fait :

* **En haut**, le résumé : DAT, jeux, gardés, écartés et doublons ; pour un lot, les ROMs partagées entre DAT, les jeux
  qu'un tri rangerait dans un autre DAT et ceux partagés entre deux DAT ; enfin les anomalies du 1G1R (vainqueurs de
  plusieurs éditions, ou deux vainqueurs pour un même disque). Quand le 1G1R est désactivé, ou qu'aucune langue ni
  aucun pays prioritaire n'est choisi, il ne départage rien, et la ligne dit pourquoi.
* **À gauche**, **Tous les DAT**, puis chaque DAT avec ses jeux gardés sur ses jeux ; ⇄ marque un DAT dont des jeux
  partagent des ROMs avec d'autres DAT du lot, ⚠ un DAT qui a des anomalies. Le chemin du DAT est dans l'infobulle.
* **À droite**, les jeux du DAT choisi : leur statut (aux couleurs de la table de simulation), la raison, le critère du
  1G1R qui a décidé, le DAT et ce qu'en font les autres DAT du lot. La liste à droite de la recherche (**Tous les jeux**,
  **Gardés**, **Écartés**, **Doublons 1G1R**, **ROMs partagées avec d'autres DAT**, **Rangés dans un autre DAT**,
  **Anomalies du 1G1R**) ne garde que ces jeux. La recherche porte sur le nom du jeu, son DAT, son vainqueur, les autres DAT et jeux qui
  ont ses ROMs, et la raison, comme celle de la table.
* **En bas**, le détail du jeu sélectionné : statut et raison complète, clé de jeu (deux jeux de même clé sont
  départagés par le 1G1R), nombre et taille de ses ROMs, autres DAT qui les connaissent et DAT avec lequel un tri
  écrirait ses fichiers, autres jeux du même DAT qui ont ses ROMs, anomalie.

**Relancer l'audit** relit les réglages. **Exporter le rapport…** écrit l'audit affiché, sans le refaire, en CSV (une
ligne par jeu) ou en JSON (détaillé, avec les ROMs partagées et les anomalies) : le même rapport que la commande
`romsieve-cli audit`, dont la page [Ligne de commande](command-line.md#options-de-audit) décrit chaque champ, les règles
des [doublons entre DAT](command-line.md#doublons-entre-dat) et des [anomalies](command-line.md#anomalies-du-1g1r). Le
résultat de l'export s'affiche dans le pied de la fenêtre.

L'audit ne vérifie ni l'identification des fichiers ni les transferts : pour eux, lancez une simulation sur votre
collection. Il garde tous les jeux en mémoire : un pack TOSEC complet (plus de 4 000 DAT, un million de jeux) demande
environ une minute et 1 Go ; décochez des DAT dans **Choisir les DAT…** pour un audit plus léger.

## Choix dans un torrent (sans source)

L'entrée **Fichiers à télécharger d'un torrent (sans source)...** choisit, parmi les fichiers d'un torrent, ceux que vos
réglages gardent, **avant de les télécharger** : un torrent qui contient un set entier donne la liste des fichiers utiles, une
seule version par jeu par exemple. Le choix se fait d'après les noms que donne le fichier `.torrent` et d'après le DAT ;
RomSieve ne télécharge rien. Il écrit la liste de ces fichiers, sans accéder au réseau, ou les coche dans votre
qBittorrent, seulement quand vous le lui demandez. L'entrée est disponible dès qu'un DAT est choisi à l'étape Collection,
sans simulation.

1. Choisissez le DAT du set à l'étape **Collection**, et vos filtres, vos langues et vos pays comme pour un tri.
2. **Exporter** → **Fichiers à télécharger d'un torrent (sans source)...**, puis choisissez le fichier `.torrent`. Un
   lien magnet ne contient pas la liste des fichiers : il faut le fichier lui-même. Un torrent qui
   n'existe qu'en version 2 du format est refusé.
3. Dites ce que deviennent les fichiers choisis, une liste (un fichier `.txt`, dans les deux formes) ou qBittorrent :
   * **Pour aria2** : une liste à donner à [aria2](https://aria2.github.io/), qui ne télécharge alors que les fichiers
     choisis : `aria2c --input-file="liste.txt"`. Elle désigne le fichier `.torrent` par son chemin : laissez-le à sa
     place. aria2 enregistre les fichiers dans le dossier où vous lancez la commande, dans un sous-dossier au nom du
     torrent ; pour les enregistrer ailleurs, ajoutez `--dir` :
     `aria2c --dir="D:\Telechargements" --input-file="liste.txt"`.
   * **Chemins** : le chemin de chaque fichier dans le torrent, un par ligne, pour les cocher vous-même dans un autre
     logiciel.
   * **Envoyer à qBittorrent** : les coche dans qBittorrent, sur cet ordinateur ou sur un autre. Rien n'est écrit, et
     l'étape suivante n'est pas demandée : voir [Avec qBittorrent](#avec-qbittorrent).
4. Pour une liste, choisissez où l'écrire, puis s'il faut écrire un **rapport** à côté (même nom, en `.csv`).
5. Si le torrent contient des fichiers qui ne portent le nom d'aucun jeu du DAT, mais que vos réglages garderaient d'après
   leur nom, une fenêtre vous les propose : gardez cochés ceux que vous voulez télécharger (voir
   [Fichiers inconnus du DAT](#fichiers-inconnus-du-dat)), puis **Écrire la liste**, ou **Continuer** vers qBittorrent.
   **Annuler** arrête le choix sans rien écrire ni envoyer.

Le message de fin donne le nombre de fichiers à télécharger et leur taille, sur ceux du torrent, puis ce qui mérite un
coup d'œil : fichiers écartés, fichiers que le DAT ne connaît pas, jeux que le torrent n'a pas. Son texte peut être
sélectionné, pour copier la commande d'aria2. **Arrêter l'export**, dans le pied de fenêtre, interrompt le choix sans
rien écrire ; quand aucun fichier n'est choisi, rien n'est écrit non plus, et le message dit pourquoi.

### Avec qBittorrent

**Envoyer à qBittorrent** ouvre, une fois les fichiers choisis, une fenêtre qui donne ce choix à qBittorrent 5.0 ou plus
récent, par son interface web. Rien n'y change avant que vous cliquiez sur **Envoyer à qBittorrent** dans cette fenêtre.

![La fenêtre Envoyer à qBittorrent, pour un torrent que qBittorrent a déjà](../images/fr/qbittorrent_window.png)

1. Une seule fois, dans les options de qBittorrent, page **IU Web** : activez l'interface web, donnez-lui un nom
   d'utilisateur et un mot de passe, sans lesquels elle ne démarre pas, et cochez **Ignorer l'authentification pour les
   clients locaux**. Pour que seul votre ordinateur y accède, donnez-lui l'adresse IP `127.0.0.1`. Pour un qBittorrent sur
   une autre machine ou dans Docker, créez plutôt une **clé API** sur cette page (à partir de la version 5.2).
2. Donnez l'adresse de l'interface web, et la clé API s'il en faut une, puis **Tester la connexion**. Une connexion qui
   réussit est gardée : la fenêtre la refait d'elle-même la fois suivante. Quand elle échoue, la fenêtre dit pourquoi et ce
   qu'il faut régler ; elle reste ouverte pour réessayer.
3. **Dossier de téléchargement** : celui de qBittorrent si vous laissez le champ vide. Pour un qBittorrent sur une autre
   machine ou dans Docker, le chemin est celui que cette machine, ou son conteneur, voit (`/downloads/roms`), et non celui
   que voit votre ordinateur. **Parcourir...** montre alors les dossiers que voit qBittorrent, à partir du sien :
   double-cliquez sur un dossier pour l'ouvrir, puis **Choisir ce dossier** prend celui qui est sélectionné, ou celui qui
   est ouvert. RomSieve n'en crée aucun ; pour un nouveau dossier, ajoutez son nom à la fin du chemin, et qBittorrent le
   créera. Le bouton est grisé quand votre version de qBittorrent ne donne pas la liste de ses dossiers : écrivez alors le
   chemin. Sur cet ordinateur, le dossier ne peut ni être dans la destination du tri, ni la contenir : une purge
   déplacerait des fichiers que qBittorrent écrit. Un torrent que qBittorrent a déjà garde son dossier.

   Si qBittorrent garde les torrents incomplets à part (option **Conserver les torrents incomplets dans**), l'aperçu le
   dit : les fichiers y restent tant que tous les fichiers cochés ne sont pas reçus, puis qBittorrent les déplace dans le
   dossier du torrent. Quand qBittorrent ne trouve pas ce dossier, l'aperçu prévient, et la fenêtre demande confirmation
   avant d'envoyer le choix vers un dossier que vous avez écrit : qBittorrent le créera, mais dans Docker, un dossier qui
   n'est pas celui d'un volume partagé avec le conteneur reste dans le conteneur, et les fichiers n'arrivent jamais sur
   votre disque.
4. Lisez **Ce qui va changer dans qBittorrent**. Si des fichiers que RomSieve n'a pas choisis y sont déjà cochés, choisissez
   de les garder aussi ou de les décocher. Ceux que le DAT ne connaît pas sont comptés à part : vous les avez peut-être
   cochés à la main.
5. **Envoyer à qBittorrent**. Le torrent reste **à l'arrêt** : vérifiez sa sélection dans qBittorrent, puis démarrez-le.

* **RomSieve ne démarre ni ne supprime aucun torrent, et ne supprime aucun fichier.** Un torrent en cours dont la sélection
  change est arrêté ; un torrent dont la sélection est déjà la bonne n'est pas touché.
* **Pour télécharger d'autres jeux plus tard**, refaites le choix avec le même torrent : RomSieve le retrouve dans
  qBittorrent et n'y coche que ce qui manque.
* **Un fichier que qBittorrent a renommé**, parce que son système refuse son nom, n'est pas retrouvé : la fenêtre donne
  son chemin, à copier, et vous le cochez vous-même.
* **Fermer sans avoir envoyé** perd les cases que vous avez changées dans la fenêtre des fichiers inconnus : RomSieve demande
  alors confirmation.
* **La clé API** est gardée en clair avec l'adresse dans `qbittorrent.json`, à côté des réglages (lisible par vous seul sous
  Linux), jamais dans les réglages ni dans un profil. Elle n'est envoyée qu'à l'adresse avec laquelle elle est gardée :
  changer l'adresse vide le champ. Vers une autre machine en `http://`, elle passe en clair sur le réseau, et la fenêtre le
  dit. RomSieve ne demande jamais de mot de passe.
* Cochez aussi **Ajouter l'extension .!qB aux noms des fichiers incomplets** dans qBittorrent : RomSieve laisse alors ces
  fichiers hors du tri jusqu'à la fin de leur téléchargement.

En ligne de commande : [Envoi vers qBittorrent](command-line.md#envoi-vers-qbittorrent).

### Comment les fichiers sont choisis

* Un fichier est celui d'un jeu quand il porte le nom d'une de ses ROMs, quand l'archive ou l'image de disque (`.zip`,
  `.7z`, `.rar`, `.chd`, `.rvz`) porte le nom du jeu, ou quand il est dans un dossier qui porte ce nom. Les majuscules ne
  comptent pas, mais le nom doit être le même, à ce qui suit près : prenez un DAT d'une date proche de celle du torrent,
  surtout quand beaucoup de fichiers sont inconnus.
* Trois changements de noms des DAT sont reconnus, pour un torrent plus ancien que le DAT : `(v1.1)` devenu `(Rev 1)`
  (et `(v1.0)`, qui n'a plus de mention), `(Europe)` devenu `(Europe, Australia)`, et `(No EDC)`, qui n'a plus de mention.
  L'orthographe du titre peut aussi changer : ponctuation, accents, place des mots (`Pac-Man World 20th Anniversary` et
  `Pac-Man World - 20th Anniversary`, `La Cite` et `Cite, La`). Le rapport donne alors `former_name` dans la colonne
  `match`. Un nom qui peut désigner deux jeux du DAT n'est pas reconnu. Le tri donne ensuite aux fichiers leurs noms actuels, et
  [corrige le `.cue` d'un disque](naming-conventions-and-dats.md#supports-optiques).
* Un fichier non compressé doit aussi avoir la taille que donne le DAT, à un en-tête copieur près : une autre taille
  signale une autre version. La taille d'une archive, d'un CHD ou d'un RVZ n'apprend rien : seul son nom compte.
* Le 1G1R choisit **parmi les versions que contient le torrent**, comme le ferait un tri du torrent entier. Quand le DAT
  en a une meilleure, le fichier est choisi quand même, et le rapport nomme cette version.
* Un fichier d'accompagnement qui porte le nom d'un jeu (un `.sbi`, par exemple) suit son jeu.
* Un fichier que le DAT ne connaît pas n'est choisi que si vous le demandez : le rapport les liste tous.
* Avec un [lot de DAT](naming-conventions-and-dats.md#plusieurs-dat), un nom que plusieurs DAT connaissent revient à
  celui dont son dossier ou le torrent porte le nom, sinon à celui qui connaît le plus de fichiers de son dossier. Si rien ne
  les départage, le fichier est choisi dès que l'un de ces DAT garde son jeu.

### Fichiers inconnus du DAT

Un jeu dont le **titre** a changé dans le DAT depuis le torrent n'est pas reconnu : `Coupe du Monde FIFA 2002 (France)`
est devenu `2002 FIFA World Cup (France)`. RomSieve ne devine pas les titres, mais il peut choisir ces fichiers d'après
leur seul nom :

* vos filtres et le 1G1R s'appliquent aux mentions du nom (pays, langues, démo, révision…), avec les jeux reconnus : une
  version inconnue moins bonne qu'un jeu déjà choisi est laissée, et un jeu reconnu n'est jamais écarté pour elle ;
* avec le 1G1R, une version inconnue qui ne diffère d'un jeu déjà choisi que par son numéro n'est pas proposée, même plus
  récente : `Mortal Kombat Trilogy (Europe) (v1.1)` à côté de la `(v1.0)`. Le DAT la connaît peut-être sous un autre nom,
  et vous auriez téléchargé les deux. Elle reste parmi les **Autres fichiers inconnus**, où vous pouvez la cocher ;
* une fois les fichiers reçus, c'est le tri qui les identifie, **par leur contenu** : un jeu du DAT reçoit son nom actuel ;
* certains seront peut-être de trop : deux versions dont les titres diffèrent ne sont pas départagées, et un jeu absent
  du DAT restera non conforme ;
* ne sont jamais proposés : un fichier sans mention entre parenthèses, un CHD ou un RVZ, que le tri n'identifierait pas, et
  les fichiers d'un dossier que le DAT connaît peu, sans doute d'une autre plateforme.

La fenêtre **Fichiers inconnus du DAT** s'ouvre une fois les autres fichiers choisis, quand il y en a au moins un à
proposer :

* **Proposés** montre ces fichiers, cochés d'avance : décochez ceux que vous ne voulez pas. **Autres fichiers inconnus**
  montre ceux que vos réglages écartent, avec la raison (démo, langue, autre version préférée…), pour en reprendre un ;
  **Cochés** montre ce que vous avez retenu.
* **Choisis, du même titre** nomme les fichiers déjà choisis qui portent ce titre : le fichier est peut-être de trop.
* Un disque en plusieurs fichiers tient sur une seule ligne, avec son `.sbi`. Laissez la souris sur un nom pour voir les
  chemins dans le torrent.
* **Tout cocher** et **Tout décocher** agissent sur les lignes affichées, donc sur ce que trouve la recherche. La barre
  d'espace change la case des lignes sélectionnées.
* En bas, le nombre de fichiers à télécharger et leur taille suivent vos cases.

Vos cases ne valent que pour ce choix : elles ne sont pas gardées pour la fois suivante. En ligne de commande,
`--include-unknown` choisit tous les fichiers proposés.

Dans le rapport, les fichiers proposés ont `kept_by_name` dans la colonne `match`, choisis ou non, et les autres que vous
avez cochés ont `chosen_by_hand`.

### Ce que ce choix ne fait pas

* **Une archive qui contient un set entier** n'est qu'un seul fichier du torrent : rien ne peut y être choisi. Quand aucun
  fichier ne porte le nom d'un jeu, le message le dit.
* **Les DAT MAME et les listes de logiciels** ne sont pas pris en charge, et grisent l'entrée : un set peut contenir les
  jeux d'autres sets, ce qu'un torrent ne dit pas.
* Les choix 1G1R faits à la main dans la table et le 1G1R entre les DAT d'une plateforme ne comptent pas, comme pour le
  DAT filtré du catalogue.
* Le contenu n'est pas vérifié : c'est le tri qui le fait, sur les fichiers reçus. Le message compte les fichiers choisis
  qu'il n'identifiera pas : un RVZ, que RomSieve ne lit pas, un CHD quand **Identifier les CHD par leur nom** (*Options
  avancées*) est décoché, et un fichier d'accompagnement, absent du DAT.

### Trier les fichiers recus

Une fois les fichiers téléchargés, ajoutez leur dossier comme source et triez comme d'habitude. En mode **Hard link**,
la collection triée ne prend pas de place en plus et le torrent peut continuer d'être partagé, à condition que les deux dossiers soient
sur le même disque ; cochez **Compléter une destination non vide** pour compléter une collection déjà triée. Pour un
torrent d'archives, cochez aussi **Conserver les archives contenant un seul jeu** : sans cette option, leur contenu est
extrait, ce qui prend la place d'une seconde copie.

* **Un téléchargement en cours** est laissé hors de l'analyse : un fichier accompagné d'un fichier `<nom>.aria2`, ou qui
  a l'extension `.!qB`, `.part` ou `.crdownload`. Il n'est ni trié, ni isolé dans `_unmatched/`, et le journal le nomme.
  Un jeu sur disque dont une piste est encore en cours attend tout entier.
* **aria2 ne tient qu'un seul fichier `.aria2` pour le dossier d'un torrent** : il ne dit pas quels fichiers sont
  complets, et reste là après le téléchargement d'une partie des fichiers. RomSieve lit donc ce dossier, et dit seulement
  que son téléchargement n'est peut-être pas fini : attendez la fin avant de trier. L'extension que certains logiciels
  donnent aux fichiers incomplets évite ce doute.
* **Un fichier que vous n'avez pas choisi peut rester là, incomplet**, à côté des autres, parfois avec sa taille normale :
  un torrent est découpé en morceaux qui chevauchent deux fichiers. Il est non conforme. L'option
  `--bt-remove-unselected-file=true` d'aria2 supprime ces fichiers à la fin ; sinon, décochez **Isoler les fichiers non
  conformes dans _unmatched** pour ne pas les copier.
* **Pour télécharger plus tard d'autres fichiers du même torrent** dans le même dossier, avec une liste plus longue,
  ajoutez `--check-integrity=true` à la commande d'aria2. Sans elle, après `--bt-remove-unselected-file=true`, aria2
  croit avoir déjà les morceaux supprimés et annonce complets des fichiers qui ne le sont pas. La même option répare ces
  fichiers.

## Listes de logiciels MAME

Avec des [listes de logiciels MAME](naming-conventions-and-dats.md#listes-de-logiciels-mame), une liste ou un dossier
de listes, le DAT de votre collection et le DAT filtré du catalogue demandent un **dossier**, pas un fichier : un DAT
par liste s'écrit à sa racine, au nom de la liste (`megadriv.xml`, `gamegear.xml`...), comme MAME les cherche. L'en-tête de chaque DAT ne porte que le nom de la liste :
un gestionnaire de ROMs peut nommer le dossier d'un DAT d'après son en-tête, et MAME ne trouve les logiciels d'une liste
que dans le dossier de ce nom.

* Quand les listes viennent des fichiers de MAME lui-même (son dossier `hash`, ou la sortie de `mame -getsoftlist`),
  les DAT s'écrivent comme des **listes de logiciels MAME**, le format que MAME lit dans son dossier `hash` : chaque
  logiciel gardé est recopié tel quel du fichier de MAME, avec ses parties, ses zones de données et ses
  caractéristiques, et un clone dont le parent est écarté perd son `cloneof`. Le dossier peut être donné à MAME comme
  `hashpath`. Sinon (DAT SabreTools), ils s'écrivent en Logiqx XML. Le format ClrMamePro n'est pas proposé pour les
  listes : il perdrait ce dont MAME a besoin.
* Quand le dossier contient déjà des DAT, RomSieve les nomme et demande avant d'écrire : le DAT de chaque liste
  exportée remplace celui du même nom, et les autres restent. Après l'export, le journal nomme les DAT du dossier que
  l'export n'a pas remplacés : un gestionnaire de ROMs qui lit le dossier les lit aussi, retirez donc ceux des listes
  que vous ne voulez plus.
* RomSieve n'écrit jamais sur les fichiers d'où les listes ont été lues : choisissez un autre dossier que le dossier
  `hash` de MAME.
* Le fixdat (**Miss List (TXT, CSV, fixdat)...**, `.xml`) s'écrit en un fixdat par liste à laquelle il manque quelque chose,
  nommé `fixDat_<liste>.xml`, dans le dossier du fichier choisi. La Miss List nomme chaque logiciel avec sa liste
  (`gamegear/shinobi`).

## Lot de DAT

Avec un [lot de DAT](naming-conventions-and-dats.md#plusieurs-dat), le DAT de votre collection, le DAT filtré du
catalogue et le fixdat demandent un **dossier** : un DAT par DAT du lot s'écrit à sa racine, même quand le lot est lu
avec ses sous-dossiers, nommé d'après son en-tête : `Nintendo - Game Boy (Filtered).xml` pour le DAT de votre
collection, `Nintendo - Game Boy (RomSieve).xml` pour le DAT filtré du catalogue, `fixDat_Nintendo - Game Boy.xml` pour
le fixdat. Chaque DAT garde le format de celui qu'il décrit (Logiqx XML ou ClrMamePro) ; le fixdat s'écrit toujours en
Logiqx XML.

* Le DAT de votre collection ne compte que les DAT dont un fichier a été retenu, le DAT filtré du catalogue ceux dont un
  jeu est gardé.
* La Miss List et le fixdat ne listent que les DAT où il manque des ROMs et où au moins un jeu a été trouvé : un DAT
  complet n'a rien à lister, et la liste d'un DAT dont la source n'a aucun jeu serait le DAT entier. Le journal compte
  les DAT ainsi laissés de côté. La Miss List texte a une section par DAT, la Miss List CSV une colonne `dat`.
* RomSieve refuse d'écrire ces DAT dans le dossier du lot ou dans l'un de ses sous-dossiers : le tri suivant les
  lirait comme des DAT du lot.
* Le DAT filtré du catalogue lit, choisit et écrit les DAT du lot l'un après l'autre, sans les garder tous en mémoire ;
  les fichiers ne prennent leur nom qu'à la fin, si bien qu'un export arrêté n'écrit rien.

## Depuis la ligne de commande

`romsieve-cli run` produit les mêmes exports avec `--report`, `--miss-list` et `--fixdat`, et
`romsieve-cli dat --output <fichier>` le DAT filtré du catalogue (un dossier pour un lot ou des listes de logiciels
MAME), ou la liste des noms de ses jeux avec un fichier `.txt` (`--names` pour un dossier), et
`romsieve-cli audit --output <fichier>` le rapport d'audit du catalogue.
`romsieve-cli torrent --torrent <fichier>` choisit les fichiers d'un torrent à télécharger : voir
[Ligne de commande](command-line.md).
