# Filtres

Les filtres excluent les fichiers que vous ne voulez pas dans votre collection triée. Un fichier exclu n'est jamais
écrit : il reste dans la source, et le tableau indique pourquoi il a été exclu.

![La page Filtres](../images/fr/filters.png)

## <a id="reglages-pour-tosec-ou-no-intro--redump--mame"></a>Réglages pour TOSEC ou No-Intro / Redump / MAME

Les noms TOSEC et les noms No-Intro / Redump ne portent pas les mêmes informations : chaque convention a donc ses
propres réglages de filtres. La page **Filtres** de l'étape *Sélection* en montre un jeu à la fois, choisi par
**Réglages pour :** **TOSEC** ou **No-Intro / Redump / MAME**. Les deux jeux sont enregistrés, dans `config.json` et
dans les profils.

* Le choix suit la convention effective, choisie ou détectée dans l'étape *Collection* : un DAT No-Intro affiche les
  réglages No-Intro / Redump / MAME.
* Tant que la convention n'est pas connue (convention *Automatique* sans DAT), le dernier choix est conservé.
* Vous pouvez afficher l'autre convention pour la régler aussi : une collection mixte applique à chaque fichier les
  réglages de la convention de son nom.
* Les catégories communes aux deux conventions (qualité des dumps, versions modifiées, traductions, versions de
  développement, démos, sets incomplets) n'apparaissent qu'une fois, suivies des tags de la convention affichée. Les
  options propres à une convention n'apparaissent que pour elle.

**Cas particuliers**

