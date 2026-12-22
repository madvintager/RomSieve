# Torrents

RomSieve choisit parmi les fichiers d'un torrent ceux que vos réglages gardent, **avant de les télécharger** : une
version par jeu d'un set entier, par exemple.

Il montre ses jeux dans le [tableau de simulation](simulation-table.md), comme ceux d'une source ordinaire. Vous voyez
pourquoi une version l'emporte, vous pouvez en préférer une autre ou laisser un jeu de côté. Puis vous donnez le
résultat à aria2, à un autre logiciel ou à qBittorrent.

Le choix se fait d'après les noms que donne le fichier `.torrent` et d'après le DAT. RomSieve ne télécharge rien et
n'accède pas au réseau, sauf à votre qBittorrent quand vous le lui demandez.

![Un torrent ouvert, avec une version forcée et un jeu décoché](../images/fr/torrent_table.png)

1. Choisissez le DAT du set à l'étape **Collection**, et vos filtres, vos langues et vos pays comme pour un tri. Ni
   source ni destination ne sont nécessaires.
2. **Ouvrir un torrent…**, dans le cadre **Source** de l'étape **Collection**, puis choisissez le fichier `.torrent`. Un
   lien magnet ne contient pas la liste des fichiers : il faut le fichier lui-même. Un torrent qui n'existe qu'en
   version 2 du format est refusé.
