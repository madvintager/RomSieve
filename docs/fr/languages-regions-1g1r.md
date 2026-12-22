# Langues, régions et 1G1R

La page **Langues et 1G1R** de l'étape *Sélection* fixe les langues et les pays que vous voulez, et si RomSieve ne garde qu'une
seule version de chaque jeu.

![Réglages 1G1R](../images/fr/1g1r_settings.png)

La page suit l'ordre du raisonnement :

* en haut, **Partir d'un profil** remplit tout d'un clic (voir [Profils rapides](#profils-rapides)) ;
* au milieu, deux cadres disent quelles langues et quels pays vous voulez ;
* en bas, le cadre **Une seule version par jeu (1G1R)** dit comment choisir une version de chaque jeu.

## Langues et pays prioritaires

Deux cadres côte à côte, *Langues prioritaires* et *Pays et régions prioritaires*, montrent **vos choix par ordre de
priorité**, sous forme de puces numérotées. La puce 1 est préférée, puis la 2, et ainsi de suite.

* **Ajouter une langue** / **Ajouter un pays**, en haut à droite du cadre, ouvre une recherche par nom ou par code.
  Cliquez sur un résultat, ou appuyez sur Entrée pour ajouter le premier. L'entrée ajoutée se place en fin de liste.
* La croix d'une puce la retire de la liste.
* Pour changer le rang d'une puce, faites-la glisser sur une autre puce, ou faites un clic droit dessus :
  **En premier**, **Monter**, **Descendre** ou **Retirer**.
* Au clavier, une puce sélectionnée se déplace avec Ctrl+flèches, passe en tête avec Ctrl+Début et se retire avec Suppr.
* Le bouton **↺**, à côté, rétablit la liste par défaut.

Les codes des puces :

* les langues ont des codes à deux lettres (`en`, `fr`, `de`, `ja`...) ; `m` désigne les versions *multilingues* (`M3`,
  ou plusieurs langues) ;
* les pays ont des codes à deux lettres (`FR`, `US`, `JP`...), et les régions les leurs : `EU` (Europe), `WO` (Monde),
  `AS` (Asie), `SCAN` (Scandinavie), `LA` (Amérique latine)...

### Filtrage

Sous les puces de chaque cadre, un filtre exclut les jeux qui ne sont dans aucune de vos langues, ou d'aucun de vos
pays :

* **Ne garder que les jeux dans ces langues** : exclut les jeux disponibles dans aucune de vos langues.
* **Ne garder que les jeux de ces pays et régions** : exclut les jeux parus dans aucun de vos pays.

**Garder quand même les jeux qui n'existent dans aucune de ces langues** (ou **aucun de ces pays**) est en retrait sous
son filtre. Cochée par défaut, elle n'agit qu'avec le filtre. Quand un jeu n'existe dans aucune de vos langues (ou aucun
de vos pays), elle garde sa version disponible au lieu de l'exclure. Elle est recommandée, sauf pour une collection
strictement unilingue.

## 1G1R : un jeu, une ROM

Une collection contient souvent de nombreuses versions d'un même jeu : plusieurs régions, révisions, dumps alternatifs,
versions crackées et propres... Avec **Une seule version par jeu (1G1R)**, la case du titre du cadre du bas, RomSieve
regroupe les versions de chaque jeu et ne garde que la meilleure. Les autres sont **Exclues**, avec la raison, par
exemple *1G1R : Jeu (Europe).sfc retenu (langue FR préférée à EN)*.

* La version retenue y est nommée comme le tri l'écrit : par son nom dans le DAT, ou par son propre nom (celui du
  fichier dans une archive, jamais celui de l'archive).
* Les versions d'un jeu sont regroupées par leur titre, normalisé (articles, accents, chiffres romains...), et leur
  système. Avec un DAT, elles le sont aussi par ses relations parent / clone.
* Activer le 1G1R active aussi le filtrage par langues, sur lequel il s'appuie.

**Cas particuliers**

*(TOSEC)* Un même titre peut désigner des jeux différents : le `Defender` d'Atari et celui d'un magazine de 1994.
RomSieve les sépare d'après l'éditeur et l'année :

* Deux éditeurs dont les noms n'ont aucun mot commun sont deux jeux quand leurs versions sont séparées par trois ans ou
  plus, ou que l'année de l'un est inconnue (`19xx`). `Kalah (1980)(Cursor Magazine)` et `Kalah (1989)(RUN-IDG
  Communications)` sont gardés tous les deux.
* Une réédition (`[re-release]`), un label de réédition (Kixx, Erbe, Hit Squad...) ou un éditeur inconnu (`-`) restent
  des versions du jeu le plus proche. `Moon Patrol (1983)(Atari)` et `Moon Patrol (1984)(Atarisoft)`, à un an d'écart,
  restent un seul jeu. Une réédition qu'aucune marque ne signale, des années plus tard, est donc gardée à part.
* Une édition localisée, dans une autre langue que l'anglais (`(de)`, `(ES)` sans langue...), rejoint le jeu le plus
  proche. À trois ans ou plus de tous les jeux de son titre, avant comme après, c'est presque toujours un autre jeu,
  gardé à part. `Tank (1984)(Hebdogiciel)(fr)`, listing d'un magazine français, et `Tank (1987)(Ocean)` sont gardés tous
  les deux, comme `Inca v1.2 (1985)(Hayden Software)` et `Inca (1992)(Coktel Vision)(FR)`.
* Un jeu en anglais d'un pays non anglophone n'est pas une édition localisée. `Keycode (1993)(LeCount, Darryl)(DE)(en)`,
  jeu d'un auteur allemand, et `Keycode (1983)(CCS)` sont gardés tous les deux.

### Profils rapides

Les boutons **Partir d'un profil**, en haut de la page, remplacent les langues, les pays et les réglages 1G1R ; leur
infobulle les décrit. Un profil active le 1G1R et remplit les listes : ajustez-les ensuite à votre convenance. Les
profils France, USA et Japon préfèrent aussi les versions unilingues.

| Profil | Langues | Pays | Vidéo |
|---|---|---|---|
| **France** | fr > multilingue > en | FR, EU, WO, US, GB, CA, AU, JP | PAL |
| **Europe multilingue** | multilingue > fr > en > de > es > it | EU, WO, FR, GB, DE, ES, IT, US, AU, JP | PAL |
| **USA** | en > multilingue | US, WO, CA, EU, GB, AU, JP | NTSC |
| **Japon** | ja > en | JP, AS, WO, US, EU | NTSC |

### Choix de la meilleure version

Les candidates sont comparées critère par critère : le premier critère qui les distingue décide. Un critère sur lequel
elles sont à égalité, par exemple faute d'information dans leurs noms, laisse décider le suivant.

Une candidate est une version complète d'un jeu. Tous les disques d'une même édition multi-disques concourent ensemble,
et ses caractéristiques sont lues sur son premier fichier (le disque 1). Les informations viennent :

* surtout du **nom du fichier**, analysé selon sa convention (TOSEC, No-Intro ou Redump), et de son **extension** ;
* avec un DAT, du nom que le DAT donne au fichier reconnu, celui sous lequel il est écrit : un fichier nommé autrement
  dans la source garde le format que lui donne le DAT. Le DAT fournit aussi les relations parent / clone ;
* pour un set MAME, de sa machine dans le DAT (description, année, fabricant, statut d'émulation) ;
* pour un logiciel d'une liste MAME, de son entrée dans le DAT de la liste (description, année, éditeur, prise en charge
  par MAME).

Chaque convention a **son propre ordre des critères**, fait des seuls critères qui peuvent départager deux de ses
versions. Un DAT Redump ne liste que des dumps vérifiés, un nom No-Intro ne marque aucun chipset Amiga, une borne MAME
n'est ni PAL ni NTSC... Une version suit l'ordre de sa convention ; une version dont la convention n'est pas connue suit
l'ordre de TOSEC.

La raison affichée pour une version exclue nomme le critère décisif. Par exemple *version v1.2 > v1.0*, ou *version
v1.0 > sans version* face à un nom sans numéro de version, qui passe après tous les autres.

#### Les critères

* **Langue (rang de priorité)** : la version dont la langue est la mieux placée dans vos *Langues prioritaires*
  l'emporte. Les langues sont celles du nom (`(fr)`, `(En,Fr,De)`, `M3`...). Quand le nom n'en donne aucune, elles sont
  déduites du pays : `(France)` vaut `fr`, `(USA)` et `(Europe)` valent `en`, `(Japan)` vaut `ja`... Un nom sans langue
  ni pays compte comme anglais. Le code `m` (multilingue) correspond à une version multilingue qui contient au moins
  deux de vos langues, ou une seule si votre liste n'en compte qu'une. Il correspond aussi à une version dont le nom ne
  détaille pas les langues (`M3`). Une version dans aucune de vos langues passe après toutes les autres.
* **Set complet** : un set dont tous les disques sont présents l'emporte sur un set incomplet ; pour MAME, un set qui
  a toutes ses ROM et tous ses CHD. Le nombre de disques attendu vient du nom (`(Disk 1 of 3)`) ou, à défaut, du plus
  grand numéro de disque trouvé (`(Disc 1)`, `(Disk 2)`...). Un set auquel il manque des disques ne se joue pas : il
  perd aussi face à une version sur un seul disque, une démo par exemple. Une version sur une seule disquette, elle, ne
  perd que face à un set complet de disquettes. C'est le plus souvent ce set compacté sur une disquette par un groupe de
  crack, ce que son nom ne dit pas. Sa raison le précise : « set complet de 2 disques préféré à une version sur un seul
  disque ». Ce n'est pas le cas d'une cassette, dont l'image contient toute la bande : une cassette entière et ses faces
  (`Side A`, `Side B`) sont départagées par les critères suivants.
* **Chipset Amiga (machine AGA)** : sans effet tant que l'option *Machine Amiga* de la page Filtres ne vaut pas
  **Amiga 1200, 4000, CD32 (AGA)**. Avec cette machine, les versions AGA et OCS d'un même jeu n'en font qu'un. Le
  chipset vient du nom TOSEC. La version AGA (`(AGA)`, `(A1200)`...) passe en premier, puis une version qui tourne sur
  les deux familles (`(OCS-AGA)`, `(ECS-AGA)`), puis une version corrigée pour AGA (`[f AGA NOMAD]`), puis une version
  OCS / ECS (sans marque de chipset).
* **Bon dump (vérifié d'abord)** : un dump vérifié (`[!]` en TOSEC) l'emporte sur un dump sans marque. Celui-ci
  l'emporte sur un mauvais dump (`[b]`, `(Bad Dump)`), infecté par un virus (`[v]`), surdimensionné (`[o]`) ou tronqué
  (`[u]`). Tous les dumps d'un DAT Redump sont vérifiés, et une ROM MAME marquée *baddump* est le meilleur dump connu :
  leurs ordres n'ont pas ce critère.
* **Version originale** : la version originale l'emporte sur une version modifiée, et le jeu complet sur sa démo. Du
  moins pénalisé au plus pénalisé :

  1. les correctifs (`[f]`) ;
  2. les rééditions (`(Virtual Console)`, `(Switch Online)`..., `[re-release]` en TOSEC) ;
  3. les traductions (`[tr]`, `[T-Fr]`) ;
  4. les dumps alternatifs (`[a]`) ;
  5. les cracks (`[cr]`) ;
  6. les trainers (`[t]`, `[t +2]`) ;
  7. les versions modifiées (`[m]`) ;
  8. les hacks (`[h]`, `(Hack)`) ;
  9. les versions pirates (`[p]`, `(Pirate)`) ;
  10. les versions de développement (`(alpha)`, `(beta)`, `(proto)`, `(preview)`...) ;
  11. les démos (`(demo)`, `(demo-playable)`, `(Demo)`, `(Kiosk)`...) ;
  12. les ADF étendus.

  Chaque marqueur supplémentaire pénalise encore : `[a2]`, `[cr3]`... passent après `[a]`, `[cr]`. En TOSEC, à
  marqueurs égaux, l'édition originale d'un jeu passe aussi devant sa réédition plus tardive par un label qui ne faisait
  que rééditer (Kixx, Encore, Hit Squad, 2.99 Classics, G.I. Games, Blue Ribbon...). `Dragon's Lair (1986)(Software
  Projects)` l'emporte ainsi sur `(1990)(Encore)`. Pour MAME, un bootleg ou un hack perd face au set original. Pour un
  logiciel d'une liste MAME, une version pirate, un hack, un crack, une version avec trainer ou un prototype perd face à
  la version commerciale.
* **Reconnue par RetroAchievements** : *(No-Intro)* sans effet, et grisé dans la liste des critères, tant que
  **Utiliser les données RetroAchievements** n'est pas cochée dans la page Filtres (voir
  [RetroAchievements](filters.md#retroachievements)). Avec les données, une version que RetroAchievements reconnaît
  l'emporte, pour jouer avec ses succès : entre `(Europe)` et `(USA)`, celle dont les succès se déclenchent. Une
  version non reconnue, ou qui n'a pas pu être comparée, passe après. Le critère vient après *Version originale* : un
  mauvais dump ou un hack ne l'emporte jamais grâce à lui. La raison nomme le jeu : « reconnue par RetroAchievements
  (Tetris, n° 1234) ».
* **Machine ZX Spectrum** : sans effet tant que l'option *Machine ZX Spectrum* de la page Filtres vaut **Toutes les
  machines**. Avec un modèle choisi, les versions machine d'un même jeu n'en font qu'un, et la version qui tire le
  meilleur parti du modèle l'emporte. Sur un 128K, c'est la version `(128K)`, puis `(48K-128K)`, puis 48K (sans
  marque), puis `(16K-48K)` et `(16K)`. Le critère passe après *Version originale* : une version propre l'emporte sur
  une version modifiée faite pour un modèle plus récent.
* **Émulation MAME (statut du driver)** : une machine dont l'émulation est *bonne* l'emporte sur une émulation
  *imparfaite*, qui l'emporte sur une émulation *préliminaire*. Le statut vient du DAT produit par `mame -listxml`.
  Pour un logiciel d'une liste MAME, c'est sa prise en charge par MAME (*pris en charge*, puis *partiellement*, puis
  *non pris en charge*), que seuls les fichiers hash de MAME donnent.
* **Pays / région (rang de priorité)** : la version dont un pays figure le plus haut dans vos *Pays et régions
  prioritaires* l'emporte. Les pays sont ceux du nom (`(France)`, `(Europe)`, `(USA, Europe)`, `(FR)`...) ; `UK` et
  `GB` sont équivalents. Une version sans pays dans votre liste, ou sans pays du tout, passe après les autres. *(TOSEC)*
  Une version dont le nom ne donne ni pays ni langue est souvent l'originale d'un éditeur européen. Elle compte comme
  **Monde** (`WO`) quand votre liste le contient, à sa place. Avec FR, EU, WO, US, elle passe après `(FR)` et `(EU)`,
  mais avant `(US)`, et le tableau le dit : « version sans pays (comptée Monde, WO) préférée à US ».
* **Standard vidéo préféré** : compare les versions au standard choisi sur la ligne du critère : **Indifférent**
  (sans effet), **PAL (50Hz / Europe)** ou **NTSC (60Hz / USA, Japon)**. Une version du standard choisi l'emporte sur
  une version inconnue, qui l'emporte sur une version de l'autre standard. Le standard vient du nom (`(PAL)`, `(NTSC)`)
  ou, à défaut, des pays : `USA`, `Japan`, `Canada`, `Brazil`, `Korea`... sont NTSC ; `France`, `Germany`, `Europe`,
  `Australia`... sont PAL. Une version de pays des deux standards convient aux deux préférences.
* **Type de média préféré** : compare les versions TOSEC au support choisi sur la ligne du critère (disquettes,
  cassettes, cartouches, images CD, disque dur et WHDLoad ; **Indifférent** : sans effet). Une version sur le support
  choisi l'emporte. Le support se déduit de l'extension :

  * disquettes : `.adf`, `.d64`, `.st`... ;
  * cassettes : `.tap`, `.tzx`, `.cdt`... ;
  * cartouches : `.crt`, `.rom`... ;
  * CD : `.iso`, `.cue`, `.chd`... ;
  * disque dur : `.lha`, `.hdf`.

  Sinon, il se déduit d'une mention du nom : `(Disk 1 of 2)`, `(Tape)`, `(Cart)`.
* **Fidélité du format** : à support égal, le format d'image le plus fidèle à l'original l'emporte, d'après
  l'extension :
  * disquettes : `.ipf`, `.stx`, `.g64`, `.scp`, `.fdi`, `.jfd` (et les images `(sps)`) > `.adf`, `.d64`, `.dsk`,
    `.st`, `.msa`, `.img` > `.dms`, `.dmz` ;
  * disques optiques : `.chd` > `.cue`, `.gdi` > `.cdi`, `.mds`, `.ccd`, `.nrg` > `.iso` ;
  * cassettes : `.tzx`, `.cdt`, `.pzx`, `.uef` > `.tap`, `.cas`, `.t64`, `.k7` > `.wav`, `.voc` ;
  * disque dur : `.lha`, `.hdf` > `.vhd` > `.hdz` ;
  * cartouches : `.crt`, `.nes`, `.sfc`, `.gb`, `.gbc`, `.gba`, `.md`, `.gen`, `.smd` > `.rom`, `.smc`, `.a26`,
    `.pce`, `.sms`, `.gg`... > `.bin`.

  Une extension inconnue se place au niveau intermédiaire.
* **Une ou plusieurs langues** : suit le choix de la ligne du critère. Avec **Une seule langue** (par défaut), une
  version dans une seule langue l'emporte sur une version multilingue (`M3`, `(En,Fr,De)`) ; avec **Plusieurs
  langues**, c'est l'inverse.
* **Pays parlant la langue choisie** : préfère la version dont le pays parle la langue retenue. Pour un francophone,
  une version française de `(France)` l'emporte sur une version française de `(USA)`. Viennent ensuite, au même rang,
  une version d'une région européenne ou mondiale (`Europe`, `World`, `Scandinavia`) dans une langue européenne de
  votre liste, une version dont le pays parle une autre de vos langues, et une version sans pays. Une version d'un pays
  dont vous ne parlez aucune langue vient en dernier. Le Canada compte pour l'anglais et le français, la Belgique pour
  le français, le néerlandais et l'allemand, la Suisse pour l'allemand, le français et l'italien.
* **Version la plus récente** : la version au numéro le plus élevé l'emporte (`v1.2` avant `v1.1`, `v1.10` avant
  `v1.9`, `v1.0a` avant `v1.0`). Le numéro vient du champ version du nom TOSEC, de `(v1.1)` en No-Intro, ou à défaut
  d'un `v…` ou `r…` trouvé dans le nom. Une version sans numéro passe après toute version numérotée.
* **Révision la plus récente** : la révision la plus élevée l'emporte : `(Rev 2)` avant `(Rev 1)`, `(Rev B)` avant
  `(Rev A)`, ou `(PRG1)` avant `(PRG0)`. Une version sans révision passe après.
* **Date la plus récente** : la date du nom la plus récente l'emporte (`(1991-03-12)` avant `(1990)`). Elle est lue
  dans les noms TOSEC, dont la date est obligatoire, et dans les noms No-Intro et Redump, où elle date une version de
  développement (`(Proto) (2000-01-10)` avant `(Proto) (1999-10-07)`). Elle l'est aussi dans les descriptions MAME : la
  date d'un prototype d'une liste de logiciels, `prototype 19940420`. Une date incomplète (`19xx`, `1990-xx`,
  `1998-12-xx`) perd ses parties inconnues : `1990-05` l'emporte sur `1990`, et `19xx` compte comme une absence de
  date. Une version datée l'emporte sur une version sans date.
* **Le plus de disques (set incomplet)** : entre deux versions dont il manque des disques, celle dont on a trouvé le
  plus de disques ou de parties distincts l'emporte (`Disk 1`, `Disk 2`... ou `Side A`, `Side B`).
* **Parent plutôt que clone** : avec un DAT, la version parente d'un jeu l'emporte sur ses clones (attribut `cloneof`
  du DAT). Un set dont le DAT fait de chaque disque un clone de l'un d'eux, comme les DAT No-Intro de disquettes, compte
  comme parent. Sans DAT, toutes les versions comptent comme parentes et ce critère ne départage rien. Les DAT TOSEC ne
  décrivent aucun clone : l'ordre de TOSEC n'a pas ce critère.

Toujours en dernier vient le **nom** lui-même. Le nom de fichier le plus court l'emporte, car un nom chargé de mentions
décrit en général une variante ; les mentions de rôle de disque `(Intro)`, `(Game)`, `[bootable]` et `[non-bootable]`
ne sont pas comptées. Puis vient le premier nom dans l'ordre des codes de caractères, pour que le résultat ne dépende
jamais de l'ordre des fichiers sur le disque.

La version retenue garde un fichier par support. Chaque disque et chaque face d'un disque (`Disk 1 of 2 Side A` et
`Disk 1 of 2 Side B`, ou `Side A` et `Side B`) sont autant de supports. Une version peut contenir plusieurs dumps d'un
même support, par exemple avec **Compléter un set avec les disques d'un autre dump**, qui réunit les dumps d'un disque
qui ne diffèrent que par un hack, un trainer ou un correctif. Les mêmes critères, dans le même ordre, choisissent alors
le meilleur dump de chaque support. Les autres sont des **Doublons**, dont la raison nomme le dump retenu et le critère
qui l'a choisi : « Doublon 1G1R du même support : Jeu (Side A).d64 retenu (version originale vs modifiée) ».

**Cas particuliers**

* Quand seuls les noms départagent deux dumps, la raison le dit : « nom de fichier le plus court » ou « premier nom dans
  l'ordre alphabétique ». C'est le cas de deux étiquettes d'un même disque, `(Disk 1 of 2 Side B)` et `(Disk 1 of 2
  Side B)(Character)`.
* Deux fichiers identiques sont dits de « contenu identique, même CRC32 ». C'est le cas d'un disque qu'un DAT TOSEC a
  retiré parce qu'il était identique à un autre, et qu'il identifie comme cet autre disque.
* Un dump `[savegame]` est le disque du jeu avec une partie sauvegardée, un dump `[docs]` le disque du jeu avec sa
  documentation ajoutée. Ce sont d'autres dumps du même disque : à marques égales, celui qui n'a pas la mention
  l'emporte (« nom de fichier le plus court »).

#### Ordres par défaut

Le tableau donne le rang de chaque critère dans l'ordre par défaut de chaque convention.

| Critère | TOSEC | No-Intro | Redump | MAME | Listes MAME |
|---|:-:|:-:|:-:|:-:|:-:|
| Langue (rang de priorité) | 1 | 1 | 1 | 5 | 1 |
| Set complet | 2 | 2 | 2 | 1 | 2 |
| Chipset Amiga (machine AGA) | 3 | | | | |
| Bon dump (vérifié d'abord) | 4 | 3 | | | |
| Version originale | 5 | 4 | 3 | 2 | 3 |
| Reconnue par RetroAchievements | | 5 | | | |
| Machine ZX Spectrum | 6 | | | | |
| Émulation MAME (statut du driver) | | | | 3 | 4 |
| Pays / région (rang de priorité) | 7 | 6 | 4 | 6 | 5 |
| Standard vidéo préféré | 8 | 7 | 5 | | 6 |
| Type de média préféré | 9 | | | | |
| Fidélité du format | 10 | 8 | 6 | | |
| Une ou plusieurs langues | 11 | 9 | 7 | | 7 |
| Pays parlant la langue choisie | 12 | 10 | 8 | 10 | 8 |
| Version la plus récente | 13 | 11 | 9 | 7 | 9 |
| Révision la plus récente | 14 | 12 | 10 | 8 | 10 |
| Date la plus récente | 15 | 13 | 11 | 9 | 11 |
| Le plus de disques (set incomplet) | 16 | 14 | 12 | | |
| Parent plutôt que clone | | 15 | 13 | 4 | 12 |

Une case vide est un critère qui ne peut départager deux versions de la convention : il ne figure pas dans son ordre.
En mode « pays d'abord », le pays passe en tête des ordres de TOSEC, No-Intro, Redump et des listes MAME.

Les DAT No-Intro de disquettes, comme celui de l'Acorn Archimedes, ont des jeux sur plusieurs disquettes et des images
de formats différents (`.adf`, `.jfd`). L'ordre de No-Intro a donc *Set complet*, *Fidélité du format* et *Le plus de
disques*, sans effet sur un DAT de cartouches.

### Modifier la cascade

Le bouton **Modifier l'ordre…**, sur la ligne *Ordre des critères*, ouvre le panneau des ordres. **Réglages pour :**
TOSEC, No-Intro, Redump, MAME ou Listes MAME choisit l'ordre affiché : celui de la convention de votre collection, ou un
autre, qui est conservé pour vos autres collections. Sélectionnez un critère et montez-le ou descendez-le, ou
rétablissez l'ordre par défaut.

* Sous la liste, une phrase nomme les critères des autres conventions, que celle-ci n'a pas.
* Les critères qui comparent les versions à une préférence la portent sur leur ligne, dans une liste déroulante :
  **Standard vidéo préféré**, **Type de média préféré** et **Une ou plusieurs langues**. Un profil rapide les change
  aussi.

L'ordre est le seul réglage de l'ordre de la langue et du pays : leur place dit lequel des deux l'emporte, y compris
pour les filtres de langue et de pays.

* La phrase à côté du bouton le rappelle : *La langue l'emporte sur le pays.* ou *Le pays l'emporte sur la langue.*
* Placer le pays au-dessus de la langue dans l'ordre de TOSEC, de No-Intro, de Redump ou des listes MAME fait de même
  dans les autres. L'ordre des sets MAME garde le sien.
* Rétablir l'ordre par défaut garde en tête la langue ou le pays, comme l'ordre en cours.

Les critères sans effet sur la collection que vous triez sont en gris et en italique dans la liste. Survolez un critère
pour savoir ce qu'il compare et, s'il est grisé, pourquoi il est sans effet. RomSieve ne grise un critère que lorsqu'il
est certain qu'il ne départage aucune version :

* **Chipset Amiga (machine AGA)** tant que la *Machine Amiga* choisie n'est pas un Amiga AGA. Il est aussi grisé quand
  aucun nom du DAT ne marque un chipset (`(AGA)`, `(A1200)`, `(OCS-AGA)`...) ni une correction pour AGA
  (`[f AGA NOMAD]`), comme dans un DAT Atari ST ;
* **Machine ZX Spectrum** tant que la *Machine ZX Spectrum* choisie est **Toutes les machines**, ou quand aucun nom
  du DAT ne marque une machine ZX Spectrum (`(128K)`, `(48K-128K)`, `(16K)`...) ;
* **Standard vidéo préféré** et **Type de média préféré** tant que leur ligne indique **Indifférent** ;
* **Type de média préféré** et **Fidélité du format** quand tous les fichiers du DAT ont le même support et le même
  format, comme un DAT TOSEC (`[ADF]`, `[ST]`, `[TZX]`...) ou un DAT de cartouches. L'option avancée *Identifier les CHD
  par leur nom* leur rend leur effet, un CHD gardant son extension ;
* **Parent plutôt que clone** sans DAT, ou avec un DAT qui ne décrit aucune relation parent / clone.

Ce qui dépend du DAT n'est grisé qu'une fois le DAT entièrement lu. Rien ne l'est pour un dossier de DAT, dont chaque
DAT n'est lu qu'au moment du tri.

Après une simulation, chaque critère affiche à droite le nombre de jeux qu'il a départagés : ceux où il a désigné la
version retenue face à au moins une autre version.

* Un jeu compte une fois pour chaque critère qui a écarté l'une de ses versions. Un jeu à une seule version, ou dont la
  version a été choisie à la main, n'est compté par aucun.
* Un 0 grisé signale un critère qui n'a rien décidé dans cette collection.
* Les nombres suivent les versions choisies à la main. Ils disparaissent dès qu'un réglage change, l'ordre des critères
  compris, puisqu'ils décriraient un autre tri : relancez alors la simulation.

Cliquez sur un nombre pour voir ces jeux. L'étape Résultats s'ouvre, et la table n'affiche plus que les jeux départagés
par ce critère : pour chacun, la version retenue et les versions que ce critère a écartées (pas celles qu'un autre
critère a écartées). Un bandeau au-dessus de la table le rappelle ; son bouton **Tout afficher** retire le filtre. Ce
filtre se combine avec la recherche et les pastilles de statut : avec la pastille « Retenus », la table ne montre que
les versions retenues.

### Ordre des sets MAME

Par défaut, l'ordre des sets MAME retient le parent choisi par les développeurs de MAME. Il ne l'écarte que s'il est
incomplet, un bootleg ou un hack, ou moins bien émulé qu'un clone. La langue, le pays, la version, la révision, la date
et le pays parlant la langue choisie ne départagent que des clones dont le parent est absent ou écarté.

Pour préférer les versions de votre région (un clone `USA` ou `Japan` plutôt qu'un parent `World`), placez la langue ou
le pays au-dessus de *Parent plutôt que clone*. Modifier cet ordre ne change pas lequel de la langue ou du pays
l'emporte pour les autres collections. Les pays prioritaires gardent leur effet de filtre : sans langue prioritaire, un
set d'un pays de votre liste l'emporte toujours sur un set d'un autre pays.

### Ordre des listes de logiciels MAME

Les logiciels d'une [liste de logiciels MAME](naming-conventions-and-dats.md#listes-de-logiciels-mame) sont des
cartouches, disquettes et cassettes parues par région : leur ordre est proche de celui de No-Intro, la langue en tête.

* Un logiciel auquel il manque une ROM perd face à un logiciel complet, comme un set MAME.
* Un logiciel mieux pris en charge par MAME l'emporte sur les autres quand le DAT le dit (fichiers hash de MAME).
* Le parent choisi par MAME ne départage que ce que rien d'autre ne départage. Avec un DAT SabreTools, qui ne nomme
  aucun parent, *Parent plutôt que clone* est grisé.

### Autres préférences

Toutes les options du 1G1R sont dans son cadre, sous la case qui l'active. Tant que le 1G1R est désactivé, elles restent
visibles mais grisées, et le cadre dit que toutes les versions qui passent les filtres sont gardées.

**Noms TOSEC**, à droite, n'agit qu'avec la convention TOSEC, ou tant qu'elle n'est pas encore connue. Avec une autre
convention, l'option reste visible mais grisée, une phrase dit pourquoi, et elle garde sa valeur.

* **Autoriser les versions modifiées [cr, t, h] si aucune version propre n'existe** : pour un jeu qui n'existe
  qu'en versions modifiées, garde la meilleure d'entre elles plutôt qu'aucune.

### Corriger un choix

Si RomSieve ne garde pas la version que vous voulez, faites un clic droit sur cette version dans le tableau de
simulation et choisissez **Retenir cette version comme gagnante 1G1R** : voir
[Le tableau de simulation](simulation-table.md#forcer-un-gagnant-1g1r).
