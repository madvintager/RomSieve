# Conventions de nommage et fichiers DAT

Cette page explique comment RomSieve reconnaît vos fichiers : la convention de leurs noms, ce qu'il lit dans un nom, et
ce qu'apporte un fichier DAT.

## Choisir la convention

La source, le fichier DAT et la convention se règlent dans l'étape **Collection**, dans cet ordre :

* le cadre **Source**, seul champ obligatoire ;
* le cadre **Catalogue DAT**, facultatif, qui porte aussi la convention. Sans DAT, une phrase sous le champ rappelle que
  les jeux ne sont alors reconnus que par le nom de leurs fichiers ;
* avec la convention MAME, le cadre **Fichiers MAME**, facultatif.

Une croix au bout d'un champ de fichier ou de dossier le vide. C'est ainsi qu'on cesse d'utiliser un DAT, un dossier de
CHD ou un fichier de catégories ou de notes.

![L'étape Collection](../images/fr/collection.png)

La liste **Convention**, dans le cadre *Catalogue DAT*, propose :

* **Automatique** : la convention est déduite de l'en-tête du DAT, ou des noms de fichiers. Le badge à côté de la liste
  affiche le résultat, par exemple *No-Intro (détecté)*. Il s'affiche dès le choix du DAT, d'après son en-tête et ses
  premiers jeux. Le DAT est ensuite lu en entier en arrière-plan (« lecture du DAT… » sous le champ), pour afficher son
  nom, sa version et le nombre de ROMs qu'il catalogue.
* **TOSEC**, **No-Intro** ou **Redump** : impose la convention.
* **MAME** : trie des sets d'arcade avec un DAT MAME (voir [DAT MAME](#dat-mame)).
* **Liste de logiciels MAME** : trie les logiciels d'une liste de consoles ou de micros de MAME avec le DAT de cette
  liste (voir [Listes de logiciels MAME](#listes-de-logiciels-mame)).

La convention effective choisit aussi les réglages affichés dans la page **Filtres** : TOSEC, ou No-Intro / Redump,
également utilisés pour MAME et ses listes de logiciels. Avec un [lot de DAT](#plusieurs-dat), chaque DAT garde sa
propre convention ; la convention effective est celle de la plupart des DAT cochés.

## Lecture des noms

### TOSEC

Un nom TOSEC range ses informations dans un ordre fixe :

```
Titre v1.1 (demo) (1991)(Éditeur)(Système)(Vidéo)(Pays)(Langue)(Copyright)(Statut)(Support)[drapeaux].ext
```

Par exemple `Another World v1.1 (1991)(Delphine)(FR)(Disk 1 of 2)[cr Quartex].adf`. RomSieve en lit :

* le titre, la version, la date et l'éditeur ;
* le système (A500, AGA, C64...) et le standard vidéo (PAL, NTSC) ;
* les pays et les langues (`en`, `fr-de`, `M3` pour « 3 langues ») ;
* le support : *Disk 1 of 2*, *Side B*, *Tape 1*, mais aussi *File 1 of 3* pour un programme en plusieurs fichiers,
  et *Side 1 of 2*. *Disk 1 of y* est lu quand le total est inconnu, et *Disk A* ou *Disk B Side 1* avec la lettre pour
  numéro du disque ;
* les drapeaux entre crochets :

| Drapeau | Signification |
|---|---|
| `[!]` | Dump vérifié |
| `[a]`, `[a2]` | Dump alternatif (variante) |
| `[b]` | Mauvais dump (*bad dump*) |
| `[o]`, `[u]` | Overdump, underdump |
| `[v]` | Infecté par un virus |
| `[cr]`, `[t]`, `[h]`, `[f]`, `[m]`, `[p]` | Crack, trainer, hack, correctif, modification, version pirate |
| `[tr Fr]` | Traduction |

* Les fichiers Hobeta du ZX Spectrum (`.$b`, `.$c`, `.$0`...), extraits d'une disquette TR-DOS, sont lus comme les
  autres. Avec « 1G1R entre les DAT d'une plateforme », un fichier Hobeta passe après les versions TZX, TAP ou TRD du
  même jeu.
* Les fichiers d'un même programme (*File 1 of 2*, *File 2 of 2*), qu'un DAT `[Multipart]` réunit en un jeu, forment un
  seul jeu, complet quand tous ses fichiers sont là.

Un fichier dont le nom ne suit pas au moins la forme `Titre (date)(éditeur).ext` est **non conforme**.

**Cas particuliers**

Deux formes particulières de TOSEC sont lues malgré tout :

* **Compilation nommée titre par titre** (`Buggy Boy (1988)(Elite) & Ikari Warriors (1987)(Elite)-[m Fuzion].st`) :
  chaque titre est lu à part. Le jeu prend :
  * les titres réunis (*Buggy Boy & Ikari Warriors*) et l'année du titre le plus récent ;
  * l'éditeur commun à tous les titres, sinon `-` ;
  * les langues des titres, quand chacun en donne ;
  * les drapeaux de chaque titre et de l'image (après le tiret final).

  Une démo, un statut de copyright (`PD`...) ou un statut de développement ne vaut que si tous les titres l'ont. Le
  support (*Side A*) ne vient que de la fin : `Disk 1 of 3` écrit après un titre ne fait pas du disque un set
  incomplet. Un `[b]` sur un seul titre ne fait pas exclure le disque comme mauvais dump : il le classe seulement après
  la même compilation sans `[b]`. Un titre qui contient `&` (`Spy Vs Spy 1 & 2`) n'est pas une compilation.
* **Fichier non identifié par TOSEC** (`ZZZ-UNK-…`) : un jeu à son nom (`ZZZ-UNK-10`), sans année, d'éditeur inconnu,
  comme les `ZZZ-UNK-Jeux (19xx)(-)` que TOSEC écrit déjà ainsi. Les drapeaux qui terminent le nom (`(PD)`,
  `(Disk 3 of 3)`, `[o]`) sont lus.

### No-Intro et Redump

```
Titre (Région) (Langues) (Rev 1) (Beta) (Disc 2).ext
```

Par exemple `Super Mario World (USA).sfc` ou `Final Fantasy VII (Europe) (Disc 1).cue`. RomSieve lit les régions,
les langues, la révision, le statut de développement (Beta, Proto, Sample...), les parutions non officielles (Unl,
Pirate, Hack...), les rééditions modernes (Virtual Console, Switch Online, Classic Mini...) et le numéro de disque.

Les DAT No-Intro de disquettes (Acorn Archimedes...) numérotent les disquettes `(Disk 1)`, `(Disk 2)`..., parfois avec
un libellé : `(Disk 1, Game Disk)`, `(Disk 2 - Courses)`. RomSieve les lit comme les disques d'un même set, gardés ou
écartés ensemble par le 1G1R. C'est vrai même quand le DAT décrit chaque disquette comme un jeu et fait des disquettes
les clones de l'une d'elles. Sans total dans le nom, le set compte autant de disques que le plus grand numéro trouvé.

### Supports optiques

Un descripteur (`.cue`, `.gdi`, `.ccd`) et ses pistes (`.bin`, `.img`, `.sub`...) forment un **set** : ils sont
analysés, renommés et transférés ensemble, sur le disque comme dans les archives. Lorsqu'un set doit être renommé pour
éviter un conflit, le descripteur est réécrit pour désigner les pistes renommées.

**Cas particuliers**

Un `.cue` ou un `.gdi` cite le nom de ses pistes. Celui d'un disque renommé, par vous ou par le DAT depuis (`(v1.1)`
devenu `(Rev 1)`, par exemple), n'a donc plus le CRC32 du DAT. RomSieve reconnaît quand même ce disque :

1. quand toutes ses pistes sont celles d'un jeu du DAT, il remplace leurs noms dans le descripteur par ceux du DAT ;
2. il compare la taille et le CRC32 du résultat avec ceux du DAT ;
3. s'ils sont identiques, le disque est identifié, et le tri écrit ce descripteur corrigé ; sinon, il reste non
   conforme.

## Fichiers DAT

Un fichier DAT liste les ROMs d'une collection avec leur nom, leur taille et leurs sommes de contrôle (CRC32, souvent
MD5 et SHA-1). RomSieve lit les formats **Logiqx XML** (`.dat`, `.xml`) et **ClrMamePro** (`.dat`) publiés par TOSEC,
No-Intro et Redump.

Avec un DAT :

* chaque fichier est identifié par sa **taille et son CRC32**, même s'il est mal nommé ; c'est alors son nom dans le
  DAT qui est utilisé ;
* un fichier absent du DAT est **non conforme** et va dans `_unmatched/`, sauf si les filtres excluent un tag de son
  nom (voir [Fichiers absents du DAT](filters.md#fichiers-absents-du-dat)) : il est alors exclu et reste dans la
  source ;
* les relations **parent / clone** du DAT aident à regrouper les versions d'un jeu pour le 1G1R ;
* le bandeau affiche la **complétude** de votre collection, et vous pouvez [exporter les ROMs manquantes](exports.md).

Quelques détails :

* Le CRC32 n'est calculé que pour les fichiers dont la taille figure dans le DAT, ce qui fait gagner du temps sur les
  grosses collections.
* Les **en-têtes copieurs** (par exemple l'en-tête de 16 octets des ROMs NES) sont détectés. Lorsque c'est la taille
  sans l'en-tête qui figure dans le DAT, la somme de contrôle est calculée sans lui.
* Une ROM présente dans plusieurs jeux du DAT les marque tous comme trouvés.
* Quand le nom de ROM du DAT ne suit aucune convention (`lunland`, `RACE.83P`, les IPF d'un dump SPS), la version se
  lit dans le nom de son jeu (`Lunar Lander (1978)(George Graef)[BAS]`). Le fichier garde le nom de sa ROM.

### Vérifier le SHA-1

Le CRC32 est court : deux fichiers différents peuvent le partager. Avec **Vérifier le SHA-1** (dans les
[options avancées](settings-and-profiles.md)), RomSieve calcule aussi le SHA-1 de chaque fichier identifié par son
CRC32, quand le DAT en fournit un (c'est le cas des DAT Redump). Il rejette la correspondance s'il diffère. C'est plus
sûr mais plus lent, puisque chaque fichier identifié est relu (un fichier dans un ZIP doit être décompressé).

### Vérifier le contenu des archives

Un fichier dans une archive (ZIP, 7z, RAR) est reconnu par le CRC32 que l'archive enregistre pour lui, sans être lu, et
un set MAME est copié tel quel. Une archive abîmée dont l'en-tête est juste passe donc pour complète. Avec **Vérifier le
contenu des archives** (dans les [options avancées](settings-and-profiles.md)), RomSieve décompresse chaque fichier de
chaque archive et compare son contenu à ce CRC32, comme le *full scan* d'un gestionnaire de ROMs.

* Un fichier abîmé est non conforme (« Fichier abîmé dans son archive »), et le jeu dont une piste est abîmée l'est tout
  entier.
* Un set MAME abîmé est non conforme (« Archive abîmée »), ses ROMs comptées manquantes : réparez-le avec un
  gestionnaire de ROMs.
* La première analyse est beaucoup plus lente, puisque chaque archive est décompressée. Le résultat est ensuite gardé
  dans le cache des en-têtes, et seule une archive nouvelle ou modifiée est relue.
* Un fichier d'un 7z ou d'un RAR qui n'enregistre pas de CRC32 ne peut pas être vérifié.

### Vitesse de calcul

**Calcul des CRC**, dans la [fenêtre des préférences](settings-and-profiles.md), fixe le nombre de fichiers analysés en
même temps. *1 fichier à la fois* convient mieux à un disque dur mécanique ; 2, 4, 8 ou *Automatique* accélèrent
l'analyse sur un SSD, un disque NVMe ou un NAS rapide. Le résultat n'en dépend jamais.

* C'est une option de tri : elle est enregistrée dans les profils, et charger un profil peut la modifier.
* Les sommes de contrôle sont mises en cache : une deuxième analyse de fichiers inchangés est bien plus rapide.

### DAT MAME

Un DAT MAME fait détecter la convention **MAME** : le badge affiche *MAME (détecté)*. C'est la sortie de
`mame -listxml`, ou un DAT *non-merged* ou *merged* produit par SabreTools. La convention peut aussi être choisie dans
la liste, mais elle exige un DAT MAME.

Avec cette convention, l'unité est le **set** : une archive (ZIP ou 7z) qui porte le nom court d'une machine
(`sf2.zip`).

* Une archive est identifiée par son nom, ou à défaut par les ROMs qu'elle contient : une archive renommée est écrite
  sous le nom court de sa machine. Les ROMs sont comparées par leur taille et le CRC32 enregistré dans l'archive, sans
  décompression.
* Le titre, la région, la date, la révision, la version et le statut (bootleg, hack, prototype) viennent de la
  **description** de la machine dans le DAT, l'année et le fabricant (`{year}`, `{publisher}`) aussi.
* Le DAT ne dit pas le genre d'une machine : indiquez un fichier de catégories dans le champ **Catégories** du cadre
  *Fichiers MAME* de l'étape *Collection* (voir [Genre des machines](#genre-des-machines)).
* Un set auquel il manque des ROMs ou un disque est **incomplet** ; avec **Sets complets uniquement**, il est exclu.
* Les sets dont un set retenu a besoin pour fonctionner (son BIOS, ses *devices*, le parent d'un clone *split*) sont
  **triés avec lui**, même quand un filtre ou le 1G1R les exclut. La table les signale par la pastille **Requis** et en
  donne la raison (*le set … en a besoin*). Un [tri partiel](simulation-table.md#trier-une-partie-de-la-simulation) les
  ajoute de même aux jeux choisis.
* Pour le 1G1R, un clone rejoint son parent (relations `cloneof` du DAT ; un DAT SabreTools n'en a pas, ses sets sont
  regroupés par titre). Deux jeux de même titre mais de parents différents restent distincts, et un BIOS ou un *device*
  est un jeu à part. Le 1G1R préfère la meilleure émulation (critère *Émulation MAME*).
* Les filtres utilisent les réglages **No-Intro / Redump** (un bootleg y compte comme une version pirate) et le groupe
  [Machines MAME](filters.md#machines-mame). Ce groupe porte sur les BIOS, les *devices*, les machines mécaniques, les
  machines à habillage externe, les statuts d'émulation gardés, le son et la borne (orientation et type d'écran,
  joueurs, commandes, boutons).
* Une archive est transférée telle quelle, même en mode ZIP, et n'est jamais renommée : en conflit avec le mode
  *Renommer*, elle est ignorée comme un doublon, car MAME ne trouve un set que par son nom.
* MAME ne cherche pas les sets dans des sous-dossiers : choisissez **Tout à la racine** (ligne *Organisation* du cadre
  *Arborescence*, étape *Sortie*). L'aperçu du modèle le rappelle.

**Les CHD.** Un CHD rangé dans le dossier de son set (`area51/area51.chd`) est identifié par le SHA-1 de son en-tête,
et suit son set, dans un dossier du même nom. Le disque d'un clone rangé dans le dossier de son parent (CHD *merged*) y
reste : MAME l'y cherche aussi.

* Quand les CHD sont rangés à part (un dossier `CHD` à côté des ROMs, comme dans un *full set*), indiquez ce dossier
  dans le champ **Dossier des CHD**. Ce champ est dans le cadre *Fichiers MAME* de l'étape *Collection*, toujours
  affiché, aux couleurs de MAME avec la convention MAME.
* Les CHD de ce dossier sont lus en plus de la source, et ses autres fichiers ignorés. La destination ne doit pas
  chevaucher ce dossier, pas plus que la source.
* Un tri d'une autre convention ne le lit jamais : le dossier reste dans les réglages pour le prochain tri MAME, sans
  rien dire au journal.

**Cas particuliers**

* Les ROMs qu'un jeu partage avec son BIOS peuvent rester dans le set du BIOS (`neogeo.zip`), comme dans les
  collections *merged* et *split*. Le jeu est complet si ce set est dans la source, et signalé s'il en est absent.
* Il en va de même des *devices* à ROMs qu'utilise un jeu (`qsound` pour les jeux CPS2). Sauf si son set contient leurs
  ROMs (set *fully non-merged*), le jeu a besoin de leurs sets, et il est incomplet sans eux.
* Un set présent en plusieurs exemplaires (dans plusieurs dossiers de la source, ou dans plusieurs sources) n'est trié
  qu'une fois. RomSieve garde l'exemplaire complet, sinon celui auquel il manque le moins de ROMs et de disques, puis le
  premier trouvé. Les autres sont des doublons (*Autre exemplaire du set…*), avec ou sans 1G1R.
* Un CHD suit l'exemplaire dont l'archive est dans le dossier qui contient le sien. Quand les CHD sont rangés à part, il
  suit celui qui a le plus de ROMs de sa machine.

#### Types de romsets

RomSieve trie les archives telles qu'elles sont : il ne reconstruit, ne répare ni ne convertit jamais un set.

| Romset | Une archive contient | Avec RomSieve |
|---|---|---|
| *non-merged* | Toutes les ROMs de sa machine, BIOS compris | Chaque parent et chaque clone est un set à part : le 1G1R et les filtres choisissent entre eux. |
| *merged* | Le parent et tous ses clones | Trié tel quel, avec ses clones : le 1G1R et les filtres choisissent l'archive entière, pas un clone. |
| *split* | Les seules ROMs propres à sa machine | Un parent est trié normalement. Un clone ne fonctionne pas sans le set de son parent : il est signalé, et en 1G1R il perd toujours face à son parent complet. |

Dans une collection *merged* ou *split*, les jeux prennent dans les sets de BIOS les ROMs qu'ils partagent avec leur
BIOS. Placez les sets de BIOS et de *devices* dans la source : RomSieve trie ceux dont les jeux retenus ont besoin. Pour
changer de type de romset, utilisez un gestionnaire de romsets.

Les *samples* ne sont pas gérés, et un fichier hors d'une archive (sauf un CHD) n'est pas un set MAME.

#### Genre des machines

Le DAT de MAME ne dit pas le genre d'une machine. La communauté publie des fichiers de catégories, que RomSieve lit
quand vous en indiquez un dans le champ **Catégories** de l'étape *Collection* (option `--categories` en ligne de
commande) :

* `catver.ini` : une section `[Category]` de lignes `machine=Genre / Sous-genre` ;
* `catlist.ini` et `genre.ini` de progettosnaps : une section par catégorie, suivie de ses machines. `catlist.ini`
  marque les machines d'arcade (`Arcade: Shooter / Flying Vertical`) : il permet d'exclure les consoles, ordinateurs
  et autres machines hors arcade d'un *full set*.

Une catégorie suivie de `* Mature *` signale une machine pour adultes. Un clone que le fichier ne cite pas prend la
catégorie de son parent. Les catégories servent aux [filtres](filters.md#filtres-de-genre), à la recherche du tableau
et aux variables `{genre}` et `{category}` du [modèle de dossiers](destination-and-transfers.md). Un fichier
introuvable ou illisible est signalé au journal, et le tri continue sans catégories.

#### Notes des machines

progettosnaps publie aussi `bestgames.ini`, qui note quelques milliers de jeux d'arcade sur 100, par tranche de dix
(de `0 to 10 (Worst)` à `90 to 100 (Best Games)`). Indiquez-le dans le champ **Notes** de l'étape *Collection* (option
`--ratings` en ligne de commande).

* Un clone prend la note de son parent, et une machine que le fichier ne cite pas est *non notée*.
* Les notes servent aux [filtres de notes et au volume limité](filters.md#notes-et-volume) ; le panneau de détail du
  tableau les affiche.

### Listes de logiciels MAME

En plus de ses machines d'arcade, MAME émule des consoles et des micro-ordinateurs. Il en décrit les cartouches,
disquettes et cassettes dans des *listes de logiciels* (*software lists*) : une liste par type de support (`megadriv`
pour les cartouches Mega Drive, `a2600`, `cpc_flop`...). Une collection *Software List ROMs* contient un dossier par
liste, et une archive par logiciel dans ce dossier (`megadriv/sonic.zip`).

RomSieve lit trois sortes de DAT pour une liste :

* le **DAT SabreTools** de la liste (`megadriv.xml`), dont l'en-tête porte le nom de la liste ;
* le **fichier hash** de la liste que MAME livre dans son dossier `hash` (`hash/megadriv.xml`), qui donne en plus le
  parent de chaque clone et la prise en charge de chaque logiciel par MAME ;
* la **sortie de MAME** pour la liste, qui dit la même chose : `mame -getsoftlist megadriv > megadriv.xml`. Dans
  Windows PowerShell, une redirection réécrit les caractères accentués des descriptions : lancez la commande dans
  l'invite de commandes (`cmd`), ou utilisez le fichier hash.

Chacun de ces DAT fait détecter la convention **Liste de logiciels MAME** (le badge affiche *Liste MAME (détectée)*),
d'après l'éditeur que nomment ses logiciels. La convention peut aussi être choisie dans la liste, mais elle exige le
DAT de la liste.

Pour trier **une liste**, choisissez son DAT et, comme source, le dossier de la liste (`Software List ROMs/megadriv`).

Pour trier **plusieurs listes à la fois**, choisissez un **dossier de DAT** : **Parcourir...** à côté du champ du DAT,
puis **Dossier de DAT…**, ou `--dat <dossier>` en ligne de commande. Le dossier contient un DAT par liste, comme le
dossier `hash` de MAME. Une sortie de MAME qui contient plusieurs listes (`mame -getsoftlist`, `mame -listsoftware`)
fonctionne de même. La source est alors le dossier qui contient un dossier par liste (`Software List ROMs`), et
**Scanner récursivement les sous-dossiers** doit être coché.

* Chaque archive appartient à la liste de son dossier (`megadriv/sonic.zip`) et n'est cherchée que dans le DAT de cette
  liste. `sonic` de `megadriv` et `sonic` d'une autre liste sont deux logiciels, deux jeux, triés chacun dans son
  dossier.
* La source peut aussi être le dossier d'une seule liste. Avec [plusieurs sources](sources.md#plusieurs-sources),
  chacune contient des dossiers de listes ou est le dossier d'une liste, et deux dossiers de la même liste dans deux
  sources n'en font qu'une.
* Un fichier hors du dossier d'une liste (à la racine de la source), ou dans un dossier qu'aucun DAT ne nomme, est
  **non conforme** ; le journal les compte et en nomme quelques-uns.
* La complétude et la Miss List ne comptent que les listes présentes dans la source : un DAT du dossier dont la source
  n'a pas la liste n'ajoute rien de manquant. La Miss List nomme chaque logiciel avec sa liste (`gamegear/shinobi`).
* Le DAT filtré du catalogue, le DAT de votre collection et le fixdat s'écrivent en **un DAT par liste**, à la racine du
  dossier choisi : `megadriv.xml`, `gamegear.xml`... Lus dans le dossier `hash` de MAME, ils s'écrivent comme des
  listes de logiciels MAME, que MAME lit ([Exports](exports.md#listes-de-logiciels-mame)).
* Un dossier de listes de logiciels ne réunit que des listes. Des listes mêlées à des DAT d'une autre convention, ou
  deux DAT de la même liste (le DAT SabreTools et le fichier hash de `megadriv`, par exemple), sont refusés, et le
  champ dit pourquoi. Un dossier de DAT No-Intro, Redump ou TOSEC est un [lot](#plusieurs-dat).
* La première analyse d'une collection entière est longue sur un partage réseau (environ 131 000 archives pour
  MAME 0.289). Les suivantes lisent dans le cache les en-têtes des archives inchangées.

Chaque logiciel est traité ainsi :

* Comme pour les sets MAME, l'unité est l'archive d'un logiciel, identifiée par son nom court ou à défaut par ses ROMs.
  Elle est comparée au DAT (incomplète s'il lui manque une ROM), et transférée telle quelle, jamais réarchivée ni
  renommée.
* Le titre, les régions, les langues, la révision, la date d'un prototype et les versions à part (pirate, hack, crack,
  trainer, traduction, prototype, démo) viennent de la **description** du logiciel. L'année et l'éditeur viennent du
  DAT (`{year}`, `{publisher}`).
* Le titre est tout le texte hors des parenthèses et des crochets : *Initiation au Langage Basic (CEGOS) - Volume 3* a
  pour titre *Initiation au Langage Basic - Volume 3*. Chaque volume, niveau ou partie est donc un jeu à part.
* Un logiciel va dans le **dossier de sa liste**, où MAME le cherche : `megadriv/sonic.zip` sous la destination. Avec
  **Tout à la racine**, la destination est le dossier de ROMs de MAME. Les dossiers d'un modèle viennent au-dessus de
  celui de la liste, et l'aperçu du modèle rappelle que MAME n'y trouverait pas le logiciel.
* Pour le 1G1R, les logiciels suivent l'ordre des
  [Listes MAME](languages-regions-1g1r.md#ordre-des-listes-de-logiciels-mame). Avec un fichier hash, un clone rejoint
  son parent, même sous un autre titre (*Castle of Illusion - Fushigi no Oshiro Daibouken* et *Castle of Illusion
  Starring Mickey Mouse*). Le 1G1R préfère alors le logiciel que MAME prend le mieux en charge. Un DAT SabreTools
  n'a pas de parents : les logiciels sont regroupés par titre, si bien que les versions d'un jeu parues sous d'autres
  titres restent distinctes.
* Les filtres utilisent les réglages **No-Intro / Redump**. La qualité des dumps est sans effet (une ROM marquée
  *baddump* est le meilleur dump connu), comme les parutions sans licence et les rééditions modernes, que les
  descriptions ne marquent jamais. Le groupe [Machines MAME](filters.md#machines-mame) ne vaut que pour les machines
  d'un DAT MAME.
* Certaines listes de micros décrivent un logiciel disquette par disquette (*Disk 1 of 2*, *Disk 2 of 2*). Chaque
  disquette est alors un jeu à part, pour que le 1G1R les garde toutes, éventuellement de versions différentes.

**Sets split.** Les collections de Pleasuredome sont *split* : l'archive d'un clone ne contient que les ROMs qu'il ne
partage pas avec son parent.

* Avec le fichier hash, RomSieve le sait : un clone split retenu emporte son parent (pastille **Requis**), dont MAME a
  besoin.
* Un DAT SabreTools ne liste que les ROMs propres d'un clone et ne nomme pas son parent : le clone paraît complet, et
  rien ne dit qu'il a besoin de son parent.
* Dans MAME 0.289, cela concerne 868 des 41 505 clones des listes, surtout dans `nes` (416) et `msx2_flop` (114) ;
  utilisez le fichier hash pour ces listes.

## Se procurer les DAT

RomSieve ne fournit aucun DAT : chaque groupe publie les siens et les met souvent à jour. Une copie livrée avec RomSieve
serait dépassée le jour même de sa sortie. Téléchargez-les chez leurs éditeurs :

| Vos fichiers | Standard | Où |
|---|---|---|
| Consoles à cartouches et portables (NES, SNES, Megadrive, Game Boy, GBA...) | No-Intro | [DAT-o-MATIC](https://datomatic.no-intro.org/) : un DAT par système, ou le pack quotidien, une archive ZIP de tous |
| Supports optiques (PlayStation, Saturn, Dreamcast, PC Engine CD...) | Redump | [redump.org](http://redump.org/downloads/) : un DAT par système |
| Micro-ordinateurs rétro et consoles vintage (Amiga, Atari ST, CPC, C64, ZX Spectrum...) | TOSEC | [tosecdev.org](https://www.tosecdev.org/downloads) : le *TOSEC - DAT Pack - Complete* de la dernière version, une archive ZIP de tous ses DAT |
| Bornes d'arcade | MAME | produits par MAME lui-même : voir [DAT MAME](#dat-mame) et [Listes de logiciels MAME](#listes-de-logiciels-mame) |

### Choisir le bon DAT

* Un DAT ne connaît que des **dumps exacts** : un fichier est identifié quand sa taille et son CRC32 sont ceux d'une
  ROM que le DAT liste, quel que soit son nom. Un fichier d'un autre set (ROM modifiée, tronquée ou surdumpée, ancienne
  collection faite avec d'autres outils) reste **non conforme**, même avec un nom parfait. Les en-têtes copieurs ne
  posent pas de problème : ils sont détectés.
* Prenez le DAT du **système et du standard** de vos fichiers : une cartouche Game Boy est dans le DAT No-Intro
  *Nintendo - Game Boy*, un disque PlayStation dans le DAT Redump *Sony - PlayStation*. Un DAT No-Intro ne connaît pas
  les dumps Redump, et inversement.
* Préférez des **DAT récents** : chaque mise à jour ajoute des dumps et corrige des noms. Téléchargez-les de nouveau de
  temps en temps.
* Quand un téléchargement propose des DAT avec les relations **parent / clone**, prenez-les : elles aident RomSieve à
  regrouper les versions d'un jeu pour le [1G1R](languages-regions-1g1r.md).
* D'autres DAT au format Logiqx XML ou ClrMamePro conviennent aussi, comme des DAT communautaires. Chacun est lu avec la
  convention que donne son en-tête, ou à défaut celle choisie dans la liste **Convention**.

### Rassembler vos DAT

* Inutile d'extraire un pack : choisissez l'archive ZIP telle que vous l'avez téléchargée (voir
  [DAT dans une archive](#dat-dans-une-archive)).
* Placez tous vos DAT (packs, DAT Redump, autres) dans un même dossier et choisissez ce dossier : RomSieve trie tout en
  un passage (voir [Plusieurs DAT](#plusieurs-dat)). S'ils sont rangés dans des sous-dossiers, cochez **Lire aussi les
  sous-dossiers du dossier de DAT**.
* Dans la fenêtre **DAT du lot**, cochez les systèmes de votre collection : pour un nouveau dossier, aucun DAT n'est
  coché.
* Avant un premier tri, lancez une simulation et regardez les fichiers **Non conformes** de la table. S'ils sont
  nombreux, il manque le plus souvent un DAT, ou ce n'est pas le bon (voir [Dépannage](troubleshooting.md)).

## Plusieurs DAT

Un pack No-Intro, Redump ou TOSEC compte des centaines, voire des milliers de DAT, un par système. Plutôt que de trier
la source une fois par DAT, choisissez le **dossier** qui les contient :

* **Parcourir...** à côté du champ du DAT, puis **Dossier de DAT…** ;
* `--dat <dossier>` en ligne de commande ;
* ou déposez-le sur le cadre **Catalogue DAT** depuis l'explorateur de fichiers (un fichier DAT ou une archive aussi).

Ce dossier est un **lot** : la source est analysée une seule fois, chaque fichier est rangé avec le DAT qui le
reconnaît, et chaque DAT garde sa convention, ses filtres et son 1G1R.

### DAT dans une archive

Le DAT peut aussi être une **archive ZIP, 7z ou RAR**, telle qu'on la télécharge : choisissez-la par **Parcourir...**
(**Fichier DAT…**), ou `--dat pack.zip` en ligne de commande. RomSieve la lit sans rien extraire, et ne prend que ses
fichiers `.dat` et `.xml`.

* Une archive qui contient **un seul DAT** (un DAT Redump, par exemple) est ce DAT : tout se passe comme si vous aviez
  choisi le fichier lui-même.
* Une archive qui contient **plusieurs DAT** (un pack quotidien No-Intro, un pack TOSEC) est un **lot**, comme un
  dossier de DAT. La fenêtre **DAT du lot** s'ouvre une fois ses DAT lus, et le lot porte le nom de l'archive, sans
  son extension. Tous ses DAT sont lus, quel que soit leur dossier dans l'archive, et ces dossiers peuvent être
  reproduits dans la destination comme ceux d'un dossier de DAT.
* Une archive qui ne contient aucun DAT, ou qu'on ne peut pas lire, est refusée, et la ligne d'information le dit.
* Une liste de logiciels MAME au format de MAME (fichier `hash/<liste>.xml`) lue dans une archive est exportée en DAT
  XML, et non au format de MAME.

### Choisir les DAT du lot

Sous le champ, la ligne d'information résume le lot : *Lot de 3 111 DAT (2 900 TOSEC, 150 No-Intro, 61 Redump),
3 111 cochés*. Quand trois DAT au plus sont cochés, elle les nomme : *Lot de 3 111 DAT (…), 2 cochés : Commodore C64 -
Games - [D64], Commodore C64 - Demos - [D64]*.

Seuls les en-têtes des DAT sont lus pour l'afficher, en général en une fraction de seconde. Pendant cette lecture :

* une barre de progression compte les DAT lus (*1 200 / 3 111 DAT lus*) ;
* **Simuler (Dry-Run)** et **Démarrer le tri** sont grisés : le tri attend de connaître les DAT du lot ;
* les autres réglages restent modifiables, et choisir un autre DAT ou vider le champ abandonne la lecture.

Le bouton **Choisir les DAT…**, à côté de **Lire aussi les sous-dossiers du dossier de DAT** (grisé pour un fichier
DAT), ouvre la fenêtre **DAT du lot**. Elle s'ouvre d'elle-même quand vous choisissez un nouveau dossier par
**Parcourir...**, une fois ses DAT lus. Elle s'ouvre aussi au lancement ou au chargement d'un profil quand aucun DAT du
lot n'est coché. Elle s'ouvre toujours sur tous les DAT. Pour un nouveau dossier, aucun DAT n'est coché : cochez ceux
avec lesquels trier. Rouverte par **Choisir les DAT…**, elle garde vos cases.

* La fenêtre donne le nom et la convention de chaque DAT, avec une case à cocher, et son sous-dossier (`TOSEC/`) quand
  il n'est pas à la racine du dossier choisi ; l'infobulle d'une ligne nomme son fichier.
* Avec un [frontend](destination-and-transfers.md#pour-un-frontend), chaque ligne montre à droite le dossier où iront
  les fichiers de son DAT (`→ gb`). Un DAT que le frontend ne connaît pas, et qui gardera son nom comme dossier, est en
  couleur d'avertissement, et son infobulle dit pourquoi.
* **Rechercher un DAT** filtre la liste par nom, chemin (fichier compris) ou convention, mot par mot comme la
  [recherche de la table](simulation-table.md#recherche). `C64 Games D64` montre les DAT qui contiennent les trois
  mots, `-Demos` écarte ceux qui contiennent *Demos* ; la croix au bout du champ efface la recherche.
* La liste à côté de la recherche montre **Tous les DAT**, les seuls **DAT cochés** (pour retrouver d'un coup ceux
  que vous avez choisis) ou les seuls **DAT décochés**, avec la recherche. Une case changée garde sa ligne jusqu'au
  prochain changement de cette liste ou de la recherche, pour pouvoir revenir dessus.
* **Tout cocher** et **Tout décocher** s'appliquent à tous les DAT. Quand la recherche ou la liste en masquent, ils
  deviennent **Cocher les affichés** et **Décocher les affichés**, et ne touchent qu'aux DAT affichés.
* **OK** garde vos choix ; **Annuler** (ou Échap) rétablit les cases telles qu'elles étaient à l'ouverture de la
  fenêtre.
* Un DAT décoché n'est pas lu par le tri : ses fichiers sont non conformes si aucun autre DAT ne les reconnaît. Les DAT
  décochés sont enregistrés dans les réglages et les profils ; en ligne de commande, `--dat-only <nom>` choisit les DAT
  à utiliser.
* **Lire aussi les sous-dossiers du dossier de DAT**, sous la ligne d'information, ajoute au lot les DAT de ses
  sous-dossiers (un pack TOSEC rangé par constructeur, les dossiers No-Intro et Redump d'un même pack ;
  `--dat-recursive`). La case est grisée pour un fichier DAT et pour une archive, dont tous les DAT sont lus.

Un dossier (ou une archive) est refusé, et la ligne d'information dit pourquoi, quand :

* deux de ses DAT portent le même nom (sans tenir compte des majuscules) ;
* il contient un DAT de machines MAME (à choisir seul) ;
* il mêle des listes de logiciels MAME à d'autres DAT ;
* tous ses DAT sont décochés.

### Conventions d'un lot

Chaque DAT garde la convention de son en-tête : un lot peut mêler des DAT TOSEC, No-Intro et Redump, chacun lu avec ses
noms et filtré avec ses réglages de la page **Filtres**.

* La convention choisie dans la liste **Convention** ne vaut que pour les DAT qu'aucun en-tête ne reconnaît. Le journal
  nomme les DAT dont la convention détectée l'emporte sur elle.
* Le badge et la page **Filtres** suivent la convention de la plupart des DAT cochés ; **Réglages pour :** montre les
  réglages de l'autre famille.
* Les variables TOSEC du modèle restent actives dès qu'un DAT TOSEC est coché.

### Tri avec un lot

* Chaque fichier est rangé avec le **premier DAT**, dans l'ordre des chemins, qui le reconnaît par sa taille et son
  CRC32 (ou, pour un CHD, par le SHA-1 de son disque). Un descripteur et ses pistes vont ensemble, avec le DAT de leur
  premier fichier reconnu.
* Les autres DAT qui le reconnaissent sont nommés au journal et dans le panneau de détail du
  [tableau de simulation](simulation-table.md). Ses ROMs y comptent comme présentes, mais il n'est écrit qu'une fois,
  avec son DAT.
* Un fichier qu'aucun DAT ne reconnaît est **non conforme**, ou exclu par un tag de son nom, comme avec un DAT seul ;
  les filtres sont ceux de la convention de son nom.
* Le même titre dans deux DAT fait deux jeux. Le 1G1R garde une version dans chacun, un choix 1G1R manuel ne vaut que
  pour son DAT, et un jeu multi-disques n'est complet qu'avec les disques rangés avec son DAT.
* Chaque DAT a par défaut son **dossier** dans la destination ; voir
  [Un dossier par DAT](destination-and-transfers.md#un-dossier-par-dat).
* La **complétude** du bandeau réunit tous les DAT ; son info-bulle détaille chaque DAT où un jeu a été trouvé. La Miss
  List et le fixdat ne listent que les DAT où il manque des ROMs et où au moins un jeu a été trouvé
  ([Exports](exports.md#lot-de-dat)).

Seuls les DAT qui peuvent reconnaître un fichier de la source sont lus en entier, une fois les sommes de contrôle
calculées. Trier une petite source avec un pack TOSEC complet (3 000 DAT, plus d'un million de ROMs) ne garde que
quelques dizaines de Mo en mémoire. Une source qui touche tous les DAT les lit tous, deux fois (le lot, puis chaque
DAT) : environ 1,8 Go de mémoire pour un pack complet.

## Archives

Avec **Inspecter les archives (ZIP, 7z, RAR)** (option avancée, cochée par défaut), RomSieve liste les fichiers
contenus dans chaque archive et les identifie par le CRC32 enregistré dans l'archive, sans rien extraire. Les fichiers
retenus sont extraits lors du tri ; l'archive elle-même reste en place, **même en mode Déplacer**.

* Un fichier d'une archive 7z ou RAR sans CRC32 enregistré ne peut pas être identifié face au DAT.
* Dans un 7z *solide*, extraire un fichier oblige à décompresser son bloc depuis le début : l'extraction est plus
  lente.
* Une archive illisible est traitée comme un fichier ordinaire.
* Un fichier dont le nom dans l'archive est un chemin absolu ou contient `..` n'est jamais écrit : voir
  [Sécurité, purge et annulation](safety-and-undo.md).

## Fichiers CHD

RomSieve lit l'en-tête des fichiers `.chd` (versions 3 à 5) et leur liste de pistes sans les décompresser. Un CHD
illisible ou incomplet est non conforme.

* Avec un DAT de type MAME, qui liste les CHD comme des *disques*, un CHD est identifié par le SHA-1 de son en-tête.
* Un DAT Redump décrit les pistes d'un disque (`.bin`, `.cue`), pas le CHD qui les compresse : un CHD ne peut donc
  jamais y correspondre par sa somme de contrôle. **Identifier les CHD par leur nom** (option avancée) rattache un CHD
  au jeu du DAT qui porte exactement son nom. Le contenu n'est pas vérifié : ces fichiers sont signalés *identifié par
  le nom, non vérifié* et comptés à part dans la complétude.