3. Vérifiez les jeux dans le tableau, et changez ce qui ne vous convient pas (voir [Les jeux du torrent dans le
   tableau](#les-jeux-du-torrent-dans-le-tableau)). En bas de la fenêtre, une phrase dit ce qui est à télécharger : le
   nombre de fichiers et leur taille.
4. Cliquez sur **Télécharger…**, à la place du bouton de tri, et dites ce que deviennent les fichiers : une liste (un
   fichier `.txt`, dans les deux formes) ou qBittorrent.
   * **Pour aria2** : une liste à donner à [aria2](https://aria2.github.io/), qui ne télécharge alors que les fichiers
     choisis : `aria2c --input-file="liste.txt"`. Elle désigne le fichier `.torrent` par son chemin : laissez-le à sa
     place. aria2 enregistre les fichiers dans le dossier où vous lancez la commande, dans un sous-dossier au nom du
     torrent ; pour les enregistrer ailleurs, ajoutez `--dir` :
     `aria2c --dir="D:\Telechargements" --input-file="liste.txt"`.
   * **Chemins** : le chemin de chaque fichier dans le torrent, un par ligne, pour les cocher vous-même dans un autre
     logiciel.
   * **Envoyer à qBittorrent** : les coche dans qBittorrent, sur cet ordinateur ou sur un autre. Rien n'est écrit, et
     l'étape suivante n'est pas demandée : voir [Avec qBittorrent](#avec-qbittorrent).
5. Pour une liste, choisissez où l'écrire, puis s'il faut écrire un **rapport** à côté (même nom, en `.csv`).
6. Si le torrent contient des fichiers qui ne portent le nom d'aucun jeu du DAT, mais que vos réglages garderaient
   d'après leur nom, une fenêtre vous les propose. Gardez cochés ceux que vous voulez télécharger (voir [Fichiers
   inconnus du DAT](#fichiers-inconnus-du-dat)), puis **Écrire la liste**, ou **Continuer** vers qBittorrent.

Annuler l'une de ces questions n'écrit ni n'envoie rien, et laisse le tableau tel quel. Le message de fin donne le
nombre de fichiers à télécharger et leur taille, sur ceux du torrent. Il dit ensuite ce qui mérite un coup d'œil :
fichiers écartés, fichiers que le DAT ne connaît pas, jeux que le torrent n'a pas. Son texte peut être sélectionné, pour
copier la commande d'aria2. Quand aucun fichier n'est à télécharger, le message le dit et explique pourquoi.

## Les jeux du torrent dans le tableau

Une ligne est un jeu, avec tous ses fichiers du torrent : les pistes d'un disque et son `.sbi` ne font qu'une ligne.
Tout ce que permet le [tableau de simulation](simulation-table.md) reste possible, recherche, pastilles de statut et vue
groupée par jeu comprises.

* **Préférer une autre version** : clic droit sur sa ligne, puis **Retenir cette version comme gagnante 1G1R** ⭐. Elle
  prend la place de la version retenue. **Rétablir le choix 1G1R automatique pour ce jeu** revient en arrière. RomSieve
  s'en souvient pour le tri des fichiers reçus : voir [Retrouver ces versions au tri](#retrouver-ces-versions-au-tri).
* **Laisser un jeu de côté** : décochez-le. **Télécharger…** ne prend que les jeux cochés. La flèche à côté propose
  aussi **Télécharger toute la simulation…**, sans tenir compte des cases, et **Télécharger les jeux cochés affichés…**,
  pour ne prendre que ce que montre une recherche.
* **Chemin dans le torrent** remplace le chemin cible. Le panneau **Détail de la ligne sélectionnée** donne tous les
  fichiers du jeu et, sous **Meilleure version**, celle du DAT que le torrent n'a pas.
* Un fichier que le DAT ne connaît pas, ou d'une autre taille que la sienne, est **Non conforme**, avec sa raison. Il ne
  se coche pas dans le tableau : la fenêtre des [fichiers inconnus](#fichiers-inconnus-du-dat) propose ceux qui le
  méritent.
* **Changer un réglage** rend le tableau périmé et grise **Télécharger…**, pour que ce qui part soit toujours ce que
  vous voyez : cliquez sur **Simuler (Dry-Run)**, qui choisit de nouveau dans le même torrent et garde vos choix.
* Le bandeau compte les fichiers du torrent. La **Complétude** est la part des ROMs du DAT qu'il contient, d'après leur
  nom, et le **Volume** donne la taille du torrent, puis celle des fichiers à télécharger. Dans le menu **Exporter**,
  **Rapport du torrent (CSV)...** écrit ce que devient chaque fichier, avec vos choix ; le DAT de votre collection et la
  Miss List sont grisés, car rien n'est encore sur votre disque.
* **Rien ne peut être trié** tant que le torrent est ouvert. **Fermer le torrent**, choisir une autre source ou charger
  un profil qui en change revient à votre source et vide le tableau. Le torrent ouvert n'est gardé ni dans les réglages
  ni dans un profil.

## Comparaison avec votre collection

**Comparer à ma collection**, au-dessus du tableau, ne laisse à télécharger que ce qui manque à votre collection.
RomSieve en lit les fichiers, les reconnaît avec le DAT, puis applique vos filtres et le 1G1R à vos versions et à celles
du torrent réunies.

![Un torrent comparé à une collection : les jeux déjà là ne sont plus à télécharger](../images/fr/torrent_collection.png)

1. Ouvrez le torrent, puis cliquez sur **Comparer à ma collection** et dites où elle est : **Les sources de l'étape
   Collection**, **La destination de l'étape Sortie**, les deux, ou **D'autres dossiers…**. Changer de source ferme le
   torrent : passez par **D'autres dossiers…** pour un dossier qui n'est pas une source.
2. Attendez la fin de la lecture. La première peut être longue, car le contenu de chaque fichier est vérifié ; les
   suivantes sont bien plus courtes. L'arrêter laisse le tableau tel quel.
3. Le bandeau nomme les dossiers comparés et compte leurs jeux entiers et incomplets. Vérifiez le tableau, puis cliquez
   sur **Télécharger…**.

| Votre collection | Le torrent | Ce qui est téléchargé |
|---|---|---|
| ne l'a pas, ou seulement dans une version que vos réglages écartent | en a une que vos réglages gardent | cette version |
| a la meilleure version | a la même, ou une moins bonne | rien |
| a une version que vos réglages gardent | en a une meilleure | rien, sauf si vous le demandez (voir ci-dessous) |
| a un jeu incomplet | l'a entier | le jeu entier, avec ses pistes que vous aviez déjà |
| a un disque d'un jeu qui en a deux | a les deux | le disque qui manque |

* **Dans le tableau**, un jeu que vous avez est un **Doublon** : sa case est inactive et il ne compte pas dans le volume
  à télécharger. Le panneau **Détail de la ligne sélectionnée** donne son fichier, sous **Votre collection**. Une
  version que vous avez et que le torrent n'a pas a sa propre ligne, à côté des autres versions du jeu. Vos autres jeux
  ne sont pas affichés.
* **Une meilleure version que la vôtre** n'est pas téléchargée d'elle-même : une collection complète dans une autre
  région serait reprise en entier. Sa ligne est **Exclu**, et sa raison nomme la version que vous avez. **Télécharger
  aussi les meilleures versions**, dans le bandeau, les prend toutes. Pour un seul jeu, forcez plutôt sa version d'un
  clic droit.
* **Vos jeux sont reconnus par leur contenu**, quel que soit le nom des fichiers, archives comprises. Un CHD ou un RVZ
  l'est par son nom seulement : le détail de sa ligne le dit.
* **Rien n'est modifié dans ces dossiers**, qui sont lus avec leurs sous-dossiers.
* **La comparaison dure le temps de la session** : elle n'entre ni dans les réglages, ni dans un profil. Changer un
  filtre ou ouvrir un autre torrent ne relit pas vos fichiers, sauf si le DAT ou une option d'identification a changé.
  Pour prendre en compte des fichiers reçus ou retirés depuis : **Relire la collection**, dans le même menu. **Ne plus
  comparer** revient au choix du torrent seul.

Le message de fin compte ce que vous avez déjà, les disques qui complètent un jeu et les versions qui remplacent une des
vôtres. Dans ces deux derniers cas, il demande de trier les fichiers reçus **avec** votre collection : voir [Trier les
fichiers reçus](#trier-les-fichiers-recus). En ligne de commande :
[`--collection`](command-line.md#comparaison-avec-votre-collection).

## Retrouver ces versions au tri

Le tri des fichiers reçus applique vos filtres comme d'habitude : il écarterait une version forcée qu'ils excluent, une
bêta par exemple. RomSieve garde donc les versions que vous avez forcées quand la liste est écrite, ou quand le choix
est envoyé à qBittorrent, et le message de fin nomme celles que le tri écarterait.

Quand vous simulez ensuite le dossier où les fichiers sont arrivés, même plusieurs jours après et torrent fermé,
RomSieve y reconnaît ces versions, quel que soit le nom de leur fichier. Si le tri doit en écarter une, il vous le
demande :

* **Forcer aussi** : elles gagnent le 1G1R de leur jeu ⭐, comme si vous les aviez forcées dans ce tableau, et vous
  pouvez encore en changer. Comme vos autres choix à la main, elles sont oubliées quand vous fermez RomSieve ou changez
  de source ; la prochaine simulation de cette source vous reposera alors la question.
* **Ne pas forcer** : vos filtres et le 1G1R décident. La question ne sera plus posée pour cette source, sauf si vous
  forcez d'autres versions dans ce torrent et le téléchargez de nouveau.
* **Annuler** : rien n'est forcé, et la question reviendra à la prochaine simulation.

RomSieve ne force jamais rien sans vous le demander. La [ligne de commande](command-line.md) n'applique pas ces choix.

**Cas particuliers**

* La question suit une simulation, jamais un tri lancé directement, et demande le même fichier DAT que pour le torrent.
* Un jeu dont vous avez déjà forcé une version dans la source est laissé tel quel.
* Il n'y a pas de question quand le tri garde de lui-même les versions reçues : celle que seul le 1G1R écartait est
  gardée si sa rivale n'est pas dans la source.

## Avec qBittorrent

**Envoyer à qBittorrent** ouvre, une fois les fichiers choisis, une fenêtre qui donne ce choix à qBittorrent 5.0 ou plus
récent, par son interface web. Rien n'y change avant que vous cliquiez sur **Envoyer à qBittorrent** dans cette fenêtre.

![La fenêtre Envoyer à qBittorrent, pour un torrent que qBittorrent a déjà](../images/fr/qbittorrent_window.png)

1. Une seule fois, dans les options de qBittorrent, page **IU Web** : activez l'interface web, donnez-lui un nom
   d'utilisateur et un mot de passe, sans lesquels elle ne démarre pas, et cochez **Ignorer l'authentification pour les
   clients locaux**. Pour que seul votre ordinateur y accède, donnez-lui l'adresse IP `127.0.0.1`. Pour un qBittorrent
   sur une autre machine ou dans Docker, créez plutôt une **clé API** sur cette page (à partir de la version 5.2).
2. Donnez l'adresse de l'interface web, et la clé API s'il en faut une, puis **Tester la connexion**. Une connexion qui
   réussit est gardée : la fenêtre la refait d'elle-même la fois suivante. Quand elle échoue, la fenêtre dit pourquoi et
   ce qu'il faut régler ; elle reste ouverte pour réessayer.
3. **Dossier de téléchargement** : celui de qBittorrent si vous laissez le champ vide.
   * Pour un qBittorrent sur une autre machine ou dans Docker, le chemin est celui que cette machine, ou son conteneur,
     voit (`/downloads/roms`), et non celui que voit votre ordinateur.
   * **Parcourir...** montre alors les dossiers que voit qBittorrent, à partir du sien : double-cliquez sur un dossier
     pour l'ouvrir, puis **Choisir ce dossier** prend celui qui est sélectionné, ou celui qui est ouvert.
   * RomSieve n'en crée aucun ; pour un nouveau dossier, ajoutez son nom à la fin du chemin, et qBittorrent le créera.
   * Le bouton est grisé quand votre version de qBittorrent ne donne pas la liste de ses dossiers : écrivez alors le
     chemin.
   * Sur cet ordinateur, le dossier ne peut ni être dans la destination du tri, ni la contenir : une purge déplacerait
     des fichiers que qBittorrent écrit.
   * Un torrent que qBittorrent a déjà garde son dossier.

   **Cas particuliers**

   * Si qBittorrent garde les torrents incomplets à part (option **Conserver les torrents incomplets dans**), l'aperçu
     le dit. Les fichiers y restent tant que tous les fichiers cochés ne sont pas reçus, puis qBittorrent les déplace
     dans le dossier du torrent.
   * Quand qBittorrent ne trouve pas ce dossier, l'aperçu prévient, et la fenêtre demande confirmation avant d'envoyer
     le choix vers un dossier que vous avez écrit. Il sera créé par qBittorrent, mais dans Docker, un dossier qui n'est
     pas celui d'un volume partagé avec le conteneur reste dans le conteneur : les fichiers n'arrivent jamais sur votre
     disque.
4. Lisez **Ce qui va changer dans qBittorrent**. Si des fichiers que RomSieve n'a pas choisis y sont déjà cochés,
   choisissez de les garder aussi ou de les décocher. Ceux que le DAT ne connaît pas sont comptés à part : vous les avez
   peut-être cochés à la main. Il en va de même de ceux que votre collection a déjà, quand vous y avez [comparé le
   torrent](#comparaison-avec-votre-collection) : le plus souvent, vous les avez reçus de ce torrent, et les décocher
   cesserait de les partager.
5. **Envoyer à qBittorrent**. Le torrent reste **à l'arrêt** : vérifiez sa sélection dans qBittorrent, puis démarrez-le.

* **RomSieve ne démarre ni ne supprime aucun torrent, et ne supprime aucun fichier.** Un torrent en cours dont la
  sélection change est arrêté ; un torrent dont la sélection est déjà la bonne n'est pas touché.
* **Pour télécharger d'autres jeux plus tard**, refaites le choix avec le même torrent : RomSieve le retrouve dans
  qBittorrent et n'y coche que ce qui manque. Comparez-le d'abord à votre collection si vous avez déjà trié les
  premiers, puis laissez **Garder aussi ces fichiers** coché.
* **Un fichier que qBittorrent a renommé**, parce que son système refuse son nom, n'est pas retrouvé : la fenêtre donne
  son chemin, à copier, et vous le cochez vous-même.
* **Fermer sans avoir envoyé** perd les cases que vous avez changées dans la fenêtre des fichiers inconnus : RomSieve
  demande alors confirmation. Les choix faits dans le tableau restent tant que le torrent est ouvert.
* **La clé API** est gardée en clair avec l'adresse dans `qbittorrent.json`, à côté des réglages (lisible par vous seul
  sous Linux), jamais dans les réglages ni dans un profil. Elle n'est envoyée qu'à l'adresse avec laquelle elle est
  gardée : changer l'adresse vide le champ. Vers une autre machine en `http://`, elle passe en clair sur le réseau, et
  la fenêtre le dit. RomSieve ne demande jamais de mot de passe.
* Cochez aussi **Ajouter l'extension .!qB aux noms des fichiers incomplets** dans qBittorrent : RomSieve laisse alors
  ces fichiers hors du tri jusqu'à la fin de leur téléchargement.

En ligne de commande : [Envoi vers qBittorrent](command-line.md#envoi-vers-qbittorrent).

## Comment les fichiers sont choisis

* Un fichier est celui d'un jeu quand il porte le nom d'une de ses ROMs, ou que l'archive ou l'image de disque (`.zip`,
  `.7z`, `.rar`, `.chd`, `.rvz`) porte le nom du jeu. Il l'est aussi quand il est dans un dossier qui porte ce nom. Les
  majuscules ne comptent pas, mais le nom doit être le même, à ce qui suit près : prenez un DAT d'une date proche de
  celle du torrent, surtout quand beaucoup de fichiers sont inconnus.
* Trois changements de noms des DAT sont reconnus, pour un torrent plus ancien que le DAT : `(v1.1)` devenu `(Rev 1)`
  (et `(v1.0)`, qui n'a plus de mention), `(Europe)` devenu `(Europe, Australia)`, et `(No EDC)`, qui n'a plus de
  mention. L'orthographe du titre peut aussi changer : ponctuation, accents, place des mots
  (`Pac-Man World 20th Anniversary` et `Pac-Man World - 20th Anniversary`, `La Cite` et `Cite, La`). Le rapport donne
  alors `former_name` dans la colonne `match`. Un nom qui peut désigner deux jeux du DAT n'est pas reconnu. Le tri donne
  ensuite aux fichiers leurs noms actuels, et [corrige le `.cue` d'un
  disque](naming-conventions-and-dats.md#supports-optiques).
* Un fichier non compressé doit aussi avoir la taille que donne le DAT, à un en-tête copieur près : une autre taille
  signale une autre version. La taille d'une archive, d'un CHD ou d'un RVZ n'apprend rien : seul son nom compte.
* Le 1G1R choisit **parmi les versions que contient le torrent**, comme le ferait un tri du torrent entier. Quand le DAT
  en a une meilleure, le fichier est choisi quand même, et le rapport nomme cette version.
* La case **1G1R entre les DAT d'une plateforme** compte aussi : un jeu que gardent plusieurs DAT d'une plateforme n'est
  choisi qu'avec l'un d'eux, comme un tri ne l'écrit qu'une fois.
* Un fichier d'accompagnement qui porte le nom d'un jeu (un `.sbi`, par exemple) suit son jeu.
* Un fichier que le DAT ne connaît pas n'est choisi que si vous le demandez : le rapport les liste tous.
* Avec un [lot de DAT](naming-conventions-and-dats.md#plusieurs-dat), un nom que plusieurs DAT connaissent revient
  d'abord à celui qui a une ROM de ce nom exact, extension comprise. Sinon, il revient à celui dont son dossier ou le
  torrent porte le nom, puis à celui qui connaît le plus de fichiers de son dossier. Si rien ne les départage, le
  fichier est choisi dès que l'un de ces DAT garde son jeu.

## Fichiers inconnus du DAT

Un jeu dont le **titre** a changé dans le DAT depuis le torrent n'est pas reconnu : `Coupe du Monde FIFA 2002 (France)`
est devenu `2002 FIFA World Cup (France)`. RomSieve ne devine pas les titres, mais il peut choisir ces fichiers d'après
leur seul nom :

* vos filtres et le 1G1R s'appliquent aux mentions du nom (pays, langues, démo, révision…), avec les jeux reconnus. Une
  version inconnue moins bonne qu'un jeu déjà choisi est laissée, et un jeu reconnu n'est jamais écarté pour elle ;
* avec le 1G1R, une version inconnue qui ne diffère d'un jeu déjà choisi que par son numéro n'est pas proposée, même
  plus récente : `Mortal Kombat Trilogy (Europe) (v1.1)` à côté de la `(v1.0)`. Le DAT la connaît peut-être sous un
  autre nom, et vous auriez téléchargé les deux. Elle reste parmi les **Autres fichiers inconnus**, où vous pouvez la
  cocher ;
* une fois les fichiers reçus, c'est le tri qui les identifie, **par leur contenu** : un jeu du DAT reçoit son nom
  actuel ;
* certains seront peut-être de trop : deux versions dont les titres diffèrent ne sont pas départagées, et un jeu absent
  du DAT restera non conforme ;
* si le torrent est [comparé à votre collection](#comparaison-avec-votre-collection), une autre version d'un jeu que
  vous avez déjà n'est pas proposée non plus, et reste parmi les **Autres fichiers inconnus** ;
* ne sont jamais proposés : un fichier sans mention entre parenthèses, un CHD ou un RVZ, que le tri n'identifierait pas,
  et les fichiers d'un dossier que le DAT connaît peu, sans doute d'une autre plateforme.

La fenêtre **Fichiers inconnus du DAT** s'ouvre après **Télécharger…**, une fois les questions posées, quand il y en a
au moins un à proposer :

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

Dans le rapport, les fichiers proposés ont `kept_by_name` dans la colonne `match`, choisis ou non, et les autres que
vous avez cochés ont `chosen_by_hand`.

## Ce que ce choix ne fait pas

* **Une archive qui contient un set entier** n'est qu'un seul fichier du torrent : rien ne peut y être choisi. Quand
  aucun fichier ne porte le nom d'un jeu, le message le dit.
* **Les DAT MAME et les listes de logiciels** ne sont pas pris en charge, et grisent **Ouvrir un torrent…** : un set
  peut contenir les jeux d'autres sets, ce qu'un torrent ne dit pas.
* **Votre collection** n'est comparée au torrent que si vous [le demandez](#comparaison-avec-votre-collection) : sans
  cela, un jeu que vous avez déjà est choisi quand même.
* Le contenu n'est pas vérifié : c'est le tri qui le fait, sur les fichiers reçus. Le message compte les fichiers
  choisis qu'il n'identifiera pas : un RVZ, que RomSieve ne lit pas, un CHD quand **Identifier les CHD par leur nom**
  (*Options avancées*) est décoché, et un fichier d'accompagnement, absent du DAT.

## <a id="trier-les-fichiers-recus"></a>Trier les fichiers reçus

Une fois les fichiers téléchargés, ajoutez leur dossier comme source et triez comme d'habitude. Trois réglages aident :

* le mode **Hard link** : la collection triée ne prend pas de place en plus et le torrent peut continuer d'être partagé,
  à condition que les deux dossiers soient sur le même disque ;
* **Compléter une destination non vide**, pour compléter une collection déjà triée ;
* pour un torrent d'archives, **Conserver les archives contenant un seul jeu** : sans cette option, leur contenu est
  extrait, ce qui prend la place d'une seconde copie.

**Pour compléter des jeux que vous aviez en partie**, ou remplacer vos versions par de meilleures, triez plutôt le
dossier des téléchargements **et** votre collection ensemble, comme [deux sources](sources.md#plusieurs-sources), vers
une nouvelle destination. Triés seuls, un disque ne fait pas un jeu complet, et une meilleure version s'ajoute à
l'ancienne dans la destination sans la remplacer.

* **Un téléchargement en cours** est laissé hors de l'analyse : un fichier accompagné d'un fichier `<nom>.aria2`, ou qui
  a l'extension `.!qB`, `.part` ou `.crdownload`. Il n'est ni trié, ni isolé dans `_unmatched/`, et le journal le nomme.
  Un jeu sur disque dont une piste est encore en cours attend tout entier.
* **aria2 ne tient qu'un seul fichier `.aria2` pour le dossier d'un torrent** : il ne dit pas quels fichiers sont
  complets, et reste là après le téléchargement d'une partie des fichiers. RomSieve lit donc ce dossier, et dit
  seulement que son téléchargement n'est peut-être pas fini : attendez la fin avant de trier. L'extension que certains
  logiciels donnent aux fichiers incomplets évite ce doute.
* **Un fichier que vous n'avez pas choisi peut rester là, incomplet**, à côté des autres, parfois avec sa taille
  normale : un torrent est découpé en morceaux qui chevauchent deux fichiers. Il est non conforme. L'option
  `--bt-remove-unselected-file=true` d'aria2 supprime ces fichiers à la fin ; sinon, décochez **Isoler les fichiers non
  conformes dans _unmatched** pour ne pas les copier.
* **Pour télécharger plus tard d'autres fichiers du même torrent** dans le même dossier, avec une liste plus longue,
  ajoutez `--check-integrity=true` à la commande d'aria2. Sans elle, après `--bt-remove-unselected-file=true`, aria2
  croit avoir déjà les morceaux supprimés et annonce complets des fichiers qui ne le sont pas. La même option répare ces
  fichiers.

## En ligne de commande

`romsieve-cli torrent --torrent <fichier>` fait le même choix sans l'interface : voir [Options de
`torrent`](command-line.md#options-de-torrent).