* Les sets MAME utilisent les réglages No-Intro / Redump (voir [DAT MAME](naming-conventions-and-dats.md#dat-mame)).
  Avec la convention MAME, le cadre [Machines MAME](#machines-mame), en tête de la page, montre ses réglages. Sans la
  convention MAME, ce cadre se réduit à son titre et à une phrase qui dit quand il s'applique.
* Les logiciels d'une [liste de logiciels MAME](naming-conventions-and-dats.md#listes-de-logiciels-mame) utilisent
  aussi les réglages No-Intro / Redump. Le cadre *Machines MAME* se réduit alors à son titre et à une phrase qui dit
  qu'il ne vaut que pour les machines d'un DAT MAME. La qualité des dumps et les catégories dont un logiciel ne relève
  jamais sont grisées (voir plus bas).

## <a id="qualite-des-dumps"></a>Qualité des dumps

Un seul choix résume les filtres d'intégrité. Par défaut, **Sans mauvais dumps** exclut les dumps défectueux et garde
les variantes.

| Choix | Effet | TOSEC | No-Intro / Redump |
|---|---|---|---|
| **Tous les dumps** | Aucun filtre d'intégrité | Toutes les exclusions désactivées | Toutes les exclusions désactivées |
| **Sans mauvais dumps** *(par défaut)* | Exclut les dumps défectueux, garde les variantes | Exclut `[b]`, `[o]`/`[u]` et `[v]` | Exclut `[b]` |
| **Dumps vérifiés uniquement** | Ne garde que les dumps vérifiés | Seulement `[!]` | Non proposé (voir ci-dessous) |

Le bouton **Détail des exclusions** ouvre la liste des exclusions, à régler une à une :

| Option | Exclut | TOSEC | No-Intro / Redump |
|---|---|---|---|
| **Exclure les mauvais dumps** | Les dumps corrompus | `[b]` | `[b]` |
| **Exclure les variantes** | Les dumps alternatifs | `[a]` | `(Alt)` |
| **Exclure les overdumps et underdumps** | Les dumps de taille anormale | `[o]` `[u]` | - |
| **Exclure les images infectées** | Les images disques infectées par un virus | `[v]` | - |

* Avec **Dumps vérifiés uniquement**, ces exclusions sont implicites et grisées.
* Une combinaison qui ne correspond à aucun des trois choix (par exemple les variantes exclues en plus) fait apparaître
  un quatrième choix, **Personnalisé**, coché à leur place. Il disparaît dès que les exclusions retrouvent un niveau.
* Choisir l'un des trois niveaux réécrit les exclusions.

**Cas particuliers**

* **Dumps vérifiés uniquement** n'est proposé que pour TOSEC. Les noms No-Intro et Redump ne marquent pas les dumps
  vérifiés : tout dump qui n'est pas un mauvais dump y compte comme vérifié, et ce choix garderait les mêmes fichiers
  que **Sans mauvais dumps**.
* Avec la convention MAME, le choix est grisé, et une phrase dit pourquoi : MAME ne connaît pas la qualité des dumps
  (une ROM `baddump` y est le meilleur dump connu), et ces réglages ne s'appliquent jamais à un set MAME. Ses variantes
  se règlent dans le cadre [Machines MAME](#machines-mame).
* Le choix est grisé aussi pour les logiciels d'une liste MAME, pour la même raison. Leurs variantes (`alt`) sont
  toutes gardées, et le 1G1R garde une version par jeu.

## Contenu

Le groupe **Contenu à garder** liste ce que vous voulez garder : une case cochée garde sa catégorie, une case décochée
l'exclut du tri. Par défaut, les versions modifiées et les versions pirates sont exclues, et les autres catégories
gardées.

| Option | Catégorie (TOSEC) | Catégorie (No-Intro / Redump) | Catégorie (MAME) | Gardée par défaut |
|---|---|---|---|---|
| **Versions modifiées** | Cracks, trainers, hacks, versions pirates, correctifs, modifications `[cr] [t] [h] [p] [f] [m]` | Romhacks `(Hack)` | `(hack)` | **Non** |
| **Versions pirates** *(No-Intro / Redump, MAME)* | - | Contrefaçons `(Pirate)` | Contrefaçons `(bootleg)` | **Non** |
| **Traductions** | Traductions de fans `[tr]` | Patchs de traduction non officiels `(Translated)` | - | Oui |
| **Versions de développement** | alpha, beta, proto, preview | Beta, Proto, Sample, Pre-Release | prototype, beta, alpha, preview, location test | Oui |
| **Démos** | Démos `(demo)` | Demo, Kiosk, Taikenban, numérotées ou décrites aussi (`(Demo 2)`, `(Taikenban 1)`, `(Auto Demo)`) | `(demo)` | Oui |
| **Domaine public et freewares** *(TOSEC)* | PD, freeware, shareware, cardware, giftware et licenceware, enregistrés ou non (`(PD)`, `(FW)`, `(SW)`, `(SW-R)`, `(CW)`, `(GW)`, `(LW)`...), licences libres (`(MIT)`, `(GPLv3)`, `(BSD-2)`, `(CC BY 4.0)`...) | - | - | Oui |
| **Parutions non officielles** *(No-Intro / Redump)* | - | Unl, Homebrew, Aftermarket | - | Oui |
| **Rééditions modernes** *(No-Intro / Redump)* | - | Virtual Console, Switch Online, Classic Mini, LodgeNet, Steam, Switch, compilations (`(Namco Museum Archives Vol 1)`, `(... Collection)`)... | - | Oui |
| **BIOS** *(No-Intro / Redump)* | - | Nom qui commence par `[BIOS]` | - | Oui |

Les réglages TOSEC sont indépendants, mais les réglages No-Intro / Redump s'appliquent aussi aux sets MAME. Sous le
titre du groupe, la mention **Réglages communs à No-Intro, Redump et MAME** le rappelle, et les infobulles citent les
deux effets. Décocher **Versions modifiées** pour une collection MAME exclut donc aussi les `(Hack)` d'un tri No-Intro
qui utilise la même configuration. Pour les régler différemment, enregistrez un
[profil](settings-and-profiles.md#profils-nommes) par collection.

**Cas particuliers**

* Avec la convention MAME, les catégories sont lues dans la description de la machine. Les cases dont un set MAME ne
  relève jamais (traductions, parutions non officielles, rééditions modernes) sont grisées, et leur infobulle dit
  pourquoi. Les étiquettes et les infobulles citent alors les mots de MAME : `(bootleg)`, `(hack)`, `(prototype)`...
  Par défaut, les contrefaçons (*bootlegs*) et les *hacks* sont exclus, comme pour No-Intro / Redump.
* Pour les logiciels d'une liste MAME, les catégories sont lues dans la description du logiciel : `(pirate)` est une
  version pirate, `(hack)`, `cracked` et `Trained` des versions modifiées, `translation` une traduction, `(prototype)`
  une version de développement et `(demo)` une démo. Les parutions non officielles et les rééditions modernes, que ces
  descriptions ne marquent jamais, sont grisées, et leur infobulle dit pourquoi.

### Jeux, applications et add-ons

Les DAT No-Intro et Redump rangent chaque jeu dans une ou plusieurs catégories : `Games`, `Add-Ons`, `Applications`,
`Demos`, `Educational`, `Preproduction`, `Coverdiscs`, `Bonus Discs`... La section **Catégories du DAT**, sous
**Multi-disques**, donne ces catégories sur deux colonnes : décochez celles dont vous ne voulez pas les jeux. Une
nouvelle configuration exclut `Add-Ons`.

* Une fois le DAT lu, la section donne ses catégories avec le nombre de jeux de chacune. Avant, ou pour un lot de DAT,
  elle donne les catégories qu'utilisent No-Intro et Redump.
* La dernière case, **Sans catégorie**, désigne les jeux que le DAT ne range dans aucune catégorie (voir les cas
  particuliers).
* **Tout cocher** garde toutes les catégories. **Tout décocher** les exclut toutes, **Sans catégorie** comprise, pour
  ne recocher que celles que vous voulez garder.
* Un jeu est exclu dès que **l'une** de ses catégories l'est. Une bêta est à la fois `Games` et `Preproduction` :
  décocher `Preproduction` exclut les bêtas, et décocher `Games` les exclut aussi.
* La raison d'un jeu exclu nomme sa catégorie : « Catégorie Add-Ons exclue », ou « Catégorie Add-Ons exclue (d'après
  (Enhancement Chip)) » quand elle vient du nom. Celle d'un jeu sans catégorie est « Jeu sans catégorie exclu (le DAT
  ne le classe pas) ».

`Add-Ons` est exclue parce que les puces d'extension de la Super Nintendo (`CX4`, `DSP1`, `ST018`, `Super Game Boy
SGB-CPU`...) et le SuFami Turbo ne sont pas des jeux. Les émulateurs Super Nintendo ont pourtant besoin de ces puces
dans leur dossier BIOS : gardez-en une copie. Une configuration enregistrée par une version précédente n'exclut aucune
catégorie : voir [Configuration d'une version précédente](settings-and-profiles.md#configuration-dune-version-precedente).

Les DAT rangent les BIOS dans plusieurs catégories : `Miscellaneous`, `Add-Ons`, `Applications`, et même `Games` pour
un BIOS de Master System qui contient un jeu. La case **BIOS `[BIOS]`** les reconnaît donc à leur nom, quelle que soit
leur catégorie. Elle est cochée par défaut.

La Miss List et le fixdat ne dépendent d'aucun filtre : ils listent toujours tout ce qui manque du DAT. Le [DAT filtré
du catalogue](exports.md) applique ces filtres comme un tri.

**Cas particuliers**

* Un jeu que son DAT ne range dans aucune catégorie (anciens DAT, fichier absent du DAT, tri sans DAT) est classé
  d'après son nom : une puce d'extension `(Enhancement Chip)` va dans `Add-Ons`. La catégorie que donne le DAT passe
  toujours avant le nom.
* Un DAT récent oublie parfois la catégorie de quelques jeux : celui de la Super Nintendo de septembre 2026 ne range
  ni `Super R-Type` ni `Final Fight 3 (Europe)` dans `Games`. Décocher `Games` ne les exclut donc pas. Décochez
  **Sans catégorie** pour exclure les jeux qu'un DAT qui range ses jeux laisse sans catégorie, et dont le nom n'en donne
  pas : avec **Applications** seule cochée, il ne reste que les applications. Une fois le DAT lu, la case donne leur
  nombre. Elle est sans effet avec un DAT qui ne donne aucune catégorie, et sur un fichier absent du DAT.
* Avec des listes de logiciels, les catégories du DAT et la case **BIOS** sont grisées.
* Avec un DAT MAME, la case **BIOS** est grisée, et les catégories du DAT passent sous **Qualité des dumps**, réduites
  à leur titre et à une phrase. Les catégories d'une machine MAME viennent du fichier de catégories (voir
  [Filtres de genre](#filtres-de-genre)), et ses BIOS se règlent dans le cadre **Machines MAME**.

### Fichiers absents du DAT

Avec un DAT, les filtres jugent un fichier d'après son nom dans le DAT : ils ne voient que les fichiers que le DAT
identifie. Un fichier dont le DAT ne connaît pas la somme de contrôle est **non conforme**, isolé dans `_unmatched/`.
**Filtrer aussi les fichiers absents du DAT**, dernière case du groupe **Contenu à garder**, fait passer ces fichiers
par les filtres de cette page.

La case est cochée par défaut. Les filtres (qualité des dumps, contenu, machine Amiga) jugent alors ces fichiers
d'après les tags de leur propre nom, quand il suit la convention du DAT :

* un fichier que les filtres excluent est **Exclu** et reste dans la source, avec la raison du filtre suivie de
  « (fichier absent du DAT) », par exemple « Version Démo exclue (fichier absent du DAT) » ;
* un fichier que les filtres gardent reste **non conforme**, comme sans la case.

Décochez la case pour que `_unmatched/` garde tout ce que le DAT ne connaît pas, par exemple pour compléter un DAT ou
repérer de mauvais dumps.

**Cas particuliers**

* Ce nom n'est pas celui du DAT : seul un tag présent exclut un fichier, et un tag manquant le laisse dans
  `_unmatched/`.
* Ces fichiers ne sont d'aucun jeu, exclus ou non. Ils ne passent ni par le 1G1R ni par les langues et pays
  prioritaires, et ne comptent pas dans la complétude du DAT. Ils ne peuvent pas être retenus comme gagnants 1G1R, et un
  fichier exclu n'a pas de case pour le [tri partiel](simulation-table.md#trier-une-partie-de-la-simulation).
* Un fichier dont seul le SHA-1 diffère de celui du DAT, un fichier abîmé dans son archive ou un CHD illisible reste
  toujours non conforme : ce sont des anomalies à voir.
* La case est décochée dans une configuration enregistrée par une version précédente (voir
  [Configuration d'une version précédente](settings-and-profiles.md#configuration-dune-version-precedente)).
* Sans DAT, tous les fichiers sont déjà filtrés d'après leur nom.
* La case est grisée avec un DAT MAME ou des listes de logiciels, où un fichier que le DAT ne connaît pas est toujours
  non conforme.

## Multi-disques

Deux options règlent les jeux en plusieurs disques ou en plusieurs fichiers : l'une exclut les jeux auxquels il manque
quelque chose, l'autre complète un set avec le disque d'un autre dump.

**Sets complets uniquement (nécessite le DAT)** exclut un jeu auquel il manque un disque, ou un fichier que le DAT
liste pour l'un de ses disques (une piste, le `.cue`), qu'il ait un disque ou plusieurs. La raison dit ce qui manque :

| Raison | Cas |
|---|---|
| « Set multi-disquettes incomplet (1/2 disques trouvés) » | Un disque absent |
| « Disque incomplet : 1/9 fichiers du DAT trouvés » | Un disque auquel il manque des pistes |
| « Jeu incomplet » | Un jeu sans descripteur |
| « Disque d'un set multi-disquettes (d'après le DAT) dont le nom ne donne pas le numéro » | Le DAT dit le disque d'un set sans que son nom en donne le numéro |

* Le nombre de disques d'un set vient du DAT : un set auquel il manque son dernier disque est incomplet.
* Un fichier ne complète que le disque dont il porte le nom, même quand une piste identique figure sur un autre disque.
* Les ROMs que le DAT dit jamais dumpées (`nodump`) ne comptent pas, et un CHD rattaché à son jeu par **Identifier les
  CHD par leur nom** vaut tout son disque.
* L'option l'emporte sur **Garder quand même les jeux qui n'existent dans aucune de ces langues** (ou de ces pays) : un
  jeu dont aucune version n'est complète n'est jamais gardé par ce repli.

**Compléter un set avec les disques d'un autre dump** : un set incomplet emprunte le disque qui lui manque à un autre
dump de la même édition.

* Seul le set qui a le plus de disques emprunte, et jamais un disque d'une autre édition (`(Premium Box)`).
* Il emprunte toujours le même dump : celui qui partage le plus de tags avec le set, puis celui qui en a le moins, puis
  le premier nom.
* *(TOSEC)* Un set est souvent incomplet parce que le disque 1 porte un trainer `[t]` ou un correctif `[f]` que les
  disques de données n'ont pas : RomSieve le complète avec les disques de données propres du même jeu. Il emprunte de
  même les faces propres qui manquent à un disque dont la face de démarrage n'existe que craquée (`Disk 1 of 2 Side A
  [cr]` avec `Disk 1 of 2 Side B`).
* *(No-Intro / Redump)* Un disque dumpé en plusieurs pressages, distingués par leurs codes de mastering
  (`Phantasm (Japan) (Disc 6) (4M)` et `(Disc 6) (5M)`), complète le set dont les autres disques n'en ont pas.
* L'option est sans effet sur les sets MAME et les listes de logiciels.

*(No-Intro / Redump)* Un disque porte souvent son étiquette après son numéro : `Command & Conquer (USA) (Disc 1) (GDI
Disc)` et `(Disc 2) (NOD Disc)`, `(Disc 1) (Allies)` et `(Disc 2) (Soviet)`. Ces disques forment un seul set, dont la
playlist est nommée sans l'étiquette du premier disque (`Command & Conquer (USA).m3u`). Un tag que portent tous les
disques d'une édition sépare en revanche toujours cette édition, comme `(Disc 1) (Premium Box)` et `(Disc 2) (Premium
Box)`. Il en va de même d'un tag qui distingue un disque d'un autre dump du même disque (`(Disc 1) (EDC)` à côté de
`(Disc 1)`). RomSieve compare les disques du DAT, quand il y en a un : le résultat ne dépend pas des disques présents
dans la source.

**Cas particuliers**

* *(TOSEC, No-Intro)* Un disque n'est complet qu'avec chacune de ses faces (`Disk 1 of 2 Side A`, ou `Disk 1 Side B`
  d'une disquette Famicom Disk System). Ce sont les faces que nomment les fichiers de la même édition, dans la source
  comme dans le DAT ; un dump craqué ou un mauvais dump d'une face dit aussi qu'elle existe. Un dump sans face vaut tout
  le disque.
* La raison nomme alors la face absente : « Set multi-disquettes incomplet (1/2 disques complets : face A du disque 1
  absente) ». Pour un disque seul dont les faces sont nommées sans numéro (`Side A`, `Side B`), c'est « Jeu incomplet
  (1/2 faces trouvées : face B absente) ».
* Avec la convention MAME, ce groupe laisse place à l'option **Sets complets uniquement (ROM et CHD présents)** du cadre
  [Machines MAME](#machines-mame).
* Pour les logiciels d'une liste MAME, **Sets complets uniquement (nécessite le DAT)** exclut un logiciel dont
  l'archive n'a pas toutes ses ROMs.

## Machine Amiga

*(TOSEC)* La liste **Machine Amiga**, sous le groupe Multi-disques, dit sur quel Amiga la collection sera utilisée.
RomSieve exclut ce que cette machine ne peut pas lancer. Avec le 1G1R et un Amiga AGA, il réunit aussi les versions AGA
et OCS d'un jeu.

RomSieve lit le chipset dans le champ système du nom TOSEC :

* `(AGA)`, `(A1200)`, `(A4000)` ou `(CD32)` : un jeu AGA seulement ;
* `(OCS-AGA)` ou `(ECS-AGA)` : un jeu qui tourne aussi sur AGA ;
* `(ECS)`, `(A500+)` ou `(A600)` : un jeu ECS ;
* sans marque : un jeu présumé OCS / ECS, qui n'est jamais écarté.

| Choix | Effet |
|---|---|
| **Toutes les machines** (par défaut) | Rien n'est exclu ; les versions AGA et OCS d'un jeu restent deux jeux. |
| **Amiga 500, 1000, 2000 (OCS)** | Les jeux AGA, ECS et `(ECS-AGA)` sont exclus (raison *Demande un Amiga AGA : ne tourne pas sur la machine cible*). |
| **Amiga 500+, 600, 3000 (ECS)** | Les jeux AGA sont exclus. |
| **Amiga 1200, 4000, CD32 (AGA)** | Rien n'est exclu. Avec le [1G1R](languages-regions-1g1r.md), les versions AGA et OCS d'un même jeu n'en font qu'un, et le critère *Chipset Amiga (machine AGA)* retient d'abord la version AGA, puis une version `(OCS-AGA)`, puis une version corrigée pour AGA (`[f AGA NOMAD]`), puis la version OCS. |

Avec un Amiga AGA, *Theme Park (AGA)* et *Theme Park* ne gardent ainsi qu'une version ; sans 1G1R, toutes les versions
restent. Une version corrigée pour AGA est une version modifiée : elle n'entre en compte que si les versions modifiées
sont gardées, ou servent de repli (option *Noms TOSEC* de la page *Langues et 1G1R*).

## Machine ZX Spectrum

*(TOSEC)* La liste **Machine ZX Spectrum**, sous la Machine Amiga, dit sur quel ZX Spectrum la collection sera
utilisée. RomSieve exclut ce que ce modèle ne peut pas lancer, et réunit les versions machine d'un jeu. Une nouvelle
configuration commence sur le 128K, celui qu'émulent les émulateurs courants et le cœur MiSTer.

RomSieve lit la machine dans le champ système du nom TOSEC : `(16K)`, `(16K-48K)`, `(48K-128K)`, `(128K)`,
`(+2A-+3)`… Un jeu sans marque est un jeu 48K et n'est jamais écarté.

| Choix | Effet |
|---|---|
| **Toutes les machines** | Rien n'est exclu ; chaque version machine d'un jeu (48K, 48K-128K, 128K…, Timex) reste un jeu à part. |
| **ZX Spectrum 16K, 48K** | Les jeux 128K, +2A / +3 et Timex sont exclus (raison *Demande un ZX Spectrum 128K : ne tourne pas sur la machine cible*). Avec le 1G1R, la version 48K d'abord, puis 48K-128K, puis 16K. |
| **ZX Spectrum 128K, +2** (par défaut) | Les jeux +2A / +3 et Timex sont exclus. Avec le 1G1R, la version 128K d'abord, puis 48K-128K, puis 48K, puis 16K. |
| **ZX Spectrum +2A, +3** | Les jeux Timex sont exclus. Avec le 1G1R, la version +2A / +3 d'abord, puis 128K, puis 48K-128K, puis 48K. |

Avec un modèle choisi, les versions machine d'un même jeu n'en font qu'un pour le [1G1R](languages-regions-1g1r.md) :
*Arc of Yesod*, *Arc of Yesod (48K-128K)* et *Arc of Yesod (128K)* ne gardent ainsi qu'une version, la version 128K
sur un 128K. Le critère *Machine ZX Spectrum* passe après *Version originale* : une version 48K-128K propre l'emporte
sur une version 128K modifiée. Les faces de deux versions machine ne se mélangent jamais.

**Cas particuliers**

* Quand le titre se termine par l'une des machines de ce champ, comme dans *Apulija 13 v2.01 - 128K (…)(48K-128K)*,
  c'est cette machine qui compte, et le titre est celui des autres versions du jeu.
* Les machines Timex (`(TC2048-TS2068)`, `(Timex Tx2068)`) ne sont pas des ZX Spectrum : une version pour elles ne
  tourne sur aucun modèle. Elle est exclue dès qu'un modèle est choisi (raison *Version pour Timex TC2048-TS2068 : ne
  tourne pas sur un ZX Spectrum*). Avec **Toutes les machines**, elle reste un jeu à part et ne remplace jamais la
  version Spectrum.
* Une configuration enregistrée par une version précédente garde *Toutes les machines* (voir
  [Configuration d'une version précédente](settings-and-profiles.md#configuration-dune-version-precedente)).

## RetroAchievements

[RetroAchievements](https://retroachievements.org) ajoute des succès aux jeux rétro, dans les émulateurs qui le prennent
en charge (RetroArch et les frontends qui l'utilisent). Les succès d'un jeu ne se déclenchent qu'avec les dumps que
RetroAchievements reconnaît, d'après leur empreinte. Le cadre **RetroAchievements**, sous la qualité des dumps, compare
vos fichiers à ces empreintes :

* **Utiliser les données RetroAchievements** donne son effet au critère 1G1R **Reconnue par RetroAchievements** (voir
  [le choix de la meilleure version](languages-regions-1g1r.md#choix-de-la-meilleure-version)) : entre deux versions
  d'un jeu, celle que RetroAchievements reconnaît l'emporte.
* **Seulement les versions reconnues par RetroAchievements**, grisée sans la première case, exclut chaque version d'un
  DAT couvert que RetroAchievements ne reconnaît pas, avec la raison « Version non reconnue par RetroAchievements
  exclue ». Une version qui n'a pas pu être comparée (DAT non couvert, fichier illisible) est gardée.

Les deux cases sont décochées par défaut, et enregistrées avec les autres réglages et dans les profils. Le cadre
s'affiche quelle que soit la convention de **Réglages pour :**. Ses cases sont grisées pour les listes de logiciels
MAME. Avec la convention MAME, le cadre se réduit à son titre et à « Sans effet pour les sets MAME. ».

Sous le titre, une ligne donne l'état des données : « Aucune donnée : téléchargez-les dans Préférences,
RetroAchievements. », ou le nombre de systèmes téléchargés et la date des plus anciens. Les données se téléchargent
dans [les préférences](settings-and-profiles.md#retroachievements), avec la clé de votre compte RetroAchievements. Un
tri ne lit que les données téléchargées, sans jamais accéder au réseau : son résultat ne dépend que d'elles.

Dans le tableau, une version reconnue porte la pastille **RA** à côté de son statut. Le détail de la ligne sélectionnée
dit quel jeu la reconnaît, avec ses succès et ses points (voir [le tableau de simulation](simulation-table.md)). Le
journal donne, pour chaque DAT, le nombre de fichiers reconnus et non reconnus, puis la date des données. Il avertit
quand elles ont plus de 30 jours, quand le système d'un DAT n'a pas été téléchargé, ou quand aucune donnée ne l'a été.

### DAT couverts

Seuls les **DAT No-Intro** des plateformes suivantes sont comparés. Chacun l'est avec les seuls systèmes
RetroAchievements de sa plateforme : une ROM Master System n'est jamais reconnue par un jeu MSX qui aurait la même
empreinte.

* Nintendo : NES, Famicom Disk System, Super Nintendo, Nintendo 64, Game Boy, Game Boy Color, Game Boy Advance,
  Virtual Boy, Pokémon Mini ;
* Sega : Mega Drive, Master System, Game Gear, SG-1000, 32X ;
* NEC : PC Engine et SuperGrafx ;
* SNK : Neo Geo Pocket et Neo Geo Pocket Color ; Bandai : WonderSwan et WonderSwan Color ;
* Atari : 2600, 7800, Lynx, Jaguar ;
* ColecoVision, Intellivision, Vectrex, Odyssey 2, Mega Duck, Channel F, Supervision, MSX et MSX2.

Un fichier avec en-tête est comparé sur ses données après l'en-tête, comme le fait RetroAchievements : NES, Famicom
Disk System, Atari 7800, Lynx, Super Nintendo ou PC Engine à 512 octets de plus. Une ROM Nintendo 64 l'est dans l'ordre
d'octets de RetroAchievements, quel que soit le sien. Un fichier n'est comparé qu'identifié par son contenu avec un jeu
du DAT : ni un fichier reconnu par son seul nom, ni une version patchée, ni un fichier non conforme.

Ne sont pas couverts, et leurs fichiers restent sans résultat (ni le critère ni le filtre n'agissent sur eux) :

* les DAT TOSEC, même d'une plateforme que RetroAchievements connaît (MSX, Amstrad CPC) : leurs dumps sont rarement
  ceux de la référence de RetroAchievements, et un « non reconnu » serait trompeur ;
* les DAT Redump et les autres supports optiques, la Nintendo DS, la GameCube, la Wii et la PSP, que RetroAchievements
  identifie autrement que par l'empreinte du fichier ;
* les ordinateurs sur disquettes (Amstrad CPC, Apple II, PC-8801), dont RetroAchievements prend l'empreinte disque par
  disque ;
* les sets MAME et les listes de logiciels.

### Jeux que le filtre retire

**Seulement les versions reconnues par RetroAchievements** ne garde que les jeux qui ont des succès. C'est une minorité
des jeux d'un DAT No-Intro, qui compte aussi les hacks, les prototypes, les jeux sans succès et les versions d'autres
régions : dans le DAT Game Boy, environ 470 versions reconnues sur 2 000.

Les DAT No-Intro sans en-tête reconnaissent de 96 à 100 % des jeux de RetroAchievements. Les autres sont surtout des
jeux japonais dont RetroAchievements a fait ses succès sur une traduction patchée (*Bahamut Lagoon*, *Emerald Dragon*,
*Shining Force Gaiden*), des jeux Satellaview et des jeux 64DD. Aucune version No-Intro de ces jeux n'est reconnue : le
filtre les retire du tri, ce qui est exact (aucune ne déclencherait de succès). Pour les garder, laissez le filtre
décoché et le critère faire son choix.

## Machines MAME

Avec la convention MAME, le cadre **Machines MAME** s'affiche en tête de la page, aux couleurs du badge MAME de l'étape
*Collection*, au-dessus des réglages No-Intro / Redump que les sets suivent aussi. Il trie les machines d'après ce
qu'en dit le DAT MAME ; par défaut, toutes sont gardées. Il montre les réglages essentiels : **Machines à garder**,
puis, à droite, **Émulation à garder** et **Sets complets uniquement (ROM et CHD présents)**.

Les filtres plus fins sont sous **Affiner**, dans une rangée de boutons qui ouvrent chacun un panneau par-dessus la
page :

* **Borne** et **Commandes** : la [borne](#borne-et-commandes) ;
* **Catégories** : les [filtres de genre](#filtres-de-genre) ;
* **Notes** et **Volume** : [Notes et volume](#notes-et-volume).

Chaque bouton dit ce qu'il exclut : *Borne : toutes* sans restriction, la restriction elle-même s'il n'y en a qu'une
(*Borne : écran vertical*), sinon leur nombre (*Borne : 3 restrictions*). Il passe en gras tant qu'il exclut des
machines, et son infobulle nomme toutes ses restrictions.

**Machines à garder** :

| Option | Décochée, exclut |
|---|---|
| **BIOS** | Les sets de BIOS (`neogeo`, `pgm`...). Un set *non-merged* contient déjà les ROM de son BIOS, mais dans une collection *merged* ou *split*, les jeux les prennent dans le set du BIOS. Un BIOS dont un jeu gardé a besoin est trié malgré tout. |
| **Devices (composants)** | Les sets de *devices*, des composants que MAME ne lance pas seuls mais dont certains jeux ont besoin. Un *device* dont un jeu gardé a besoin est trié malgré tout. |
| **Machines mécaniques** | Les flippers, machines à sous et autres machines mécaniques, que MAME n'émule qu'en partie. |
| **Machines à habillage externe** | Les machines que MAME n'affiche correctement qu'avec un habillage (fichiers d'*artwork* à installer à part). Ce sont presque toutes des machines mécaniques ; les autres sont surtout des jeux électroniques portables et des machines à sous. |
| **Machines sans son émulé** | Les machines dont MAME n'émule pas le son. Une machine qui n'a pas de son du tout n'est pas concernée. Avec **Jouables**, décocher cette case garde les jeux jouables avec leur son. |
| **Machines sans ROM à dumper** | Décochée par défaut. Les machines qui n'ont aucune ROM ni aucun disque à dumper : consoles que MAME lance sans fichier, avec les logiciels de ses listes (`genesis`, `famicom`...), et machines dont aucune ROM n'a été dumpée. Dans une collection *merged*, leur archive ne contient que les ROM de leurs clones ; un DAT filtré, qui les décrit sans aucune ROM, n'a rien à reconstruire pour elles non plus. |
| **Variantes (set 2, alt)** | Les variantes d'une machine : les sets dont la description dit `set 2` ou plus, ou `alt`. Le set principal reste. Les réglages de [qualité des dumps](#qualite-des-dumps) ne s'appliquent pas aux sets MAME. |

**Émulation à garder** garde les machines selon le statut que MAME donne à leur driver, une case par statut. Toute
combinaison est possible, par exemple les seules machines qui ne fonctionnent pas encore :

| Case | Cochée, garde |
|---|---|
| **Bonne** | Les machines que MAME émule correctement (statut `good`). |
| **Imparfaite** | Les machines jouables, avec des défauts de son, de graphismes ou d'autres éléments (statut `imperfect`). |
| **Préliminaire** | Les machines dont l'émulation est incomplète, souvent injouables (statut `preliminary`). |
| **Jouables** | En plus, quel que soit leur statut, les machines dont le cœur (processeurs, logique du jeu) est bien émulé, même si le son, les graphismes ou un autre élément ne le sont qu'en partie ou pas du tout. Un jeu muet, dont le driver est préliminaire faute de son, est gardé. Grisée quand les trois statuts sont cochés, car elle ne change alors rien. |

Les trois statuts sont cochés par défaut. Sans aucun statut ni les jouables, une phrase prévient que seules les machines
sans statut sont gardées. Le statut global du driver sert aussi de critère au [1G1R](languages-regions-1g1r.md).

**Sets complets uniquement (ROM et CHD présents)**, sous l'émulation, ne garde que les sets qui ont toutes leurs ROM et
tous leurs disques, y compris ceux qu'ils trouvent dans le set de leur BIOS ; les autres sont exclus. Un set incomplet
dont un jeu gardé a besoin est trié malgré tout.

**Cas particuliers**

* Seul le DAT produit par `mame -listxml` donne ces informations (statut, son et habillage) : une machine sans statut
  (un *device*, ou un DAT SabreTools) est toujours gardée.
* Les machines mécaniques sont toutes préliminaires dans MAME 0.289 : seules **Préliminaire** les garde toutes, et
  **Jouables** quelques centaines, dont le cœur est bien émulé.
* Quand **Machines mécaniques** est cochée mais qu'aucune machine mécanique du DAT n'a un statut coché, une phrase sous
  les cases le dit : *Aucune machine mécanique du DAT n'a ces statuts.* Elles sont alors toutes exclues ; cochez
  d'autres statuts pour en garder. La phrase n'apparaît qu'une fois le DAT entièrement lu.

### Borne et commandes

Ces réglages gardent les machines qui conviennent à une borne ou à un panneau de commandes, d'après ce que le DAT
produit par `mame -listxml` dit de leur écran et de leurs commandes. Le bouton **Borne** ouvre les réglages de l'écran,
des joueurs et des boutons ; le bouton **Commandes**, la liste des commandes. Une valeur que le DAT ne donne pas (un
*device*, un DAT SabreTools, une machine dont MAME ne décrit pas encore les commandes) n'exclut jamais une machine.

| Réglage | Effet |
|---|---|
| **Toutes orientations**, **Horizontales uniquement**, **Verticales uniquement** (liste déroulante) | Garde les machines selon l'orientation de leur écran : un écran tourné d'un quart de tour (la plupart des *shoot'em up* et des jeux des années 1980) est vertical. |
| **Écrans vectoriels** | Décochée, exclut les machines à écran vectoriel (Asteroids, Tempest, Star Wars...). |
| **Écrans LCD (jeux électroniques)** | Décochée, exclut les jeux électroniques à écran LCD (Game & Watch, Tiger...). |
| **Joueurs** | Ne garde que les machines qui acceptent au moins ce nombre de joueurs. |
| **Boutons** | Exclut les machines dont une commande a plus de boutons que votre panneau. |
| **Commandes** | Ouvre la liste des commandes : décochez celles que votre panneau n'a pas (joystick, manche analogique, trackball ou souris, spinner, paddle ou volant, pédales, pistolet, clavier, panneau mahjong ou casino) ; les machines qui les utilisent sont exclues. Le bouton dit combien de commandes sont gardées (*Commandes : 8 sur 9*), et son infobulle nomme celles qui manquent. |

Le panneau de détail de la [table de simulation](simulation-table.md) décrit, sous la ligne **Set MAME**, l'écran, les
joueurs, les commandes et les boutons de la machine.

### Filtres de genre

Avec un [fichier de catégories](naming-conventions-and-dats.md#genre-des-machines) choisi à l'étape *Collection*,
le bouton **Catégories** ouvre les réglages qui trient les machines selon leur genre. Sans fichier, il est grisé et
affiche *Catégories : aucun fichier*, et son infobulle dit où le choisir. Une machine que le fichier ne classe pas n'est
jamais exclue.

| Réglage | Effet |
|---|---|
| **Machines pour adultes (Mature)** | Décochée, exclut les machines que le fichier marque `* Mature *`. |
| **Machines hors arcade (consoles, ordinateurs...)** | Décochée, exclut les machines que le fichier ne classe pas en arcade. Seul un fichier qui marque l'arcade (`catlist.ini`) le permet : sinon, la case est grisée et une phrase le dit en dessous. Avec `catver.ini`, décochez plutôt les genres hors arcade (`Computer`, `Game Console`, `Handheld`...). |
| **Genres** | Liste des genres du fichier, sous les deux cases : décochez ceux dont vous ne voulez pas les machines (`Casino`, `Quiz`, `Computer`...). Son titre dit combien de genres sont gardés, et son infobulle nomme les genres exclus. Un genre exclu reste dans la liste même si un autre fichier ne l'a pas. **Tout cocher** garde tous les genres ; **Tout décocher** les exclut tous, pour ne recocher que ceux que vous voulez garder. Ce sont les genres exclus qui sont enregistrés : un genre qu'apporte un nouveau fichier de catégories est donc gardé. |

### Notes et volume

Le bouton **Notes** utilise le [fichier de notes](naming-conventions-and-dats.md#notes-des-machines) choisi à l'étape
*Collection* ; sans fichier, il est grisé (*Notes : aucun fichier*) et aucune machine n'est exclue pour sa note. Le
bouton **Volume** ouvre la limite de volume, qui marche aussi sans fichier de notes, et affiche le volume choisi
(*Volume : 64 Go au plus*).

| Réglage | Effet |
|---|---|
| **Note minimale** | Ne garde que les machines notées au moins à ce niveau : *70 et plus* garde les tranches *Good*, *Very Good* et *Best Games*. Une machine non notée n'est pas concernée. |
| **Jeux sans note** | Décochée, exclut les machines que le fichier ne note pas. |
| **Limiter à … Go** | Ne garde que ce qui tient dans ce volume, en Go de 10⁹ octets comme sur une carte mémoire (64 Go proposés). RomSieve garde d'abord les jeux les mieux notés, puis, à note égale, les plus petits, et écarte ceux qui ne tiennent plus (raison *Hors du volume*) ; un jeu plus petit peut encore entrer après. Chaque jeu compte avec ses CHD et les sets dont il a besoin (BIOS, *devices*, parent d'un clone *split*), comptés une seule fois quel que soit le nombre de jeux qui les utilisent. Sans fichier de notes, les plus petits passent d'abord. |

Le volume limité s'applique après les autres filtres et le 1G1R ; un choix 1G1R fait à la main dans le tableau doit
lui aussi tenir dans le volume. Le journal donne le volume utilisé et le nombre de sets écartés.

## Conseils

* Partez des réglages par défaut, simulez, puis cliquez sur la pastille **Exclus** du bandeau pour vérifier ce qui a été
  écarté et pourquoi.
* Une option qui semble sans effet concerne peut-être l'autre convention : vérifiez **Réglages pour :** et le badge de
  l'étape *Collection*.
* Pour ne garder qu'une version par jeu, les filtres ne suffisent pas : activez le [1G1R](languages-regions-1g1r.md).
  Toutes ses options sont dans la page *Langues et 1G1R*, dont, pour TOSEC, les versions modifiées de repli et le format
  de média préféré.
