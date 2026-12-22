# Ligne de commande

`romsieve-cli` exécute la même analyse et le même tri que l'interface, sans fenêtre : sur un NAS, sur un serveur via
SSH, ou dans une tâche planifiée. Il utilise les réglages de l'interface (ou un [profil](settings-and-profiles.md)), et
ne fait qu'une **simulation** tant que vous n'ajoutez pas `--execute`.

## Commandes

| Commande | Rôle |
|---|---|
| `romsieve-cli run` | Simule le tri (par défaut) ou l'exécute (`--execute`) |
| `romsieve-cli undo` | Affiche le dernier tri réel ; l'annule avec `--yes` |
| `romsieve-cli dat` | Écrit le DAT filtré du catalogue (`--output`), ou la liste des noms de ses jeux (`.txt`), sans lire la source |
| `romsieve-cli audit` | Écrit l'[audit du catalogue](#options-de-audit) (`--output`) : ce que vos réglages font de chaque jeu de chaque DAT, et pourquoi, sans lire la source |
| `romsieve-cli torrent` | Choisit les [fichiers d'un torrent à télécharger](#options-de-torrent) (`--torrent`) selon vos réglages, et écrit leur liste (`--output`) ou les [coche dans qBittorrent](#envoi-vers-qbittorrent) (`--qbittorrent`), sans rien télécharger |
| `romsieve-cli quarantine` | Affiche la quarantaine des purges de la destination ; la vide avec `--empty --yes` |
| `romsieve-cli profiles` | Liste les profils enregistrés |
| `romsieve-cli patches` | Simule le tri et liste ses [patchs](patches.md) : non appliqués, avec les ROMs proposées, appliqués, avec leur ROM, et écartés ; enregistre vos choix (`--link --rom`, `--ignore`, `--auto`, avec `--yes`) ; avec `--name-from-notes --yes`, écrit le CRC32 dans le nom des IPS appliqués grâce à leur readme |
| `romsieve-cli retroachievements status` | Affiche les [données RetroAchievements](#options-de-retroachievements) téléchargées, sans accéder au réseau |
| `romsieve-cli retroachievements update` | Télécharge les données RetroAchievements des systèmes des DAT No-Intro des réglages, ou de tous avec `--all-systems` |
| `romsieve-cli --help` | Affiche l'aide (aussi `run --help`...) |
| `romsieve-cli --version` | Affiche la version |

## Exemples

```bash
# Simulation avec les réglages de l'interface, rapport et ROMs manquantes exportés
romsieve-cli run --report rapport.json --miss-list manquantes.txt

# Tri réel avec un profil enregistré depuis l'interface (« Enregistrer comme profil… »)
romsieve-cli run --profile "Amiga 1G1R" --execute

# D'autres dossiers, DAT ou mode de transfert que ceux des réglages
romsieve-cli run -s /roms/arrivee -d /roms/triees --dat "Commodore - Amiga.dat" --mode zip --execute

# Plusieurs sources triées ensemble, dans cet ordre, à la place de celles des réglages
romsieve-cli run -s /roms/arrivee -s /mnt/nas/roms -s /roms/ancienne-collection --execute

# Appliquer les patchs d'un dossier, et n'écrire que les versions patchées
romsieve-cli run --patches /roms/patchs --patch-only --execute

# Simuler sans appliquer les patchs, en gardant le dossier des patchs des réglages
romsieve-cli run --no-patches

# Un lot de DAT : tout un pack TOSEC, sous-dossiers compris, rangé comme le pack
romsieve-cli run --dat /dats/TOSEC --dat-recursive --dir-dat-mirror --execute
# ... ou deux de ses DAT seulement
romsieve-cli run --dat /dats/No-Intro --dat-only "Nintendo - Game Boy" --dat-only "Nintendo - Game Boy Color"
# ... ou le pack quotidien No-Intro tel qu'il a été téléchargé, sans l'extraire
romsieve-cli run --dat "No-Intro Love Pack (PC XML).zip" --dat-only "Nintendo - Game Boy"

# Compléter une destination non vide, ou la purger d'abord (son contenu est mis de côté dans _purged/)
romsieve-cli run --execute --append
romsieve-cli run --execute --purge --yes

# Les patchs d'une simulation
romsieve-cli patches --patches /roms/patchs

# Appliquer un IPS à une ROM, écarter un patch, puis oublier ce choix
romsieve-cli patches --patches /roms/patchs --link "Jeu (T-Fr).ips" --rom "Jeu (Japan).sfc"   # affiche le choix
romsieve-cli patches --patches /roms/patchs --link "Jeu (T-Fr).ips" --rom "Jeu (Japan).sfc" --yes
romsieve-cli patches --patches /roms/patchs --ignore "Jeu (Hack).bps" --yes
romsieve-cli patches --patches /roms/patchs --auto "Jeu (Hack).bps" --yes

# Le CRC32 écrit dans le nom des IPS appliqués grâce à leur readme, pour d'autres outils
romsieve-cli patches --patches /roms/patchs --name-from-notes          # affiche les nouveaux noms
romsieve-cli patches --patches /roms/patchs --name-from-notes --yes    # renomme

# Annuler le dernier tri réel
romsieve-cli undo           # affiche ce qui serait annulé
romsieve-cli undo --yes     # l'annule

# Quarantaine des purges de la destination (dossier _purged)
romsieve-cli quarantine                         # affiche ce qu'elle contient
romsieve-cli quarantine --empty --yes           # la vide définitivement
romsieve-cli quarantine -d /mnt/roms/sorted     # celle d'une autre destination

# DAT filtré du catalogue : les jeux du DAT que les réglages gardent, sans source ni simulation
romsieve-cli dat --output "Amiga (RomSieve).xml"
romsieve-cli dat --profile "Amiga 1G1R" --dat "Commodore - Amiga.dat" -o amiga-1g1r.dat
romsieve-cli dat --dat /dats/No-Intro -o /dats/No-Intro-1G1R      # un lot : un dossier, un DAT par DAT
romsieve-cli dat --dat "Nintendo - Game Boy.dat" -o "Game Boy (1G1R).txt"   # les noms des jeux gardés, un par ligne
romsieve-cli dat --dat /dats/No-Intro -o /listes/No-Intro --names           # un lot : une liste de noms par DAT

# Données RetroAchievements : leur état, puis leur mise à jour (clé dans la variable d'environnement, ou celle de l'interface)
romsieve-cli retroachievements status
romsieve-cli retroachievements update --dat "Nintendo - Game Boy.dat"
romsieve-cli retroachievements update --all-systems --quiet

# Audit du catalogue : ce que les réglages font de chaque jeu, et les ROMs que les DAT d'un lot partagent
romsieve-cli audit --dat /dats/TOSEC --dat-recursive -o audit-tosec.csv --quiet
romsieve-cli audit --profile "Amiga 1G1R" --dat /dats/TOSEC --dat-recursive --dat-only "Commodore Amiga - Games - [ADF]" -o amiga.json

# Fichiers d'un torrent à télécharger : une version par jeu, choisie d'après le DAT avant le téléchargement
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat"                      # affiche le bilan
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat" -o liste.txt --report rapport.csv
aria2c --input-file=liste.txt   # aria2 ne télécharge que les fichiers choisis
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat" --collection ~/roms/gb -o liste.txt   # seulement ce qui manque à votre collection
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat" --qbittorrent        # montre ce qui changerait dans qBittorrent
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat" --qbittorrent --yes  # l'envoie ; le torrent reste à l'arrêt
```

`quarantine` lit la destination des réglages ou du profil (`--profile`), ou celle de `--destination`.

## Options de `dat`

| Option | Rôle |
|---|---|
| `-o`, `--output <fichier>` | Fichier à écrire (obligatoire) : `.xml` pour Logiqx XML, `.dat` pour ClrMamePro, `.txt` pour la [liste des noms des jeux gardés](exports.md#liste-des-noms-des-jeux), un par ligne. Avec des [listes de logiciels MAME](naming-conventions-and-dats.md#listes-de-logiciels-mame), le **dossier** à la racine duquel s'écrit un DAT par liste (`megadriv.xml`...), comme des listes de logiciels MAME quand elles ont été lues dans les fichiers `hash` de MAME, sinon en Logiqx XML ; avec un [lot de DAT](naming-conventions-and-dats.md#plusieurs-dat), le **dossier** où s'écrit un DAT par DAT du lot, chacun dans le format du sien. Un fichier `.xml`, `.dat` ou `.txt` est alors refusé (code 2), et les DAT du dossier que l'export n'a pas remplacés sont nommés |
| `--names` | Écrit les noms des jeux gardés, un par ligne, au lieu du DAT : pour un lot de DAT ou des listes de logiciels MAME, un `.txt` par DAT ou par liste dans le dossier `--output` (les DAT du dossier ne sont pas touchés) ; pour un DAT seul, une sortie `.txt` revient au même, et `--names` avec une sortie `.xml` ou `.dat` est refusé (code 2) |
| `-p`, `--profile <nom>` | Utilise un profil enregistré au lieu des réglages de l'interface |
| `--dat <fichier>` | Fichier DAT du catalogue, ou dossier ou archive (ZIP, 7z, RAR) de DAT : un lot No-Intro, Redump ou TOSEC, ou des listes de logiciels MAME ; une archive d'un seul DAT est ce DAT |
| `--dat-recursive` | Lit aussi les DAT des sous-dossiers du dossier de DAT ; une archive est toujours lue entière |
| `--dat-only <nom>` | N'utilise que ce DAT du lot (voir `run`) |
| `--categories <fichier>` | Fichier de catégories des machines MAME |
| `--ratings <fichier>` | Fichier de notes des machines MAME |

`dat` ne lit ni la source ni la destination : voir [Exports](exports.md) pour ce que contient le DAT filtré. Quand les
réglages ne gardent aucun jeu, aucun fichier n'est écrit et le code de sortie est 4.

## Options de `audit`

`audit` fait le même choix que le [DAT filtré du catalogue](exports.md). Il applique vos réglages (filtres, langues et
pays, 1G1R, filtres des machines MAME) aux jeux du DAT, comme à une collection complète nommée d'après lui, et garde
exactement les mêmes jeux. Au lieu d'un DAT, il écrit un **rapport** qui dit, pour chaque jeu de chaque DAT, s'il est
gardé ou écarté et pourquoi, quelle version le 1G1R préfère et quel critère a décidé. Pour un [lot de
DAT](naming-conventions-and-dats.md#plusieurs-dat), il dit aussi quels jeux partagent des ROMs avec d'autres DAT du lot,
et avec quel DAT un tri écrirait leurs fichiers. Il sert à relire vos réglages sur tout un catalogue, sans collection :
vérifier les choix du 1G1R, repérer les jeux qu'un filtre écarte, trouver les doublons d'un pack de DAT. Dans
l'interface, **Exporter** → **Audit du catalogue (sans source)...** montre le même audit dans une fenêtre (voir
[Exports](exports.md#audit-du-catalogue-sans-source)).

| Option | Rôle |
|---|---|
| `-o`, `--output <fichier>` | Rapport à écrire (obligatoire) : `.json` (détaillé, avec les ROMs partagées et les anomalies) ou `.csv` (une ligne par jeu). Une autre extension est refusée avant toute lecture (code 2) |
| `-p`, `--profile <nom>` | Utilise un profil enregistré au lieu des réglages de l'interface |
| `--dat <fichier>` | Fichier DAT du catalogue, ou dossier ou archive (ZIP, 7z, RAR) de DAT : un lot No-Intro, Redump ou TOSEC, ou des listes de logiciels MAME |
| `--dat-recursive` | Lit aussi les DAT des sous-dossiers du dossier de DAT ; une archive est toujours lue entière |
| `--dat-only <nom>` | N'audite que ce DAT du lot (voir `run`). Répétable |
| `--categories <fichier>` | Fichier de catégories des machines MAME |
| `--ratings <fichier>` | Fichier de notes des machines MAME |

`audit` ne lit ni la source ni la destination, et n'écrit que le rapport : un audit arrêté (Ctrl+C) ou un rapport
impossible à écrire (code 4) ne laisse aucun fichier. Il ne vérifie donc ni l'identification des fichiers (sommes de
contrôle, archives, en-têtes copieurs) ni les transferts : pour eux, lancez une simulation sur une collection. Sur un
pack TOSEC complet (plus de 4 000 DAT, un million de jeux), il dure environ une minute, et le rapport JSON pèse
plusieurs centaines de Mo : préférez le CSV, ou `--dat-only` pour quelques DAT.

### Contenu du rapport

Chaque jeu de chaque DAT (un set par machine MAME) a une ligne du CSV, ou une entrée du JSON :

| Champ | Contenu |
|---|---|
| `dat`, `game` | Le DAT et le nom du jeu dans le DAT |
| `title`, `game_key` | Le titre lu dans le nom, et la clé qui regroupe les versions d'un même jeu : deux jeux de même clé sont départagés par le 1G1R |
| `roms`, `size_bytes` | Le nombre de ses ROMs (celles qui n'ont jamais été dumpées ne comptent pas) et leur taille totale |
| `version`, `publisher`, `date`, `system`, `country`, `language`, `dump_status` | Ce que le nom dit de la version |
| `status` | `valid` (gardé), `excluded` (écarté par un filtre ou par le 1G1R) ou `duplicate` (autre dump d'un disque que le 1G1R garde) |
| `status_reason`, `status_reason_key` | La raison, comme la table de simulation l'affiche (dans la langue de `--lang`), et sa clé, la même dans toutes les langues, pour filtrer (`reason.1g1r_discarded`, `reason.crack_excluded`...) |
| `is_1g1r_winner`, `winner`, `eliminated_by` | Si le jeu est la version que le 1G1R garde ; sinon la version qui l'a écarté et le critère qui a décidé (`language`, `country`, `good_dump`... ; vide pour un jeu qu'un filtre écarte) |
| `sorted_with`, `also_in`, `duplicate` | Pour un lot : voir [Doublons entre DAT](#doublons-entre-dat) |
| `same_dat_games` | Les autres jeux du même DAT qui ont une de ses ROMs (une compilation et ses jeux, par exemple) |
| `anomaly` | Voir [Anomalies du 1G1R](#anomalies-du-1g1r) |

Dans le CSV, les listes sont jointes par ` | `. Le JSON omet les champs vides. Il donne en plus, pour chaque DAT, ses
nombres de jeux gardés et écartés, par raison (`reasons`) et par critère du 1G1R (`eliminated_by`), puis la liste des
ROMs partagées entre DAT (`shared_roms`), les anomalies (`anomalies`) et les totaux (`summary`). Le champ
`settings.one_game_one_rom` dit si le 1G1R a réellement départagé les versions.

### Doublons entre DAT

Dans un tri avec un lot, chaque fichier est écrit avec le **premier DAT du lot** (dans l'ordre de leurs chemins) qui le
connaît par sa taille et son CRC32 (et son SHA-1, quand il est vérifié). Les pistes d'un `.cue`, d'un `.gdi` ou d'un
`.ccd` suivent leur descripteur. Un jeu dont un autre DAT du lot connaît aussi les ROMs n'arrive donc pas toujours dans
le dossier de son DAT. Le rapport le dit pour chaque jeu :

* `also_in` : les autres DAT du lot qui connaissent une de ses ROMs ;
* `sorted_with` : les DAT avec lesquels un tri écrirait ses fichiers, quand ce n'est pas le sien ;
* `duplicate` :
  * `elsewhere` quand tous ses fichiers iraient dans un autre DAT (le jeu n'arrive jamais dans le sien) ;
  * `split` quand une partie seulement y irait (le jeu est partagé entre deux DAT) ;
  * `shared` quand d'autres DAT connaissent ses ROMs sans que ses fichiers changent de DAT (un DAT qui vient après lui,
    ou une piste qui suit son descripteur).

Le JSON détaille chaque ROM partagée (`shared_roms`) : les jeux de chaque DAT qui l'ont, et le DAT où un tri écrirait
chacun de leurs fichiers. L'audit ne lit pas le contenu des descripteurs : il compte qu'un descripteur nomme toutes les
ROMs de son jeu, ce qui est le cas dans les DAT Redump et TOSEC.

### Anomalies du 1G1R

Quand le 1G1R départage les versions (la case est cochée et une [langue ou un pays
prioritaire](languages-regions-1g1r.md#langues-et-pays-prioritaires) est choisi), l'audit vérifie ses choix. Les
vainqueurs d'un jeu viennent d'une seule édition, et chaque disque (ou face de disque) a un seul vainqueur. Un jeu qui
manque à l'une de ces règles est signalé par un avertissement, compté dans le bilan et marqué dans le rapport
(`anomaly` : `several_editions` ou `two_winners_for_one_medium`) ; le code de sortie reste 0. Quand la case est
décochée, ou sans langue ni pays prioritaire, le 1G1R n'agit pas, et le bilan dit laquelle de ces raisons l'explique.

Le bilan, écrit même avec `--quiet`, donne :

* les nombres de DAT et de jeux gardés et écartés ;
* les cinq raisons les plus fréquentes (par leur clé) ;
* pour un lot, les ROMs partagées et les jeux qu'un tri rangerait dans un autre DAT ;
* la ligne du 1G1R, puis le chemin du rapport.



## Options de `torrent`

`torrent` choisit les fichiers d'un torrent à télécharger : ceux des versions que vos réglages gardent parmi celles
qu'il contient, d'après leurs noms et le DAT seul. Rien n'est téléchargé. Les règles sont celles de l'interface (voir
[Torrents](torrents.md)). `--qbittorrent` donne ce choix à qBittorrent (voir [Envoi vers
qBittorrent](#envoi-vers-qbittorrent)).

| Option | Rôle |
|---|---|
| `-t`, `--torrent <fichier>` | Fichier `.torrent` à lire (obligatoire), pas un lien magnet |
| `-o`, `--output <fichier>` | Liste des fichiers choisis à écrire (`.txt`, une autre extension est refusée, code 2). Sans elle, seul le bilan est affiché |
| `--format <forme>` | Forme de la liste : `aria2` (par défaut), à donner à `aria2c --input-file`, ou `paths`, un chemin du torrent par ligne. Demande `--output` |
| `--report <fichier>` | Rapport à écrire en plus de la liste (`.csv`) : ce qui est décidé de chaque fichier du torrent. Demande `--output` |
| `--include-unknown` | Choisit aussi les [fichiers inconnus du DAT](torrents.md#fichiers-inconnus-du-dat) que les filtres et le 1G1R garderaient d'après leur nom. Sans elle, le bilan en donne le nombre |
| `--collection <dossier>` | Compare le torrent à votre collection : les jeux que ce dossier contient déjà ne sont pas choisis (voir [Comparaison avec votre collection](#comparaison-avec-votre-collection)). Répétable |
| `--better-versions` | Avec `--collection`, choisit aussi les versions que vos réglages préfèrent à celles que vous avez. Sans elle, le bilan en donne le nombre |
| `-p`, `--profile <nom>` | Utilise un profil enregistré au lieu des réglages de l'interface |
| `--dat <fichier>` | Fichier DAT du torrent, ou dossier ou archive (ZIP, 7z, RAR) de DAT : un lot No-Intro, Redump ou TOSEC. Un DAT MAME et les listes de logiciels sont refusés (code 3) |
| `--dat-recursive` | Lit aussi les DAT des sous-dossiers du dossier de DAT ; une archive est toujours lue entière |
| `--dat-only <nom>` | N'utilise que ce DAT du lot (voir `run`). Répétable |

Le bilan, écrit même avec `--quiet`, donne le nombre de fichiers à télécharger et leur taille, puis, quand il y en a,
les fichiers écartés, inconnus du DAT ou d'une autre taille, et les jeux que le torrent n'a pas. Quand aucun fichier
n'est choisi, rien n'est écrit et le code de sortie est 4. Les versions forcées et les jeux décochés dans l'interface ne
comptent pas : la commande ne suit que vos réglages.

### Comparaison avec votre collection

Avec `--collection`, RomSieve lit les fichiers de votre collection et ne choisit dans le torrent que ce qui lui manque :

* **Les dossiers** sont lus avec leurs sous-dossiers, archives comprises, et jamais modifiés. Vos jeux sont reconnus par
  leur contenu, comme pour un tri, quel que soit le nom des fichiers ; un CHD ou un RVZ l'est par son nom. Un dossier
  absent est refusé (code 3). Le dossier source de vos réglages n'est pas lu : donnez-le s'il fait partie de votre
  collection.
* **Un jeu que vous avez dans une version que vos réglages gardent** n'est pas choisi. Si le torrent en a une meilleure,
  le bilan le dit, et `--better-versions` la choisit.
* **Un jeu incomplet** est repris quand le torrent en a plus de fichiers que vous. D'un jeu de plusieurs disques, seuls
  les disques qui vous manquent sont choisis.
* **Quand votre collection a déjà tout**, rien n'est écrit ni envoyé à qBittorrent, et le code de sortie est 4, comme
  chaque fois qu'aucun fichier n'est choisi.
* **Après le téléchargement**, triez les fichiers reçus avec votre collection, comme deux sources, vers une nouvelle
  destination, quand le bilan le demande. Un disque reçu seul ne fait pas un jeu complet, et une meilleure version ne
  remplace la vôtre que si le tri voit les deux.

```bash
romsieve-cli torrent -t set.torrent --dat gb.dat --collection ~/roms/gb --collection /mnt/nas/gb -o liste.txt
aria2c --input-file=liste.txt --dir ~/telechargements
romsieve-cli run --dat gb.dat --source ~/telechargements --source ~/roms/gb --source /mnt/nas/gb --destination ~/roms/gb-complet   # simulation
```

### Envoi vers qBittorrent

Avec `--qbittorrent`, RomSieve coche les fichiers choisis dans qBittorrent (5.0 ou plus récent), par son interface web,
sous Windows comme sous Linux. Sans `--yes`, il s'y connecte, montre ce qui changerait et sort en code 6.

| Option | Rôle |
|---|---|
| `--qbittorrent` | Montre ce que changerait l'envoi du choix à qBittorrent, et l'envoie avec `--yes`. `--output`, `--report` et `--include-unknown` restent utilisables |
| `--qbittorrent-url <adresse>` | Adresse de l'interface web ; par défaut, celle que garde la fenêtre **Envoyer à qBittorrent** de l'interface, sinon `http://127.0.0.1:8080`. Une adresse qui contient un nom d'utilisateur ou un mot de passe est refusée |
| `--save-path <dossier>` | Dossier où télécharger un torrent que qBittorrent n'a pas encore ; par défaut, celui de qBittorrent. Chemin complet sur l'ordinateur où il tourne, ou dans son conteneur (`/downloads`). Sur cet ordinateur, il ne doit chevaucher la destination du tri ni dans un sens ni dans l'autre. L'aperçu prévient quand qBittorrent ne trouve pas ce dossier |
| `--keep-checked` | Pour un torrent déjà présent, garde aussi les fichiers cochés que RomSieve n'a pas choisis |
| `--replace-checked` | Pour un torrent déjà présent, décoche les fichiers que RomSieve n'a pas choisis, même ceux que vous avez cochés à la main |
| `-y`, `--yes` | Envoie le choix |

* **Une seule fois**, dans les options de qBittorrent, page **IU Web** : activez l'interface web, donnez-lui un nom
  d'utilisateur et un mot de passe, sans lesquels elle ne démarre pas, et cochez **Ignorer l'authentification pour les
  clients locaux**. Pour un qBittorrent sur une autre machine, créez plutôt une clé API (à partir de la version 5.2) et
  donnez-la dans la variable d'environnement `ROMSIEVE_QBITTORRENT_API_KEY`. Sans elle, la clé que garde l'interface
  sert, pour l'adresse avec laquelle elle est gardée seulement. Avant la 5.2, ajoutez l'adresse de votre ordinateur à
  **Ignorer l'authentification pour les clients de sous-réseaux en liste blanche**. RomSieve ne demande jamais de mot de
  passe.
* **Le torrent reste à l'arrêt**, et un torrent en cours dont la sélection change est arrêté : vous le démarrez
  vous-même. RomSieve ne supprime ni torrent ni fichier.
* **Des fichiers déjà cochés que RomSieve n'a pas choisis** : il faut dire ce qu'ils deviennent, par `--keep-checked` ou
  `--replace-checked`. Sans l'une des deux, la commande donne le total dans les deux cas et sort en code 2.
* **Un fichier que qBittorrent a renommé**, parce que son système refuse son nom, n'est pas retrouvé : le reste du choix
  est envoyé, la commande nomme ce fichier, à cocher vous-même, et sort en code 4.
* **Quand la sélection est déjà la bonne**, rien n'est changé et le code de sortie est 0.

```bash
# qBittorrent dans Docker ou sur un NAS, avec une clé API gardée hors de l'historique du shell
ROMSIEVE_QBITTORRENT_API_KEY="$(cat ~/.qbt-key)" romsieve-cli torrent -t set.torrent --dat gb.dat --qbittorrent \
  --qbittorrent-url http://nas:8080 --save-path /downloads/roms --yes
```

### Contenu du rapport de torrent

Une ligne par fichier du torrent, dans son ordre, puis une ligne par jeu que vos réglages garderaient et que le torrent
n'a pas :

| Champ | Contenu |
|---|---|
| `number`, `path`, `size_bytes` | Le numéro du fichier dans le torrent, à partir de 1, son chemin et sa taille ; pour un jeu absent, seulement la taille de ses ROMs |
| `status` | `chosen` (choisi), `excluded` (écarté par un filtre ou par le 1G1R), `owned` (déjà dans votre collection, si elle est comparée au torrent), `size_differs` (d'une autre taille que celle du DAT), `unknown` (aucun jeu de ce nom dans le DAT) ou `missing` (jeu que le torrent n'a pas) |
| `match` | Ce qui désigne le jeu du fichier : `rom_name` (nom d'une ROM), `game_name` (nom de l'archive ou de l'image de disque), `former_name` (ancien nom du jeu, que le DAT a changé depuis, ou autre orthographe de son titre), `folder` (dossier) ou `companion` (fichier au nom du jeu, que le DAT ne liste pas) ; `kept_by_name` pour un fichier inconnu du DAT que les options garderaient d'après son nom, choisi seulement avec `--include-unknown` (l'interface peut aussi écrire `chosen_by_hand`, pour un autre fichier inconnu que vous avez coché) |
| `game`, `dat`, `other_dats` | Le jeu et son DAT ; les autres DAT du lot qui connaissent ce nom, quand rien ne les départage |
| `reason`, `reason_key` | Pourquoi la version est gardée ou écartée, dans la langue de `--lang`, et la clé de cette raison, la même dans toutes les langues |
| `better_version` | Pour un fichier choisi, la meilleure version du DAT que le torrent n'a pas |
| `sort_issue` | Pourquoi le tri n'identifiera pas le fichier une fois reçu : `chd_by_name_off` (CHD, avec **Identifier les CHD par leur nom** décoché), `rvz_not_read` ou `companion` |
| `owned_version` | Avec `--collection`, la version du jeu que vous avez |

## Options de `patches`

`patches` prend les options de `run` qui choisissent ce qui est simulé (`--profile`, `--source`, `--destination`,
`--dat`, `--dat-recursive`, `--dat-only`, `--dir-dat-mirror`, `--chd`, `--patches`, `--categories`, `--ratings`,
`--frontend`), sans rien écrire dans la destination. Il exige un dossier des patchs et un DAT (code 3 sinon), et refuse
un tri MAME. Il applique les patchs même quand **Appliquer les patchs** est décoché dans les réglages.

| Option | Rôle |
|---|---|
| `--link <patch>` | Applique cet IPS, ce xdelta ou ce PPF à la ROM que donne `--rom`, quoi que disent son nom et son readme (voir [Choisir la ROM du patch](patches.md#choisir-la-rom-du-patch)). Un seul par commande ; refusé pour un UPS, un BPS ou un PPF dont une seule ROM a l'extrait, qui désigne lui-même sa ROM, et pour un xdelta fait à partir d'un descripteur (code 2) |
| `--rom <ROM>` | La ROM de `--link` : son nom, ou le CRC32 de la forme pour laquelle le patch a été fait (8 chiffres hexadécimaux). Une ROM à en-tête copieur a deux formes : son nom est refusé (code 2), avec ses deux CRC32 |
| `--ignore <patch>` | Écarte ce patch, quel que soit son format : la prochaine simulation ne l'applique pas (voir [Ne pas appliquer un patch](patches.md#ne-pas-appliquer-un-patch)). Répétable |
| `--auto <patch>` | Oublie votre choix pour ce patch : il s'applique de nouveau d'après ce qu'il enregistre, son nom ou son readme. Répétable ; refusé pour un patch sans choix (code 2) |
| `--name-from-notes` | Montre le nom que prendrait chaque IPS appliqué grâce à son readme, avec le CRC32 de sa ROM (`Hack.ips` devient `Hack [47e70e08].ips`), pour d'autres outils. Un IPS rangé dans une archive n'est pas renommé. Ne se combine pas avec les choix (code 2) |
| `-y`, `--yes` | Enregistre les choix, ou renomme les IPS de `--name-from-notes`. Sans lui, la commande montre ce qu'elle ferait, et le code de sortie est 6 |

La liste donne :

* pour chaque patch non appliqué, sa raison et les ROMs proposées pour un IPS, un xdelta ou un PPF, chacune avec ce qui
  la propose ;
* pour chaque patch appliqué, sa ROM et ce qui la désigne (le patch lui-même, l'extrait qu'il contient, son nom, son
  readme ou votre choix) ;
* puis les patchs écartés.

Une ROM proposée n'est jamais prise d'office : choisissez-la avec `--link --rom`, ou dans la fenêtre **Patchs** de
l'interface. Un patch se désigne par son chemin dans le dossier des patchs ou par son nom, sans tenir compte des
majuscules. Un patch inconnu, un nom que portent plusieurs patchs, un patch illisible ou nommé deux fois sont refusés
(code 2), et rien n'est enregistré. Vos choix vont dans `patch_links.json`, à côté du fichier de réglages utilisé
(`--config`) : aucun fichier de patch n'est modifié. Un choix impossible à enregistrer, ou un renommage refusé (nom déjà
pris, par exemple), donne le code 4.

## Options de `retroachievements`

`retroachievements status` affiche :

* d'où vient la clé de l'API : la variable d'environnement, le fichier de l'interface, ou aucune, jamais la clé
  elle-même ;
* chaque système téléchargé avec son numéro chez RetroAchievements, son nombre de jeux et la date de ses données ;
* si RetroAchievements a demandé d'attendre, la date à partir de laquelle une mise à jour est de nouveau possible.

Il n'accède pas au réseau.

`retroachievements update` télécharge les données que comparent les options du cadre
[RetroAchievements](filters.md#retroachievements), comme le bouton **Mettre à jour les données** des
[préférences](settings-and-profiles.md#retroachievements), avec les mêmes règles :

* un système à la fois ;
* aucun système téléchargé il y a moins de 24 heures redemandé (ce n'est pas une erreur : la ligne du système dit *déjà
  à jour*) ;
* rien avant la date que RetroAchievements a donnée ;
* arrêt au premier refus.

Ce sont, avec ce bouton, les seuls accès de RomSieve au réseau pour ces données.

| Option | Rôle |
|---|---|
| `--all-systems` | Télécharge tous les systèmes dont RomSieve calcule l'empreinte, et non seulement ceux des DAT No-Intro des réglages |
| `-p`, `--profile <nom>` | Prend les DAT d'un profil enregistré au lieu de ceux des réglages de l'interface |
| `--dat <fichier>` | Fichier DAT, ou dossier ou archive de DAT, dont les systèmes sont téléchargés |
| `--dat-recursive` | Lit aussi les DAT des sous-dossiers du dossier de DAT |
| `--dat-only <nom>` | Ne prend que ce DAT du lot (voir `run`). Répétable ; sans lui, les DAT gardés du lot |

Seuls les DAT No-Intro d'une [plateforme couverte](filters.md#dat-couverts) ont un système ; sans aucun, et sans
`--all-systems`, la commande sort en code 3. La clé vient de la variable d'environnement `ROMSIEVE_RA_API_KEY`, sinon du
fichier `retroachievements.json` qu'enregistre l'interface, à côté du fichier de réglages utilisé (`--config`) ; sans
clé, la commande sort en code 3. Il n'y a pas d'option pour la donner, qui resterait dans l'historique du shell, et la
ligne de commande ne l'écrit jamais. Les données vont dans `retroachievements_cache.json`, à côté du cache des sommes de
contrôle.

Une clé refusée, une attente demandée par RetroAchievements, une erreur du serveur ou du réseau donnent le code 4 ; les
lignes des systèmes en échec s'affichent même avec `--quiet`, et les systèmes déjà téléchargés gardent leurs données.
**Ctrl+C** arrête la mise à jour (code 5) en gardant les systèmes déjà téléchargés.

```bash
# Dans un script, la clé ne passe que par l'environnement, lue ici dans un fichier que vous seul pouvez lire
ROMSIEVE_RA_API_KEY="$(cat ~/.ra-key)" romsieve-cli retroachievements update --profile "Game Boy" --quiet
```

`run` n'a pas d'option RetroAchievements : il lit les données déjà téléchargées quand **Utiliser les données
RetroAchievements** est coché dans les réglages ou le profil.

## Options de `run`

| Option | Rôle |
|---|---|
| `--execute` | Trie réellement. Sans elle, rien n'est écrit. |
| `-p`, `--profile <nom>` | Utilise un profil enregistré au lieu des réglages de l'interface |
| `-s`, `--source <dossier>` | Dossier source. Répétable : plusieurs sources triées ensemble, dans cet ordre, qui remplacent toutes celles des réglages ; le bilan les nomme, même avec `--quiet` ([Plusieurs sources](sources.md#plusieurs-sources)) |
| `-d`, `--destination <dossier>` | Dossier de destination |
| `--dat <fichier>` | Fichier DAT, ou dossier ou archive (ZIP, 7z, RAR) de DAT : un lot No-Intro, Redump ou TOSEC, ou des listes de logiciels MAME ; une archive d'un seul DAT est ce DAT ([DAT dans une archive](naming-conventions-and-dats.md#dat-dans-une-archive)). Une seule fois. |
| `--dat-recursive` | Lit aussi les DAT des sous-dossiers du dossier de DAT (un lot) ; une archive de DAT est toujours lue entière |
| `--dat-only <nom>` | Ne trie qu'avec ce DAT du lot, désigné par le nom de son en-tête, sans tenir compte des majuscules. Répétable ; remplace les DAT décochés des réglages. Un nom absent du lot est refusé (code 2), avec les noms du lot |
| `--dir-dat-mirror` | Place le dossier de chaque DAT du lot sous les dossiers de son chemin dans le dossier ou l'archive de DAT. Refusé (code 2) quand **Un dossier par DAT** est décoché dans les réglages, ou avec un frontend (`--frontend`, ou celui des réglages) |
| `--chd <dossier>` | Dossier des CHD d'une collection MAME, s'ils ne sont pas dans la source |
| `--patches <dossier>` | Dossier des [patchs](patches.md) (IPS, UPS, BPS, xdelta, PPF) à appliquer aux ROMs identifiées, même quand **Appliquer les patchs** est décoché dans les réglages |
| `--patch-only` | N'écrit que les versions patchées des jeux qui en ont : ni leur ROM d'origine, ni (avec le 1G1R) la ROM retenue pour leur jeu |
| `--no-patches` | N'applique aucun patch, sans changer le dossier des patchs des réglages (refusé avec `--patches`, code 2) |
| `--categories <fichier>` | Fichier de catégories des machines MAME (`catver.ini`, `catlist.ini`) |
| `--ratings <fichier>` | Fichier de notes des machines MAME (`bestgames.ini`) |
| `--mode <mode>` | `copy`, `move`, `hardlink`, `symlink` ou `zip` |
| `--preserve-archives` | Conserve les archives source contenant un seul jeu sans les extraire (modes copy, move, hardlink, symlink) |
| `--frontend <frontend>` | Range chaque DAT dans le dossier que ce frontend donne à sa plateforme ([Pour un frontend](destination-and-transfers.md#pour-un-frontend)) : `none`, `batocera`, `retropie`, `es-de`, `recalbox` ou `mister`. Remplace le frontend des réglages le temps de l'exécution ; une autre valeur est refusée (code 2), avec la liste |
| `--append` | Complète une destination non vide |
| `--purge` | Purge d'abord une destination non vide (exige `--execute` et `--yes`) |
| `-y`, `--yes` | Confirme une purge ou une annulation (et, avec `patches`, un renommage) |
| `--force-foreign-purge` | Autorise la purge d'un dossier sans le marqueur `.romsieve` |
| `--report <fichier>` | Exporte le rapport (`.json` ou `.csv`) |
| `--miss-list <fichier>` | Exporte les ROMs manquantes (`.txt` ou `.csv`, exige un DAT) |
| `--fixdat <fichier>` | Exporte le fixdat des ROMs manquantes (exige un DAT) ; avec des listes de logiciels MAME ou un lot de DAT, le dossier où s'écrit un fixdat par liste ou par DAT (`fixDat_megadriv.xml`...) |

Options communes à toutes les commandes :

| Option | Rôle |
|---|---|
| `--config <fichier>` | Un autre fichier de réglages. Ses profils, ses journaux, ses rapports d'erreur et son cache des sommes de contrôle sont ceux situés à côté de lui. |
| `--lang <fr\|en\|es>` | Langue des messages (par défaut, celle de l'interface, sinon l'anglais) |
| `-q`, `--quiet` | N'affiche que les avertissements, les erreurs et le bilan |

Tous les autres réglages (filtres, 1G1R, modèle, dossier des versions patchées, conflits...) viennent du fichier de
réglages ou du profil : préparez-les dans l'interface, puis enregistrez-les comme profil.

Avec un [lot de DAT](naming-conventions-and-dats.md#plusieurs-dat), le bilan donne, après les totaux, une ligne par DAT
où un jeu a été trouvé (*Nintendo - Game Boy : 12 jeux trouvés, 14/1 600 ROMs (0,9 %)*), puis le nombre des autres DAT.
Avec `--miss-list` ou `--fixdat`, une ligne compte les DAT complets et ceux sans aucun jeu trouvé, qui n'ont rien à
exporter.

Quand les patchs sont appliqués, une ligne du bilan compte les versions patchées et les patchs non appliqués (*Patchs :
2 versions patchées, 1 patch non appliqué.*) ; chaque patch non appliqué a sa ligne dans le journal.

Avec un [frontend](destination-and-transfers.md#pour-un-frontend), le bilan se termine par *Frontend : MiSTer*, suivi
des remarques de l'exécution, même avec `--quiet` : les DAT qui gardent leur nom faute de plateforme, les archives que
le frontend ne lit pas, et les dossiers qui réunissent plusieurs DAT.

Avec les [données RetroAchievements](filters.md#retroachievements), le bilan le dit (*RetroAchievements : données
utilisées par le critère 1G1R*, avec *seules les versions reconnues gardées* quand le filtre est coché), suivi des
lignes RetroAchievements de l'exécution, même avec `--quiet`. Elles donnent la date des données, et pour chaque DAT les
fichiers reconnus et non reconnus, ou pourquoi rien n'a été comparé.

## Garde-fous

* Sans `--execute`, rien n'est écrit.
* Chaque source doit exister et le DAT doit être trouvé. Deux sources ne doivent pas se chevaucher (la même deux fois,
  ou l'une dans l'autre avec un scan récursif), et la destination ne doit chevaucher ni une source, ni le dossier des
  patchs. Quand les patchs sont appliqués, un dossier des versions patchées qui sortirait de la destination (chemin
  absolu, `..`, `_purged` comme premier dossier...) est refusé en code 3, pour `run` comme pour `patches`. Un dossier de
  DAT que le tri refuserait (deux DAT du même nom, un DAT de machines MAME, des listes de logiciels mêlées à d'autres
  DAT, tous les DAT décochés) est refusé avant tout, en code 3.
* Un tri réel dans une destination non vide exige `--append`, ou `--purge --yes` ; un dossier sans le marqueur
  `.romsieve` exige en plus `--force-foreign-purge` pour être purgé. **Compléter une destination non vide**, coché dans
  la configuration ou le profil, ne dispense pas de `--append`, comme l'interface demande encore confirmation ; et
  `--purge --yes` purge la destination même quand cette option est cochée.
* `undo` se contente d'afficher le tri à annuler tant que `--yes` n'est pas ajouté. Après une annulation incomplète
  (fichier verrouillé, emplacement d'origine occupé), `undo --yes` reprend les seules opérations restantes.
* `patches` n'enregistre aucun choix et ne renomme rien sans `--yes` ; `--name-from-notes` ne touche qu'au nom des IPS
  du dossier des patchs.
* `quarantine --empty` exige `--yes`, et ne touche qu'à la quarantaine d'une destination marquée par RomSieve : le
  contenu supprimé ne pourra plus être remis en place par l'annulation des tris qui l'ont purgé.
* `dat`, `audit` et `torrent` ne lisent ni la source ni la destination ; `torrent --collection` lit les dossiers donnés,
  sans rien y modifier.
* Seuls `retroachievements update` et `torrent --qbittorrent` accèdent au réseau, le second à la seule adresse de votre
  qBittorrent ; aucune commande n'affiche ni n'écrit une clé d'API.
* `torrent --qbittorrent` ne change rien dans qBittorrent sans `--yes`.
* **Ctrl+C** arrête l'exécution proprement : le fichier en cours d'écriture est supprimé.

## Codes de sortie

| Code | Signification |
|---|---|
| 0 | Succès |
| 1 | Erreur inattendue (un rapport d'erreur est enregistré dans `crashes/` à côté des réglages, et son chemin affiché) |
| 2 | Arguments invalides (option inconnue, valeur invalide, options incompatibles, `--dat` répété, `--dat-only` sans lot ou d'un DAT absent, `--dir-dat-mirror` sans dossier par DAT ou avec un frontend, `--frontend` d'une valeur inconnue, format d'export non pris en charge (dont un rapport d'`audit` ni `.json` ni `.csv`), `dat --names` avec une sortie `.xml` ou `.dat`, `dat --output` sur le DAT lu, `torrent --output` qui n'est pas un `.txt` ou qui remplacerait le torrent ou le DAT, `torrent --report` qui n'est pas un `.csv`, `torrent --format` ou `--report` sans `--output`, `--better-versions` sans `--collection`, une option de qBittorrent sans `--qbittorrent`, des fichiers déjà cochés dans qBittorrent sans `--keep-checked` ni `--replace-checked`, `patches --link` sans `--rom`, d'un patch qui désigne lui-même sa ROM ou fait à partir d'un descripteur, ou d'une ROM inconnue, ambiguë ou à deux formes, `patches` d'un patch inconnu ou ambigu, `--auto` sans choix enregistré, `--name-from-notes` avec un choix, `--no-patches` avec `--patches`) |
| 3 | Configuration invalide (fichier de réglages ou profil absent ou illisible, source, DAT ou destination introuvable, dossier ou archive de DAT refusé, DAT ou `.torrent` illisible, DAT MAME avec `torrent`, dossier de `--collection` introuvable, dossiers qui se chevauchent, modèle qui commence par `_purged` ou `.romsieve`, dossier des versions patchées qui sortirait de la destination, `retroachievements update` sans clé ou sans système à télécharger, adresse ou clé de qBittorrent mal formée, dossier de `--save-path` refusé) |
| 4 | Terminé, mais des fichiers sont en erreur (dont un tri arrêté par une destination pleine ou un journal impossible à écrire), un export a échoué (ou `dat` n'a gardé aucun jeu, ou `torrent` n'a choisi aucun fichier), des opérations n'ont pas pu être annulées ou des éléments de la quarantaine n'ont pas pu être supprimés, `retroachievements update` a échoué (clé refusée, attente demandée, erreur du serveur ou du réseau), qBittorrent est injoignable, a refusé ou a renommé des fichiers choisis |
| 5 | Interrompu (Ctrl+C) |
| 6 | Confirmation requise (`--yes`, `--append` / `--purge --yes`, `--force-foreign-purge`, `quarantine --empty`, `patches --link`, `--ignore`, `--auto` ou `--name-from-notes`, ou `torrent --qbittorrent` sans `--yes`) |
| 7 | Rien à annuler |

Par exemple, dans un script :

```bash
romsieve-cli run --profile "Quotidien" --execute --append --quiet
case $? in
  0) echo "Trié" ;;
  4) echo "Trié avec des erreurs, voir le journal" ;;
  *) echo "Non trié" ;;
esac
```
