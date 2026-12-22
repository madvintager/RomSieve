# Patchs

Un patch est un petit fichier qui ne contient que les **différences** entre une ROM et sa version modifiée : une
traduction, une correction de bogues, un hack. On le diffuse à la place de la ROM modifiée, puisque diffuser la ROM
reviendrait à diffuser le jeu ; c'est à chacun de l'appliquer à sa propre copie.

RomSieve applique les patchs d'un dossier aux ROMs de votre collection : chaque patch dont la ROM d'origine est
identifiée dans la source donne une **version patchée**. Elle est écrite dans la destination à côté de la version
d'origine, ou dans un dossier à part (voir [Un dossier Patchs](#un-dossier-patchs)). La ROM d'origine n'est **jamais
modifiée**.

Un patch ne s'applique qu'à la ROM exacte pour laquelle il a été fait : même région, même révision, même dump. RomSieve
la trouve pour vous par sa somme de contrôle (CRC32), ce qui demande un [fichier
DAT](naming-conventions-and-dats.md#fichiers-dat).

## Formats pris en charge

| Format | Extension | ROM d'origine trouvée par | Contrôles |
|---|---|---|---|
| **IPS** | `.ips` | votre choix, sinon le CRC32 écrit dans le nom du patch, ou dans son readme (voir [Rapprochement](#rapprochement)) | aucun : le format n'enregistre aucune somme de contrôle |
| **IPS32** | `.ips` ou `.ips32` | votre choix, sinon le CRC32 écrit dans le nom du patch, ou dans son readme | aucun |
| **UPS** | `.ups` | le CRC32 et la taille qu'il enregistre | CRC32 du patch, de la ROM d'origine et du résultat |
| **BPS** | `.bps` | le CRC32 et la taille qu'il enregistre | CRC32 du patch, de la ROM d'origine et du résultat |
| **xdelta** | `.xdelta`, `.xdelta3`, `.xd3`, `.vcdiff`, `.delta` | votre choix, sinon le CRC32 écrit dans le nom du patch, ou dans son readme | Adler-32 de chaque partie du résultat, quand le patch l'enregistre (xdelta3 le fait par défaut) |
| **PPF** 1.0, 2.0, 3.0 | `.ppf` | l'extrait de sa ROM qu'il contient, s'il en a un (voir [Extrait des PPF](#extrait-des-ppf)) ; sinon votre choix, puis le CRC32 écrit dans le nom du patch, ou dans son readme ; à défaut, il est essayé sur vos ROMs pour vous proposer la sienne (voir [PPF sans extrait](#ppf-sans-extrait)) | l'extrait et, quand le patch les enregistre, les octets d'origine qu'il remplace ; aucun pour les autres |

Le format est lu dans le contenu du fichier, pas seulement dans son extension. UPS et BPS sont les plus sûrs : ils ne
s'appliquent qu'à la bonne ROM et vérifient leur résultat. Un patch abîmé ou tronqué est refusé avant d'être appliqué.

Un patch **xdelta** (le format VCDIFF qu'écrit xdelta3) sert souvent aux images disques des consoles à CD :

* Il peut être gros : RomSieve le lit au fil de son application, sans le charger en mémoire, jusqu'à 4 Go pour le patch
  et 16 Go pour le résultat.
* Comme un IPS, il n'enregistre pas le CRC32 de sa ROM d'origine, mais il vérifie chaque partie de son résultat, ce qui
  refuse une mauvaise ROM.
* Un xdelta compressé en LZMA (`xdelta3 -S lzma`) est lu ; un xdelta compressé en DJW ou en FGK (`-S djw`, `-S fgk`) est
  refusé, avec le nom de sa compression.
* Un xdelta fait à partir d'un descripteur (`.cue`, `.gdi`) contient toute l'image du disque, et non l'une de ses
  pistes : aucune ROM n'est son origine, et il est refusé.

Un patch **PPF** (PlayStation Patch File) sert aux images des disques de la PlayStation et de la Saturn, parfois à une
cartouche :

* Il en existe trois versions, toutes appliquées.
* Il n'enregistre aucune somme de contrôle de son résultat.
* Sa courte description s'affiche dans la fenêtre **Patchs**.
* Un PPF peut agrandir la ROM, comme un IPS.

Les formats APS (`.aps`), EBP (`.ebp`), RUP (`.rup`), BSDiff (`.bdf`, `.bsdiff`), PMSR (`.pmsr`) et DPS (`.dps`) ne sont
pas pris en charge. Leurs fichiers ne sont jamais appliqués, mais chacun est signalé parmi les patchs non appliqués,
avec son format, et peut être écarté. Le format est reconnu à la signature du fichier quand il en a une, sinon à son
extension : un APS nommé `.ips` est signalé comme un APS. Les sets d'arcade MAME et les logiciels des listes MAME ne
sont jamais patchés.

## Dossier des patchs

Dans l'étape **Collection**, le cadre **Patchs** a le champ **Dossier des patchs**, avec son bouton **Parcourir...**. Il
est toujours affiché, quelle que soit la convention. À côté de son titre, **Gérer les patchs…** ouvre la fenêtre
**Patchs** sur la dernière simulation (voir [La liste des patchs](#la-liste-des-patchs)) ; il est grisé tant qu'aucune
simulation n'a trouvé de patch.

* Le dossier est lu avec ses **sous-dossiers**. Seuls les fichiers `.ips`, `.ips32`, `.ups`, `.bps`, xdelta et `.ppf`
  sont appliqués ; ceux des formats non pris en charge (voir [Formats pris en charge](#formats-pris-en-charge)) sont lus
  pour être signalés. Sont lus aussi les textes `.txt` et `.nfo` qui peuvent donner la ROM d'origine d'un IPS, d'un
  xdelta ou d'un PPF (voir [Rapprochement](#rapprochement)).
* Les patchs rangés dans des **archives** ZIP, 7z ou RAR du dossier sont lus aussi.
* Le dossier peut se trouver dans la source : ses fichiers ne sont pas triés comme des fichiers de la collection. S'il
  est la source elle-même, seuls les patchs sont mis de côté, y compris ceux d'un format non pris en charge, et vos ROMs
  sont triées comme d'habitude.
* La destination ne doit pas chevaucher le dossier des patchs, ni dans un sens ni dans l'autre : sous l'étape
  **Sortie**, une ligne le signale (*Chevauche les patchs*), et la simulation comme le tri sont refusés. Une purge ne
  touche jamais au dossier des patchs.

La case **Appliquer les patchs**, à côté du titre du cadre, est cochée par défaut, et se coche d'elle-même quand vous
choisissez un dossier avec **Parcourir...**. Décochée, aucun patch n'est appliqué, mais le dossier reste dans les
réglages et les profils pour la prochaine fois :

* il n'est pas lu ;
* **N'écrire que les versions patchées** et le dossier des versions patchées sont grisés ;
* le journal dit que l'application des patchs est désactivée.

Le reste ne change pas : un dossier des patchs placé dans la source n'est toujours pas trié comme des ROMs, et la
destination ne doit toujours pas le chevaucher, pour qu'une purge ne mette jamais vos patchs en quarantaine.

Le journal de la simulation dit combien de patchs ont été trouvés et combien ont donné une version patchée.

## Rapprochement

Seule une ROM **identifiée dans le DAT** peut recevoir un patch, quel que soit son statut : une version écartée par le
1G1R reçoit son patch comme une autre. C'est souvent le cas d'une traduction, faite pour la version japonaise d'un jeu
que le 1G1R écarte au profit de la version américaine.

* **Votre choix** passe avant tout : un IPS, un xdelta ou un PPF que vous avez appliqué à une ROM dans la fenêtre
  **Patchs** s'applique à cette ROM, quoi que disent son nom et son readme. Un patch que vous avez écarté n'est jamais
  appliqué (voir [Vos choix](#vos-choix)).
* Un **UPS** ou un **BPS** désigne sa ROM d'origine par le CRC32 et la taille qu'il enregistre.
* Un **IPS** n'enregistre rien : sans votre choix, son nom doit donner le CRC32 de la ROM d'origine, en 8 chiffres
  hexadécimaux, entre crochets, entre parenthèses ou séparé du reste du nom (`Jeu (Japan) (T-En) [47E70E08].ips`,
  `(0x47e70e08)`).
* Un IPS dont le nom ne donne aucun CRC32 le prend dans son **readme**, s'il en a un. La plupart des patchs le donnent,
  sous la forme qu'emploie romhacking.net (`File/ROM CRC32: 47E70E08`) ou une autre (`CRC32 : 0x47e70e08`). Voir [Readme
  des IPS](#readme-des-ips).
* Un IPS sans CRC32, ni dans son nom ni dans son readme, n'est pas appliqué : choisissez sa ROM dans la fenêtre
  **Patchs** (voir [Choisir la ROM du patch](#choisir-la-rom-du-patch)).
* Un **xdelta** n'enregistre pas de CRC32 non plus : sa ROM se trouve de la même façon, par votre choix, par le CRC32 de
  son nom ou par celui de son readme. Il donne en revanche la taille du fichier à partir duquel il a été fait, au moins,
  et souvent son nom. Une ROM plus petite que ce fichier n'est jamais son origine, et la fenêtre **Patchs** propose la
  ROM de ce nom, puis les ROMs d'environ cette taille (voir [Choisir la ROM du patch](#choisir-la-rom-du-patch)).
* Un **PPF** qui contient un extrait de sa ROM s'applique à la ROM de la source qui a cet extrait, quel que soit son nom
  (voir [Extrait des PPF](#extrait-des-ppf)). Sans extrait, sa ROM se trouve comme celle d'un IPS ; si rien ne la
  désigne, RomSieve essaie le patch sur vos ROMs et vous propose celle avec laquelle il s'accorde (voir [PPF sans
  extrait](#ppf-sans-extrait)).
* Une ROM avec un **en-tête copieur** (iNES pour la NES, en-tête de 512 octets pour la Super Nintendo, en-tête Lynx) est
  cherchée sous ses deux formes, avec et sans en-tête. Un patch fait pour l'une ou pour l'autre trouve sa ROM. Le patch
  s'applique à la forme qu'il attend ; l'en-tête du résultat est décrit dans [NES, Lynx et Super
  Nintendo](#nes-lynx-et-super-nintendo).
* Si plusieurs fichiers de la source ont le même CRC32, le patch s'applique à celui que le tri écrit, sinon au premier
  dans l'ordre des chemins.
* Plusieurs patchs pour une même ROM donnent chacun leur version patchée.
* Une **piste** d'un jeu sur disque est une ROM comme une autre : le patch la trouve de la même façon, et la version
  patchée est le jeu entier (voir [Jeux en plusieurs fichiers](#jeux-en-plusieurs-fichiers)).

### Extrait des PPF

Un PPF 2.0, et environ la moitié des PPF 3.0, contiennent un **extrait** de la ROM pour laquelle ils ont été faits : 1
Ko, à l'endroit où l'image d'un disque donne son nom. RomSieve lit le même endroit dans chaque ROM identifiée, sans rien
extraire des archives, et compare.

* **Une seule ROM** a l'extrait : le patch s'y applique, même si son nom ou son readme dit autre chose. Le patch la
  vérifie encore à l'application, et on ne lui choisit pas d'autre ROM.
* **Plusieurs ROMs** l'ont (deux révisions du même disque, par exemple) : le CRC32 de son nom, ou celui de son readme,
  dit laquelle. Sans lui, le patch n'est pas appliqué, et ces ROMs sont proposées dans la fenêtre **Patchs** :
  choisissez-en une.
* **Aucune ROM** ne l'a : le patch a été fait pour un autre jeu, un autre disque ou une autre version. Il n'est pas
  appliqué, et seule une ROM qui a l'extrait conviendrait.
* Un PPF 2.0 enregistre aussi la **taille** de sa ROM : un PPF fait à partir d'une image du disque entier en un seul
  `.bin` ne s'applique pas à la première piste seule, et la raison le dit.

### PPF sans extrait

Un PPF sans extrait, sans choix de votre part ni CRC32 dans son nom ou son readme, est **essayé** sur les ROMs
identifiées. L'essai se fait en mémoire, pendant la simulation ou le tri : rien n'est écrit, et le patch n'est pas
appliqué. La ROM avec laquelle il s'accorde est proposée en premier dans la fenêtre **Patchs**, même si le patch ne
porte pas le nom du jeu : `TK3MarshallLaw.ppf` mène ainsi à *Tekken 3*. Il vous reste à la confirmer.

L'image d'un CD est découpée en **secteurs**, de petits blocs qui portent chacun une somme de contrôle de leur contenu.
Beaucoup de patchs ne changent que quelques octets d'un secteur, et mettent sa somme à jour. RomSieve pose ces octets
sur le secteur de votre disque et recalcule la somme :

* **elle est juste dans tous les secteurs vérifiés** : le reste de ces secteurs est bien celui du disque pour lequel le
  patch a été fait. Le disque est proposé en premier (« Le patch s'accorde avec ce disque : 14 secteurs vérifiés ») ;
* **elle est fausse dans l'un d'eux** : c'est un autre disque, ou une autre version du jeu. Il n'est plus proposé
  d'après son nom ni d'après la description du patch. Il le reste si le readme le cite, et la recherche permet toujours
  de le choisir.

Quand le patch enregistre les octets d'origine qu'il remplace, RomSieve les cherche plutôt dans la ROM, celle d'une
cartouche comprise (« Cette ROM contient les octets d'origine que le patch enregistre »). Une ROM qui ne les a pas n'est
pas proposée : le patch refuserait de s'y appliquer.

L'essai est un indice très fort, pas une preuve :

* il ne porte que sur les secteurs que le patch modifie. Deux versions d'un même jeu peuvent les avoir en commun : elles
  sont alors proposées toutes les deux, et le readme ou la page du patch dit en général laquelle choisir. C'est pourquoi
  RomSieve n'applique jamais de lui-même un patch à une ROM trouvée ainsi ;
* il ne dit rien d'un patch qui ne met pas à jour les sommes des secteurs, ou dont les secteurs ne laissent pas de quoi
  juger. C'est le cas de secteurs réécrits en entier, ou ceux du début du disque, que les jeux d'une même console ont en
  commun. Les ROMs sont alors proposées d'après les noms, comme pour un IPS.

Les ROMs rangées dans des archives sont essayées aussi, celles que désignent les noms d'abord, mais il faut les
décompresser : RomSieve s'arrête à 8 Go de données par simulation, et le journal dit alors combien de ROMs n'ont pas été
essayées. Une fois sorties de leurs archives, elles le seront toutes. L'essai n'a plus lieu pour un patch dont vous avez
choisi la ROM.

### Readme des IPS

Un readme est un fichier texte `.txt` ou `.nfo` d'au plus 1 Mo, rangé à côté du patch : dans le même dossier du dossier
des patchs, ou dans la même archive, au même endroit. Un readme sur le disque n'accompagne jamais un patch rangé dans
une archive, ni l'inverse.

* Un readme qui porte le nom du patch (`Jeu (T-Fr).txt` pour `Jeu (T-Fr).ips`, sans tenir compte des majuscules) est le
  sien.
* Sinon, les readme d'un dossier ou d'une archive qui ne contient **qu'un seul patch** sont les siens.
* Dans un dossier de plusieurs patchs, un readme qui ne porte le nom d'aucun n'en accompagne aucun : il ne dit pas de
  quel patch il parle.

Pour le CRC32, RomSieve ne lit que les lignes où figure le mot **CRC**, et sur elles les CRC32 qui le suivent. Une ligne
du mot qui n'en donne aucun et finit par deux-points (`CRC32 de l'ISO :`) annonce une liste : les CRC32 des lignes qui
la suivent sont lus aussi (`Version US : B01D3440`), jusqu'à la première ligne qui n'en donne pas. Un readme donne
souvent aussi le CRC32 du résultat patché : il ne désigne aucune ROM de la source, et il est ignoré. Votre choix, puis
le nom du patch, l'emportent toujours sur son readme, et un UPS ou un BPS, qui enregistre lui-même sa ROM d'origine, ne
lit jamais le sien. Le readme d'un xdelta ou d'un PPF se lit de la même façon.

Un readme donne parfois le CRC32 d'une ROM **avec et sans son en-tête copieur**, sur deux lignes (par exemple
`File CRC32` et `ROM CRC32`). Un IPS ne dit pas laquelle des deux formes il attend : RomSieve ne l'applique pas. Le
readme dit en général pour quelle forme le patch a été fait : choisissez alors cette forme dans la fenêtre **Patchs**
(voir [Choisir la ROM du patch](#choisir-la-rom-du-patch)).

Le panneau de détail d'une version patchée nomme le readme qui a donné le CRC32.

Un readme nomme souvent aussi la ROM pour laquelle le patch a été fait, sous son nom No-Intro suivi de son extension.
Par exemple : `Make sure to use the "Super Mario Bros. 2 (USA).nes" ROM`, `Mega Man 2 (USA).nes - NOINTRO`, ou après
`Database match:`. Quand aucun CRC32 ne désigne une ROM de la source, RomSieve **propose** la ROM ainsi nommée dans la
fenêtre **Patchs** (« readme.txt cite le nom de cette ROM »), sans jamais l'appliquer seule. Un readme peut nommer une
autre révision, ou une ROM qu'il faut d'abord traduire. Le nom est comparé à ceux du DAT sans tenir compte des
majuscules, au nom de fichier comme au nom du jeu (un readme écrit `.nes` là où un DAT sans en-tête écrit `.unh`). Un
nom GoodTools (`(U) [!]`) ou approché ne désigne aucune ROM. Si la ROM nommée est dans le DAT mais pas dans la source,
la raison du patch la nomme.

## La version patchée

* **Nom** : celui de la ROM d'origine, suivi d'un libellé du patch entre crochets, avec l'extension de la ROM d'origine
  (voir [Choix du nom](#choix-du-nom)).
* **Dossier** : celui que la ROM d'origine aurait dans la destination, même quand le 1G1R l'écarte, ou celui que donne
  le champ **Versions patchées** de l'étape **Sortie** (voir [Un dossier Patchs](#un-dossier-patchs)).
* **Jeu** : la version patchée appartient au jeu de sa ROM d'origine. Elle reste en dehors du 1G1R, des multi-disques et
  des filtres : elle n'est jamais écartée à la place de son origine, ni ne l'écarte.
* **Conflits** : une collision avec un fichier déjà présent dans la destination suit le mode de conflit choisi (voir
  [Conflits](destination-and-transfers.md#conflits)). Si deux patchs donnent le même nom (le même patch en IPS et en
  BPS, par exemple), la seconde version patchée prend le suffixe `_01` quel que soit le mode : les deux sont écrites.

### NES, Lynx et Super Nintendo

Un patch fait pour le fichier entier d'une ROM à en-tête copieur donne un résultat qui en a un : il est écrit tel que le
patch le produit. Un patch fait pour les données sans l'en-tête donne des données seules :

* pour la **NES** (en-tête iNES, 16 octets) et la **Lynx** (en-tête Lynx, 64 octets), RomSieve écrit devant elles
  l'en-tête de la ROM d'origine, que la plupart des émulateurs de ces systèmes exigent. La version patchée commence
  comme sa ROM d'origine ;
* pour la **Super Nintendo**, la version patchée reste sans son en-tête copieur de 512 octets, dont les émulateurs se
  passent.

Quand un tel patch change la taille des données (un patch qui agrandit la ROM), l'en-tête est écrit tel quel, et peut ne
plus en donner la bonne taille : le journal le dit pour chaque version patchée concernée. Un patch fait pour le fichier
entier, qui peut mettre l'en-tête à jour lui-même, n'a pas ce défaut.

L'en-tête doit encore être celui de la ROM d'origine quand le patch est appliqué : un en-tête modifié depuis la
simulation passe la version patchée en **Erreur**, sans rien écrire.

**Ancien en-tête iNES 1.0.** Les ROMs NES actuelles ont un en-tête NES 2.0, qui donne des précisions dans ses derniers
octets. Les patchs plus anciens, et les CRC32 que donnent leurs readme et la page romhacking.net de chaque patch, ont
été faits avec l'en-tête iNES 1.0 d'alors, où ces octets étaient à zéro. Leur CRC32 n'est celui d'aucun fichier actuel,
ni d'aucune ROM du DAT. RomSieve cherche donc aussi chaque ROM NES sous cet ancien en-tête, recalculé d'après le sien
(les données restent les mêmes). Un patch fait pour lui s'applique alors à la ROM ainsi lue, et le résultat est écrit
tel que le patch le produit, avec l'en-tête qu'il porte. Le panneau de détail le dit (« sous un ancien en-tête iNES
1.0 »). Une ROM qui a déjà un en-tête iNES 1.0 n'a pas besoin de cette forme, et une ROM sans en-tête ne peut pas la
recevoir.

### Choix du nom

Le nom part toujours de celui de la ROM d'origine, tel que le DAT le donne. La région et la révision viennent du DAT,
jamais de l'auteur du patch, et chaque version patchée se range à côté de sa ROM d'origine. Le libellé entre crochets
est tiré du nom du patch :

| Patch | ROM d'origine | Version patchée |
|---|---|---|
| `Jeu (Japan) (T-En).bps` | `Jeu (Japan).sfc` | `Jeu (Japan) [T-En].sfc` |
| `Jeu (T-En v1.2).bps` | `Jeu (Japan).sfc` | `Jeu (Japan) [T-En v1.2].sfc` |
| `Jeu (T-En) [47E70E08].ips` | `Jeu (Japan).sfc` | `Jeu (Japan) [T-En].sfc` |
| `SMB3_eng_v1.2.ups` | `Super Mario Bros. 3 (Japan).nes` | `Super Mario Bros. 3 (Japan) [SMB3_eng_v1.2].nes` |
| `Alpha (1990)(Ocean)[h Hack].bps` | `Alpha (1990)(Ocean).adf` | `Alpha (1990)(Ocean)[h Hack].adf` |

* Ce qui répète la ROM d'origine est retiré : son nom entier ou son titre, quand le nom du patch commence par eux, et
  son CRC32, avec ses crochets ou ses parenthèses. Les parenthèses et crochets qui restent disparaissent.
* Les crochets marquent un dump modifié, comme chez TOSEC (`[h]`, `[tr]`) : les parenthèses décrivent, chez No-Intro et
  Redump, une version officielle. Pour une ROM TOSEC, le libellé suit le nom sans espace, comme un drapeau TOSEC.
* Un nom de patch **générique** cède la place à un autre nom. Sont génériques : `patch`, `patches`, `patched`, `hack`,
  `fix`, `translation`, `rom`, `game`, `english`, `eng`, `update`, le nom d'un format comme `ips` ou `xdelta`, ou une
  version seule comme `v1.1`. L'autre nom est, dans cet ordre :
  1. le nom de l'archive qui contient le patch, ou de son dossier dans cette archive ;
  2. le nom de son dossier dans le dossier des patchs, si ce dossier ne contient pas d'autre patch. Un dossier de
     plusieurs patchs les range, par système ou par genre, et ne dit rien de chacun.

  Ainsi, `Traduction CT/patch.ips` donne `Chrono Trigger (Japan) [Traduction CT].sfc`. Sans meilleur libellé, le nom
  générique est gardé.
* Un patch qui ne donne aucun libellé (nommé comme sa ROM d'origine, comme le demandent les émulateurs qui appliquent un
  patch au lancement) prend le libellé `patched` : `Jeu (Japan) [patched].sfc`. La version patchée ne porte jamais le
  nom de sa ROM d'origine.

### Jeux en plusieurs fichiers

Un jeu sur disque est souvent fait de plusieurs fichiers : un descripteur (`.cue`, `.gdi`, `.ccd`) et une ou plusieurs
pistes. Un patch ne modifie qu'une piste, presque toujours celle des données. La version patchée est alors le **jeu
entier**, prêt à être lancé :

* la piste visée est **patchée** ;
* les autres sont **copiées** telles quelles, une seconde fois à côté de celles du jeu d'origine : comptez la place d'un
  deuxième exemplaire du jeu, ou cochez **N'écrire que les versions patchées** ;
* le descripteur est **réécrit** avec les noms des nouveaux fichiers.

Le libellé du patch suit le nom du jeu, avant le numéro de la piste :

```
Jeu (USA) [T-Fr].cue
Jeu (USA) [T-Fr] (Track 1).bin   (patchée)
Jeu (USA) [T-Fr] (Track 2).bin   (copiée)
```

**Plusieurs patchs pour un jeu.** Les patchs rangés dans un même dossier ou dans une même archive, et qui visent des
pistes différentes d'un même jeu, forment **une seule version**. C'est le cas d'un hack qui remplace les musiques, avec
un patch par piste. Elle prend le libellé de leur archive ou de leur dossier. Deux patchs pour une même piste, ou des
patchs rangés à des endroits différents, donnent chacun leur version.

**Taille d'une piste.** Un patch peut changer la taille d'une piste quand le descripteur donne un fichier par piste,
comme les `.cue` de Redump. Il est refusé quand les pistes suivantes s'en trouveraient déplacées : dans un `.ccd`, dans
un `.gdi` (sauf pour la dernière piste) et dans un `.cue` dont un seul fichier contient plusieurs pistes. De même, un
IPS ou un PPF qui écrit au-delà de la fin d'une piste que d'autres suivent a été fait pour une image du disque en un
seul fichier : il est refusé.

**Plusieurs disques.** Chaque disque d'un jeu est patché séparément, et sa version patchée n'entre pas dans la playlist
`.m3u` du jeu : lancez-la par son propre descripteur.

Le jeu entier réussit ou échoue ensemble, comme tout jeu en plusieurs fichiers. Les pistes patchées sont écrites
d'abord : un patch refusé à l'écriture ne laisse donc rien du jeu patché. Si c'est un autre fichier qui échoue ensuite,
la version patchée passe en **Erreur** (*Jeu incomplet dans la destination*), et **Annuler le dernier tri** en supprime
les fichiers.

### N'écrire que les versions patchées

Cochez **N'écrire que les versions patchées**, dans l'étape **Sortie**, sous le champ **Versions patchées** (cadre
*Arborescence*), pour qu'un jeu qui a une version patchée ne soit écrit que sous cette forme. Avec le 1G1R, la ROM
retenue pour ce jeu n'est pas écrite, même si le patch a été fait pour une autre version du jeu. Par exemple, un patch
fait pour `Jeu (World) (Collection).md`, que le 1G1R écarte au profit de `Jeu (World).md`, donne la seule version
patchée, et `Jeu (World).md` n'est pas écrite. Sans le 1G1R, chaque ROM retenue est un choix à part, et seule la ROM
d'origine du patch est remplacée. Le tableau montre une ROM remplacée **Exclu**, avec la raison *Remplacée par une
version patchée* ; une ROM que le 1G1R écartait déjà garde sa raison. Option décochée, la ROM retenue et la version
patchée sont toutes deux écrites. L'option est grisée sans dossier des patchs, ou quand **Appliquer les patchs** est
décoché.

## Un dossier Patchs

Par défaut, une version patchée va dans le dossier de sa ROM d'origine. Le champ **Versions patchées** de l'étape
**Sortie**, dans le cadre *Arborescence*, sous le **Modèle**, la range ailleurs, pour deux usages :

* **garder un set propre** : un gestionnaire de DAT qui vérifie le dossier d'un DAT n'y trouve aucun fichier inconnu,
  puisque les versions patchées sont rangées hors de ce dossier ;
* **présenter les versions patchées à part** dans un frontend, dans un dossier à elles ou dans un sous-dossier de chaque
  jeu.

Le champ est un modèle de dossiers, comme le **Modèle** (voir [Variables](destination-and-transfers.md#variables)), mais
il part de la **racine de la destination**, même avec **Tout à la racine** : les dossiers d'un lot de DAT ne s'y
ajoutent pas d'eux-mêmes. Ses variables prennent les valeurs de la ROM d'origine (`{title}`, `{dat}`, `{publisher}`…),
même quand le 1G1R l'écarte, et deux variables n'existent que pour lui :

| Variable | Contenu |
|---|---|
| `{origin_folder}` | Le dossier entier où va la ROM d'origine : le dossier de son DAT dans un lot (sous les dossiers de son chemin s'ils sont reproduits), puis les dossiers du modèle ; aucun avec **Tout à la racine** |
| `{dat_folder}` | Le dossier du DAT de la ROM d'origine dans un lot, sous les dossiers de son chemin s'ils sont reproduits ; aucun pour un DAT seul, ou sans **Un dossier par DAT** |

Chacune forme un dossier à elle seule, entre deux `/` : `{origin_folder}/Patchs` est permis, `{origin_folder}-patchs` ne
l'est pas. Vide, le champ (*À côté de la ROM d'origine*) donne le même dossier que `{origin_folder}`.

Exemples avec `Chrono Trigger (Japan).sfc`, le modèle `{title}` et un patch `(T-En)` :

| Versions patchées | DAT seul | Lot, un dossier par DAT | Lot, arborescence des DAT reproduite (`No-Intro/`) |
|---|---|---|---|
| *(vide)* | `Chrono Trigger/` | `Nintendo - SNES/Chrono Trigger/` | `No-Intro/Nintendo - SNES/Chrono Trigger/` |
| `Patchs/{title}` | `Patchs/Chrono Trigger/` | `Patchs/Chrono Trigger/` (tous les DAT ensemble) | `Patchs/Chrono Trigger/` |
| `Patchs/{dat}/{title}` | `Patchs/Nintendo - SNES/Chrono Trigger/` | `Patchs/Nintendo - SNES/Chrono Trigger/` | `Patchs/Nintendo - SNES/Chrono Trigger/` |
| `{dat_folder}/Patchs` | `Patchs/` | `Nintendo - SNES/Patchs/` | `No-Intro/Nintendo - SNES/Patchs/` |
| `{origin_folder}/Patchs` | `Chrono Trigger/Patchs/` | `Nintendo - SNES/Chrono Trigger/Patchs/` | `No-Intro/Nintendo - SNES/Chrono Trigger/Patchs/` |

Le fichier y garde son nom, `Chrono Trigger (Japan) [T-En].sfc` (une archive `.zip` en mode ZIP). Le dossier
`_unmatched` des fichiers non conformes reste à la racine : une version patchée n'y va jamais, puisque sa ROM d'origine
est identifiée.

* **Insérer une variable** insère une variable au curseur du champ : celles du modèle, puis **Dossier de la ROM
  d'origine** (`{origin_folder}`) et **Dossier du DAT** (`{dat_folder}`, grisé hors d'un lot avec **Un dossier par
  DAT**).
* **Préréglages** : **À côté de la ROM d'origine** (champ vide), **Sous-dossier de la ROM d'origine**
  (`{origin_folder}/Patchs`) et **Dossier à la racine** (`Patchs/{dat}/{title}`), qui laisse le dossier de chaque DAT
  sans fichier inconnu.
* Le champ et ses menus sont **grisés sans dossier des patchs**, ou quand **Appliquer les patchs** est décoché, puisque
  rien de patché ne serait écrit ; le champ garde sa valeur, enregistrée dans les réglages et les profils.
* Quand les patchs sont appliqués, l'[aperçu en direct](destination-and-transfers.md) montre, à la place de son
  troisième exemple, où irait la version patchée du premier : *Version patchée : …*.

Rien n'est écrit hors de la destination. Un dossier qui en sortirait, ou qui écrirait dans les dossiers que RomSieve
garde pour lui, est **refusé** :

* chemin qui commence par `/` ou `\`, lecteur (`C:`), dossier `..` ;
* caractère interdit dans un nom (`< > : " | ? *`) ;
* `_purged` ou `.romsieve` comme premier dossier ;
* `{origin_folder}` ou `{dat_folder}` qui ne forme pas un dossier à lui seul.

L'aperçu dit pourquoi, une ligne le signale sous l'étape **Sortie** (*Patchées : dossier refusé*), et la simulation
comme le tri sont refusés avant d'écrire quoi que ce soit. Une variable inconnue, une accolade sans paire ou un dossier
`_unmatched` ne sont qu'un avertissement de l'aperçu, comme pour le modèle.

Changer le dossier des versions patchées rend la dernière simulation périmée ; la suivante marque *Modifiés* les seules
lignes des versions patchées. **Annuler le dernier tri** les supprime, ainsi que les dossiers vidés.

## Modes de transfert

| Mode | Version patchée |
|---|---|
| **Copier** | Un fichier, écrit à côté de la ROM d'origine ou dans son [dossier](#un-dossier-patchs) |
| **Déplacer** | Un fichier, écrit **avant** que la ROM d'origine ne quitte la source. Avec *N'écrire que les versions patchées*, la ROM remplacée reste dans la source. |
| **Hard link**, **Symlink** | Une **copie** : un lien ne peut pas porter un contenu modifié. Le journal le dit. |
| **ZIP** | Une archive à elle, au format TorrentZip, comme celle de tout autre jeu, rangée dans le même dossier ; pour un jeu en plusieurs fichiers, une seule archive, avec le descripteur et toutes les pistes |

Une ROM d'origine rangée dans une archive est extraite à côté de la cible le temps d'appliquer le patch, puis supprimée.
L'archive n'est jamais modifiée.

L'écriture suit les mêmes règles de sûreté que toute autre (voir [Sécurité, purge et annulation](safety-and-undo.md)) :
le fichier n'apparaît sous son nom qu'une fois complet, et un tri arrêté ou en échec ne laisse aucun fichier tronqué. Le
CRC32 de la ROM d'origine est vérifié pendant l'application : une ROM modifiée depuis son identification est refusée,
même pour un IPS. Pour un UPS ou un BPS, le CRC32 du résultat l'est aussi : un résultat faux passe la version patchée en
**Erreur**, sans rien laisser dans la destination. Pour un xdelta, l'Adler-32 de chaque partie du résultat est vérifié
au fil de l'écriture. Un xdelta appliqué à une autre ROM que la sienne passe la version patchée en **Erreur**, sans rien
laisser dans la destination. Sa raison le dit : *Le résultat ne correspond pas au patch à partir de l'octet … : la ROM
d'origine n'est sans doute pas celle du patch*. Pour un PPF, l'extrait qu'il contient et les octets d'origine qu'il
remplace, quand il les enregistre, sont comparés à la ROM avant toute écriture. Avec **Vérifier les fichiers copiés**,
la version patchée est relue après son écriture.

## Patchs non appliqués

Un patch qui ne donne aucune version patchée a sa ligne dans le journal, avec sa raison :

| Raison | Ce qu'il faut faire |
|---|---|
| La ROM d'origine, *nom*, manque dans la source (ou : un readme désigne la ROM d'origine, *nom*, …) | Le DAT connaît cette ROM, mais la source ne l'a pas : ajoutez-la à la source. Dans un lot, le DAT de la ROM suit son nom |
| Un readme cite la ROM d'origine, *nom*, qui manque dans la source | Le readme ne donne aucun CRC32 connu, mais nomme une ROM du DAT : ajoutez-la à la source, ou vérifiez dans le readme la révision attendue |
| Aucune ROM du DAT n'a ce CRC32 : le patch a été fait pour un autre dump ou pour un hack | Cherchez la ROM que demande le readme du patch ; pour un IPS, un xdelta ou un PPF, choisissez-lui une ROM dans la fenêtre **Patchs** |
| Aucune ROM du DAT n'a ce CRC32 : … ou pour une autre forme de la ROM que celle que décrit le DAT (avec un autre en-tête copieur, ou sans) | Pour la NES, la Lynx ou la Super Nintendo, le patch a pu être fait pour la ROM avec un en-tête (ou un autre en-tête) quand le DAT la décrit sans, ou l'inverse : un DAT de l'autre forme la nommera. Pour un IPS, un xdelta ou un PPF, choisissez sa ROM et sa **Forme** dans la fenêtre **Patchs** |
| Le patch ne désigne pas lui-même sa ROM, et ni son nom ni un texte qui l'accompagne ne donnent le CRC32 de la ROM d'origine | Un IPS, un xdelta ou un PPF sans extrait : choisissez sa ROM dans la fenêtre **Patchs** (voir [Choisir la ROM du patch](#choisir-la-rom-du-patch)) |
| Le patch semble fait pour *nom* : confirmez cette ROM dans la fenêtre Patchs | Un PPF sans extrait, essayé sur vos ROMs, s'accorde avec celle-ci et aucune autre : ouvrez la fenêtre **Patchs** et cliquez sur **Appliquer à cette ROM** (voir [PPF sans extrait](#ppf-sans-extrait)) |
| Patch illisible | Le fichier est tronqué, abîmé, ou n'est pas un patch |
| Format de patch non pris en charge : *format* | RomSieve ne sait pas appliquer ce format (APS, RUP…) : appliquez le patch avec un autre outil, ou écartez-le pour ne plus le voir |
| Le nom du patch donne les CRC32 de plusieurs ROMs de la source | Choisissez la bonne ROM dans la fenêtre **Patchs** |
| Un readme donne les CRC32 de plusieurs ROMs de la source | Choisissez la bonne ROM dans la fenêtre **Patchs** |
| Un readme donne le CRC32 d'une ROM avec et sans son en-tête copieur | Choisissez dans la fenêtre **Patchs** la forme pour laquelle il a été fait |
| La ROM que vous avez choisie pour ce patch n'est pas identifiée dans la source | Elle a quitté la source, ou le DAT ne l'identifie plus : choisissez-en une autre, ou revenez au choix automatique |
| Le patch écrit au-delà de la fin de la piste *nom*, que d'autres suivent | Un IPS ou un PPF fait pour une image du disque entier en un seul fichier : appliquez-le à cette image avec un autre outil, ou écartez-le (voir [Jeux en plusieurs fichiers](#jeux-en-plusieurs-fichiers)) |
| Le patch change la taille de *nom*, et *descripteur* donne la position des pistes | Les pistes suivantes ne seraient plus à leur place : ce patch demande un `.cue` d'un fichier par piste, comme ceux de Redump |
| La ROM n'a pas la taille que le patch attend | Ce n'est pas la ROM pour laquelle le patch a été fait |
| La ROM de CRC32 *crc* est plus petite que le fichier pour lequel le patch a été fait | Un xdelta lit son fichier d'origine jusqu'à une certaine taille : cette ROM n'est pas son origine |
| Le patch a été fait à partir d'un descripteur, *nom*, et non d'une piste : aucune ROM n'est son origine | Un xdelta fait à partir du `.cue` d'une image disque : appliquez-le avec un autre outil, à l'image entière, ou écartez-le |
| Aucune ROM identifiée dans la source n'a l'extrait que le patch contient de la sienne | Un PPF fait pour un autre jeu, un autre disque ou une autre version : cherchez la ROM pour laquelle il a été fait, ou écartez-le |
| Plusieurs ROMs de la source ont l'extrait que le patch contient de la sienne | Choisissez la bonne ROM dans la fenêtre **Patchs** : le readme dit en général la version |
| La ROM que vous avez choisie pour ce patch n'a pas l'extrait que le patch contient de la sienne | Ce n'est pas la ROM pour laquelle le patch a été fait : choisissez l'une de celles qui sont proposées, ou revenez au choix automatique |

Un patch que vous avez écarté n'y figure pas : le journal le dit à part (*Patch écarté à votre demande*). Pour faire
taire un patch que rien ne répare, écartez-le (voir [Ne pas appliquer un patch](#ne-pas-appliquer-un-patch)).

Sans DAT, les patchs ne sont pas lus : le journal le dit.

## La liste des patchs

La fenêtre **Patchs** montre tous les patchs de la dernière simulation, et c'est là que vous dites à RomSieve ce qu'il
doit en faire. Elle s'ouvre après une simulation :

* par **Gérer les patchs…**, dans le cadre **Patchs** de l'étape **Collection** ;
* par « *n* patchs non appliqués » dans le bandeau des résultats, ou par **Voir les patchs** quand aucun patch n'est
  resté non appliqué ;
* par le menu contextuel d'une version patchée du tableau, qui sélectionne son patch.

![La fenêtre Patchs](../images/fr/patches_window.png)

À gauche, les patchs sont groupés par état :

* **ROM proposée** (●) : les IPS, les xdelta et les PPF qui ne s'appliquent à aucune ROM, mais pour lesquels la
  simulation propose une ROM ; chacun la nomme sous son nom (« → *ROM* (proposée) ») ;
* **Sans ROM proposée** (●) : les autres IPS, xdelta et PPF qui ne s'appliquent à aucune ROM, et auxquels vous pouvez en
  choisir une ;
* **Appliqués** (✓) : chacun suivi de sa ROM (« → *ROM* »), avec « (readme) » ou « (votre choix) » quand c'est son
  readme ou vous qui la désignez ;
* **Choix automatique** (↺) : les patchs dont vous venez d'oublier le choix ; la prochaine simulation dira ce qu'ils
  font ;
* **Écartés** (–) : les patchs que vous avez écartés ;
* **Non réparables** (✗) : un UPS ou un BPS dont la ROM manque, un PPF dont aucune ROM n'a l'extrait, un patch
  illisible, d'un format non pris en charge ou fait à partir d'un descripteur, etc. Le détail en donne la raison.

La **recherche** au-dessus de la liste garde les patchs dont le nom ou le dossier contient tous les mots, dans n'importe
quel ordre (`-mot` écarte) : `FF3 extra` ne montre que les patchs du dossier `Extra & Visual Patches` de FF3. Les
groupes, leurs comptes et **Voir les suggestions** ne gardent que les patchs trouvés. La croix efface la recherche.

À droite, le détail du patch sélectionné donne la description d'un PPF et dit en clair où il en est. Pour un patch
appliqué, il dit ce qui désigne sa ROM et le nom de sa version patchée. Il donne ensuite ses actions : **Appliquer à
cette ROM** et **Ne pas appliquer ce patch**. Quand vous avez fait un choix pour le patch, sa ligne d'état se termine
par un lien qui l'oublie (voir [Ne pas appliquer un patch](#ne-pas-appliquer-un-patch)). En dessous, une ligne dit votre
dernier changement (« ROM choisie : … », « Patch écarté », « Fichier renommé en … ») et propose **Défaire** (voir [Vos
choix](#vos-choix)).

Le pied compte les patchs modifiés. **Relancer la simulation** relance la simulation, qui suit vos choix : la fenêtre
reste ouverte et montre ses résultats, sur le même patch. Si vous fermez la fenêtre avec des choix que la simulation n'a
pas encore vus, elle est relancée : le tableau montre toujours ce que donnent vos choix.

## Choisir la ROM du patch

Un UPS, un BPS ou un PPF dont une seule ROM a l'extrait désigne lui-même sa ROM et la vérifie : on ne lui en choisit pas
d'autre. Pour un IPS, un xdelta ou un autre PPF, le détail demande **Pour quelle ROM est ce patch ?** :

* **ROMs proposées** : les ROMs identifiées dont le nom ou le titre commence le nom du patch, ou celui de son archive,
  ou celui de son dossier quand ce dossier ne contient que lui (`Traduction CT/patch.ips`). Les noms génériques
  (`patch`, `fix`, `v1.1`…) ne comptent pas. La ROM entière passe avant le titre seul, puis la ROM que le tri écrit.
  Pour un patch dont le nom ou le readme désigne plusieurs ROMs, ce sont ces ROMs ; pour un patch appliqué, la ROM à
  laquelle il l'est. Sous chaque ROM, son dossier dans la source distingue deux fichiers du même nom. Une ligne dit
  pourquoi elle est proposée (« Le nom de son archive commence par le titre de cette ROM », « readme.txt désigne cette
  ROM », « readme.txt cite le nom de cette ROM »…). Les ROMs que nomme le readme passent avant celles du nom du patch. À
  droite, son CRC32 (dans le DAT) et son statut dans la simulation (**Retenu**, **Exclu**, **Doublon**, comme dans le
  tableau), avec sa raison en infobulle. Une ROM que le 1G1R ou un filtre écarte est proposée elle aussi, puisqu'une
  traduction est souvent faite pour elle. La première est choisie, mais jamais appliquée sans votre clic.
* Une **traduction** n'est pas faite pour une ROM déjà dans sa langue : quand le nom du patch porte une étiquette de
  traduction (`[tr fr]` chez TOSEC, `(T-En)`, `[T+Eng]`), RomSieve en tient compte. Les ROMs déjà dans cette langue
  (d'après leurs langues, sinon leur pays) passent après les autres, et le disent. Un patch `Jeu (T-En).ips` propose
  ainsi `Jeu (Japan)` avant `Jeu (USA)`.
* Pour un **xdelta**, la ROM qui porte le nom du fichier à partir duquel il a été fait vient en premier (« Le patch a
  été fait à partir d'un fichier de ce nom »). Viennent ensuite les ROMs de la taille de ce fichier, ou d'un peu plus,
  la plus proche en premier (« Le patch a été fait à partir d'un fichier de cette taille », « … d'une taille proche ») :
  * « un peu plus » va jusqu'à 1 %, 64 Ko au moins : la fin d'une image disque que le patch ne lit pas ;
  * elles ne sont proposées que quand elles sont 5 au plus : une taille que tant de ROMs partagent n'en désigne aucune ;
  * une ROM plus petite que ce fichier n'est jamais proposée, ni appliquée.
* Pour un **PPF** dont plusieurs ROMs ont l'extrait, ces ROMs seulement (« Cette ROM a l'extrait que le patch contient
  de la sienne »), celles que son nom désigne en premier. Pour un PPF sans extrait, les ROMs avec lesquelles il
  s'accorde une fois essayé viennent en tête, avant celles du readme et des noms (voir [PPF sans
  extrait](#ppf-sans-extrait)). Sa description compte comme un nom, après ceux du patch, de son archive et de son
  dossier (« La description du patch commence par le titre de cette ROM »).
* Pour un **jeu sur disque**, c'est une piste qui est proposée : celle que nomme le patch
  (`Jeu (USA) (Track 02).xdelta`), sinon la plus grande piste de données, pour laquelle presque tous les patchs sont
  faits. La recherche donne toutes les pistes, jamais le descripteur.
* Pour un **jeu en plusieurs disques**, le numéro de disque que donne le nom du patch, de son dossier ou de son archive
  (`Disc 2`, `CD2`) met ce disque en premier parmi ceux du même jeu.
* La **recherche**, au-dessus, cherche par nom ou par CRC32 (au moins 6 chiffres hexadécimaux, avec ou sans `0x`) parmi
  toutes les ROMs identifiées par la simulation, quand aucune ROM proposée n'est la bonne. Il le faut quand un titre
  traduit (`Super Mario Frères.ips` pour `Super Mario Bros.`) ou abrégé n'en propose aucune. Tous les mots, dans
  n'importe quel ordre. Chaque résultat (**Autres ROMs**) donne à droite son CRC32 et son statut, avec son chemin
  complet en infobulle. Une ROM trouvée (clic, ou Entrée pour la première) rejoint les ROMs proposées et devient le
  choix. Ctrl+F mène à la recherche.
* **Forme** n'apparaît que pour une ROM à en-tête copieur (NES, Super Nintendo, Lynx). Elle donne le CRC32 avec ou sans
  l'en-tête et, pour une ROM NES à en-tête NES 2.0, le CRC32 sous un ancien en-tête iNES 1.0 (voir [NES, Lynx et Super
  Nintendo](#nes-lynx-et-super-nintendo)). Le fichier entier vient en premier. Un IPS, un xdelta ou un PPF ne dit pas
  pour laquelle il a été fait : son readme le dit en général. Les patchs NES sont presque toujours faits pour le fichier
  entier, en-tête compris : une ROM NES identifiée sans son en-tête est proposée sous sa forme entière. Une ROM d'un set
  sans en-tête n'a qu'une forme : un IPS fait pour le fichier entier s'y appliquerait décalé de 16 octets, sans que rien
  ne le signale. Gardez pour ces patchs une ROM avec son en-tête.

**Appliquer à cette ROM** enregistre votre choix : la prochaine simulation applique le patch à cette ROM, quoi que
disent son nom et son readme. Le fichier du patch n'est pas modifié, et un patch rangé dans une archive se choisit comme
les autres. Tant que la ROM actuelle d'un patch appliqué est choisie, le bouton est grisé. La touche Entrée n'enregistre
jamais rien.

Si une version patchée ne fonctionne pas, parce que le patch a été fait pour une autre ROM, choisissez-lui la bonne de
la même façon : votre choix l'emporte sur le CRC32 de son nom et sur son readme.

**Voir les suggestions (*n*)…**, sur le titre du groupe **ROM proposée**, n'applique rien. Il montre pour chaque patch
la ROM choisie, puis le dossier du patch et la raison de la proposition (« Le nom du patch commence par le titre de
cette ROM »…), de quoi juger chaque suggestion. Rien n'y est coché d'avance. Cochez ceux à appliquer (ou **Tout
cocher**), puis **Appliquer (*n*)** ; **Retour** revient au détail sans rien enregistrer.

## Ne pas appliquer un patch

**Ne pas appliquer ce patch** écarte le patch sélectionné, quel que soit son format : la prochaine simulation ne
l'applique pas, et ne le compte plus parmi les patchs non appliqués. C'est aussi la façon de faire taire un patch qui ne
s'applique à rien et que vous voulez garder dans le dossier. Le menu contextuel d'une version patchée du tableau propose
la même action, qui relance aussitôt la simulation.

Pour écarter d'un coup les patchs qui ne s'appliqueront jamais (ceux qui s'appliquent à une ROM déjà patchée, par
exemple), cherchez-les, puis cliquez sur **Ne pas appliquer les patchs affichés (*n*)…**, sous la recherche. Le bouton
est grisé sans recherche, qui montrerait tous les patchs. Il montre la liste des patchs trouvés, tous cochés, avec leur
dossier : décochez ceux à garder, puis **Ne pas appliquer (*n*)** ; **Retour** n'enregistre rien. Chaque patch écarté
peut ensuite être repris.

**Revenir au choix automatique**, au bout de la ligne d'état d'un patch pour lequel vous avez choisi une ROM, oublie
votre choix : la prochaine simulation l'applique de nouveau d'après ce qu'il enregistre, son nom ou son readme. Pour un
patch écarté, le lien s'appelle **Reprendre ce patch** et fait de même ; **Ne pas appliquer ce patch** n'est alors plus
affiché.

La version patchée qu'un tri a déjà écrite dans une destination reste en place : **Annuler le dernier tri** la supprime,
si ce tri est le dernier.

## Vos choix

* RomSieve garde vos choix dans le fichier `patch_links.json`, à côté de ses réglages (voir [l'emplacement des fichiers
  de RomSieve](installation.md#emplacement-des-fichiers-de-romsieve)). Ils valent pour tous les profils.
* Un patch y est reconnu par son contenu, pas par son nom : votre choix le suit s'il est renommé, déplacé, ou rangé dans
  une archive.
* **Plusieurs patchs au contenu identique** sont reconnus aussi par leur nom. Un hack livré avec le même fichier pour
  chaque disque (`Hack - Disc 1.ppf`, `Hack - Disc 2.ppf`) s'applique ainsi à chacun des disques, et écarter l'un
  n'écarte pas les autres. Deux copies de même nom ont le même choix. Un tel patch renommé hors de RomSieve peut perdre
  son choix : vérifiez-le après la simulation suivante. Un choix enregistré par une version plus ancienne reste au patch
  dont il porte le nom ; choisissez la ROM des autres.
* Aucun choix ne modifie de fichier. **Défaire**, au bout de la ligne qui dit votre dernier changement pour le patch
  sélectionné, le défait : le patch reprend son choix ou son nom d'avant, qui n'est pas forcément le choix automatique.
  Chaque changement se défait à son tour (Ctrl+Z, hors d'un champ de texte), jusqu'à la prochaine simulation ; ensuite,
  **Revenir au choix automatique** oublie un choix. Les choix ne sont pas inscrits au journal des tris, et **Annuler le
  dernier tri** ne les défait pas.
* Un fichier `patch_links.json` illisible n'est jamais perdu : RomSieve en garde une copie à côté
  (`patch_links.unreadable-<date>-<heure>.json`), le dit dans le journal, et repart sans choix.
* **Pour d'autres outils**, le bloc **Fichier du patch** renomme le patch, tout de suite. **Ajouter le CRC32 au nom du
  fichier** renomme un IPS appliqué à une ROM que son nom ne donne pas encore. Le CRC32 de la ROM, sous la forme à
  laquelle le patch s'applique (l'infobulle du bouton le donne), s'ajoute avant l'extension (`Jeu (T-Fr).ips` devient
  `Jeu (T-Fr) [47e70e08].ips`), ou remplace celui que le nom donnait. RomSieve n'en a pas besoin, mais les outils qui
  appliquent un IPS d'après son nom l'appliqueront aussi. Un patch rangé dans une archive n'est jamais renommé, et rien
  n'est écrasé : un nom déjà pris laisse le patch tel quel, et le détail le dit. **Défaire** lui rend son ancien nom. Le
  CRC32 ajouté n'apparaît pas dans le nom de la version patchée (voir [Choix du nom](#choix-du-nom)).
* **Retirer le CRC32 du nom du fichier** fait l'inverse, pour tout IPS du disque dont le nom donne un CRC32, écrit par
  RomSieve ou par un autre : `Jeu (T-Fr) [47e70e08].ips` redevient `Jeu (T-Fr).ips`. C'est ainsi qu'on revient sur un
  nom écrit avant une nouvelle simulation, quand **Défaire** ne le peut plus. RomSieve applique le patch comme avant :
  un patch que seul son nom appliquait reçoit d'abord votre choix pour la même ROM. Pour qu'il ne s'applique plus,
  écartez-le (voir [Ne pas appliquer un patch](#ne-pas-appliquer-un-patch)).

## Dans les résultats

* Le tableau marque chaque version patchée d'une pastille **Patchée**. Dans la vue groupée, elle suit la version retenue
  de son jeu. Le panneau de détail nomme le patch, son format et la ROM d'origine ; celui d'une ROM d'origine nomme ses
  versions patchées. Une version patchée ne peut pas être choisie comme gagnant 1G1R.
* Le bandeau compte les versions patchées dans la pastille **Patchées**, qui n'affiche qu'elles, et les patchs non
  appliqués dans « *n* patchs non appliqués ». L'infobulle de ce compteur donne leur liste avec leurs raisons, et un
  clic les ouvre dans la fenêtre **Patchs** (voir [La liste des patchs](#la-liste-des-patchs)). Sans patch non appliqué,
  **Voir les patchs** ouvre la fenêtre.
* Le menu contextuel d'une version patchée ouvre la fenêtre sur son patch : **Changer la ROM de ce patch…** pour un IPS,
  un xdelta ou un PPF, **Voir ce patch…** pour un patch qui désigne lui-même sa ROM. Il propose aussi **Ne pas appliquer
  ce patch**, qui écarte le patch et relance la simulation (voir [Ne pas appliquer un
  patch](#ne-pas-appliquer-un-patch)). Pour un jeu patché par plusieurs patchs, les entrées sont **Voir ses patchs…** et
  **Ne pas appliquer ces patchs**, et le panneau de détail donne une ligne par patch.
* Dans un [tri partiel](simulation-table.md#trier-une-partie-de-la-simulation), une version patchée suit la case de son
  jeu.
* Les [exports](exports.md) la décrivent : le rapport nomme son patch, et le DAT de votre collection l'écrit avec ses
  propres sommes de contrôle.

## Annulation

Chaque version patchée est inscrite au journal du tri : **Annuler le dernier tri** la supprime, sauf si elle a été
modifiée depuis le tri. Vos choix pour les patchs ne sont pas inscrits au journal : **Annuler le dernier tri** ne les
défait pas (voir [Vos choix](#vos-choix)).

## En ligne de commande

`--patches <dossier>` donne le dossier des patchs et les applique, même quand **Appliquer les patchs** est décoché dans
les réglages ; `--no-patches` n'en applique aucun, sans changer les réglages ; `--patch-only` n'écrit que les versions
patchées (voir [Ligne de commande](command-line.md)). Le dossier des versions patchées vient du fichier de réglages ou
du profil ; un dossier refusé arrête `run` comme `patches`, en code 3. Le bilan compte les versions patchées et les
patchs non appliqués.

`romsieve-cli patches` simule le tri et liste tous ses patchs : ceux qu'il n'applique pas, avec les ROMs proposées, ceux
qu'il applique et ce qui désigne leur ROM, et ceux que vous avez écartés. Les choix de la fenêtre s'y font aussi,
enregistrés avec `--yes` :

* `--link <patch> --rom <ROM>` applique un IPS, un xdelta ou un PPF à une ROM : son nom, ou le CRC32 de la forme pour
  laquelle le patch a été fait, obligatoire pour une ROM à en-tête copieur ;
* `--ignore <patch>` écarte un patch ;
* `--auto <patch>` oublie votre choix.

`--name-from-notes --yes` écrit le CRC32 dans le nom des IPS appliqués grâce à leur readme, pour d'autres outils.
