# Filters

Filters exclude the files you do not want in your sorted collection. An excluded file is never written: it stays in
the source, and the table shows why it was excluded.

![The Filters page](../images/filters.png)

## Settings for TOSEC or No-Intro / Redump / MAME

TOSEC names and No-Intro / Redump names do not carry the same information, so each convention has its own filter
settings. The **Filters** page of the *Selection* step shows one set at a time, chosen with **Settings for:**
**TOSEC** or **No-Intro / Redump / MAME**. Both sets are saved, in `config.json` and in profiles.

* The choice follows the effective convention, chosen or detected in the *Collection* step: a No-Intro DAT shows the
  No-Intro / Redump / MAME settings.
* While the convention is unknown (*Automatic* convention without a DAT), the last choice is kept.
* You can show the other convention to set it as well: a mixed collection applies to each file the settings of the
  convention of its name.
* The categories both conventions share (dump quality, modified versions, translations, development versions, demos,
  incomplete sets) appear once, followed by the tags of the shown convention. The options of one convention only appear
  for it.

**Special cases**

* MAME sets use the No-Intro / Redump settings (see [MAME DATs](naming-conventions-and-dats.md#mame-dats)). With the
  MAME convention, the [MAME machines](#mame-machines) frame, at the top of the page, shows its settings. Without the
  MAME convention, this frame comes down to its title and a sentence that says when it applies.
* The software of a [MAME software list](naming-conventions-and-dats.md#mame-software-lists) use the No-Intro / Redump
  settings too. The *MAME machines* frame then comes down to its title and a sentence that says it only applies to the
  machines of a MAME DAT. The dump quality and the categories a software never carries are greyed (see below).

## Dump quality

A single choice sums up the integrity filters. By default, **No bad dumps** excludes faulty dumps and keeps alternates.

| Choice | Effect | TOSEC | No-Intro / Redump |
|---|---|---|---|
| **All dumps** | No integrity filter | Every exclusion off | Every exclusion off |
| **No bad dumps** *(default)* | Excludes faulty dumps, keeps alternates | Excludes `[b]`, `[o]`/`[u]` and `[v]` | Excludes `[b]` |
| **Verified dumps only** | Keeps verified dumps only | Only `[!]` | Not offered (see below) |

The **Exclusion details** button opens the list of exclusions, to set one by one:

| Option | Excludes | TOSEC | No-Intro / Redump |
|---|---|---|---|
| **Exclude bad dumps** | Corrupt dumps | `[b]` | `[b]` |
| **Exclude alternates** | Alternate dumps | `[a]` | `(Alt)` |
| **Exclude overdumps and underdumps** | Dumps of abnormal size | `[o]` `[u]` | - |
| **Exclude infected images** | Disk images infected by a virus | `[v]` | - |

* With **Verified dumps only**, these exclusions are implied and greyed out.
* A combination that matches none of the three choices (alternates excluded as well, for instance) shows a fourth
  choice, **Custom**, checked in their place. It goes away as soon as the exclusions match a level again.
* Choosing one of the three levels rewrites the exclusions.

**Special cases**

* **Verified dumps only** is only offered for TOSEC. No-Intro and Redump names do not mark verified dumps: every dump
  that is not a bad dump counts as verified there, and this choice would keep the same files as **No bad dumps**.
* With the MAME convention, the choice is greyed, and a sentence says why: MAME has no dump quality (a `baddump` ROM is
  the best known dump there), and these settings never apply to a MAME set. Its variants are set in the
  [MAME machines](#mame-machines) frame.
* The choice is greyed for the software of a MAME list too, for the same reason. Their variants (`alt`) are all kept,
  and 1G1R keeps one version per game.

## Content

The **Content to keep** group lists what you want to keep: a checked box keeps its category, an unchecked box excludes
it from the sort. By default, the modified versions and the pirate versions are excluded, and the other categories
kept.

| Option | Category (TOSEC) | Category (No-Intro / Redump) | Category (MAME) | Kept by default |
|---|---|---|---|---|
| **Modified versions** | Cracks, trainers, hacks, pirate releases, fixes, modifications `[cr] [t] [h] [p] [f] [m]` | Romhacks `(Hack)` | `(hack)` | **No** |
| **Pirate versions** *(No-Intro / Redump, MAME)* | - | Bootlegs `(Pirate)` | Bootlegs `(bootleg)` | **No** |
| **Translations** | Fan translations `[tr]` | Unofficial translation patches `(Translated)` | - | Yes |
| **Development versions** | alpha, beta, proto, preview | Beta, Proto, Sample, Pre-Release | prototype, beta, alpha, preview, location test | Yes |
| **Demos** | Demos `(demo)` | Demo, Kiosk, Taikenban, numbered or described too (`(Demo 2)`, `(Taikenban 1)`, `(Auto Demo)`) | `(demo)` | Yes |
| **Public domain and freeware** *(TOSEC)* | PD, freeware, shareware, cardware, giftware and licenceware, registered or not (`(PD)`, `(FW)`, `(SW)`, `(SW-R)`, `(CW)`, `(GW)`, `(LW)`...), free software licences (`(MIT)`, `(GPLv3)`, `(BSD-2)`, `(CC BY 4.0)`...) | - | - | Yes |
| **Unofficial releases** *(No-Intro / Redump)* | - | Unl, Homebrew, Aftermarket | - | Yes |
| **Modern re-releases** *(No-Intro / Redump)* | - | Virtual Console, Switch Online, Classic Mini, LodgeNet, Steam, Switch, compilations (`(Namco Museum Archives Vol 1)`, `(... Collection)`)... | - | Yes |
| **BIOS** *(No-Intro / Redump)* | - | Name that starts with `[BIOS]` | - | Yes |

The TOSEC settings are independent, but the No-Intro / Redump settings also apply to MAME sets. Under the title of the
group, the **Settings shared by No-Intro, Redump and MAME** note says so, and the tooltips quote both effects.
Unchecking **Modified versions** for a MAME collection therefore also excludes the `(Hack)` ROMs of a No-Intro sort that
uses the same configuration. To set them differently, save a [profile](settings-and-profiles.md#named-profiles) for
each collection.

**Special cases**

* With the MAME convention, the categories are read in the description of the machine. The boxes a MAME set never falls
  under (translations, unofficial releases, modern re-releases) are greyed, and their tooltip says why. Their tags and
  tooltips then quote the words of MAME: `(bootleg)`, `(hack)`, `(prototype)`... By default, bootlegs and hacks are
  excluded, as for No-Intro / Redump.
* For the software of a MAME list, the categories are read in the description of the software: `(pirate)` is a pirate
  release, `(hack)`, `cracked` and `Trained` are modified versions, `translation` a translation, `(prototype)` a
  development version and `(demo)` a demo. The unofficial releases and the modern re-releases, which these descriptions
  never mark, are greyed, and their tooltip says why.

### Games, applications and add-ons

The No-Intro and Redump DATs file each game under one or more categories: `Games`, `Add-Ons`, `Applications`, `Demos`,
`Educational`, `Preproduction`, `Coverdiscs`, `Bonus Discs`... The **DAT categories** section, under **Multi-disc**,
gives these categories on two columns: uncheck those whose games you do not want. A new configuration excludes
`Add-Ons`.

* Once the DAT is read, the section gives its categories with the number of games of each. Before that, or for a lot
  of DATs, it gives the categories No-Intro and Redump use.
* The last box, **Uncategorized**, stands for the games the DAT files under no category (see the special cases).
* **Check all** keeps every category. **Uncheck all** excludes them all, **Uncategorized** included, so that you check
  again only those you want to keep.
* A game is excluded as soon as **one** of its categories is. A beta is both `Games` and `Preproduction`: unchecking
  `Preproduction` excludes the betas, and unchecking `Games` excludes them too.
* The reason of an excluded game names its category: "Category Add-Ons excluded", or "Category Add-Ons excluded (from
  (Enhancement Chip))" when it comes from the name. That of an uncategorized game is "Game without category excluded
  (the DAT does not file it)".

`Add-Ons` is excluded because the Super Nintendo enhancement chips (`CX4`, `DSP1`, `ST018`, `Super Game Boy SGB-CPU`...)
and the SuFami Turbo are not games. Super Nintendo emulators still need these chips in their BIOS folder: keep a copy
of them. A configuration saved by an earlier version excludes no category: see
[Configuration from an earlier version](settings-and-profiles.md#configuration-from-an-earlier-version).

The DATs file the BIOS under several categories: `Miscellaneous`, `Add-Ons`, `Applications`, and even `Games` for a
Master System BIOS that holds a game. The **BIOS `[BIOS]`** box therefore recognizes them by their name, whatever their
category. It is checked by default.

The Miss List and the fixdat depend on no filter: they always list everything missing from the DAT. The [filtered DAT
of the catalog](exports.md) applies these filters as a sort does.

**Special cases**

* A game its DAT files under no category (older DATs, a file missing from the DAT, a sort without DAT) is filed by its
  name: an enhancement chip `(Enhancement Chip)` goes in `Add-Ons`. The category the DAT gives always wins over the
  name.
* A recent DAT sometimes leaves out the category of a few games: the Super Nintendo one of September 2026 files
  neither `Super R-Type` nor `Final Fight 3 (Europe)` under `Games`. Unchecking `Games` therefore does not exclude
  them. Uncheck **Uncategorized** to exclude the games a DAT that files its games leaves without category, and whose
  name gives none: with **Applications** alone checked, only the applications are left. Once the DAT is read, the box
  gives their number. It has no effect with a DAT that gives no category, nor on a file missing from the DAT.
* With software lists, the DAT categories and the **BIOS** box are greyed.
* With a MAME DAT, the **BIOS** box is greyed, and the DAT categories move under **Dump quality**, reduced to their
  title and a sentence. The categories of a MAME machine come from the category file (see [Categories](#categories)),
  and its BIOS are set in the **MAME machines** card.

### Files missing from the DAT

With a DAT, the filters judge a file by its name in the DAT: they only see the files the DAT identifies. A file whose
checksum the DAT does not know is **non-conforming**, isolated in `_unmatched/`. **Also filter files missing from the
DAT**, the last box of the **Content to keep** group, puts these files through the filters of this page.

The box is checked by default. The filters (dump quality, content, Amiga machine) then judge these files by the tags of
their own name, when it follows the convention of the DAT:

* a file the filters exclude is **Excluded** and stays in the source, with the reason of the filter followed by
  "(file missing from the DAT)", for example "Demo version excluded (file missing from the DAT)";
* a file the filters keep stays **non-conforming**, as without the box.

Uncheck the box for `_unmatched/` to keep everything the DAT does not know, for example to complete a DAT or to spot bad
dumps.

**Special cases**

* This name is not the one of the DAT: only a tag the name carries excludes a file, and a missing tag leaves it in
  `_unmatched/`.
* These files belong to no game, excluded or not. They go neither through the 1G1R nor through the priority languages
  and countries, and do not count in the completeness of the DAT. They cannot be chosen as 1G1R winners, and an
  excluded file has no box for a [partial sort](simulation-table.md#sorting-part-of-the-simulation).
* A file whose SHA-1 alone differs from the one of the DAT, a file damaged in its archive or an unreadable CHD always
  stays non-conforming: these are anomalies to look at.
* The box is unchecked in a configuration saved by an earlier version (see
  [Configuration from an earlier version](settings-and-profiles.md#configuration-from-an-earlier-version)).
* Without a DAT, every file is already filtered by its name.
* The box is greyed with a MAME DAT or software lists, where a file the DAT does not know is always non-conforming.

## Multi-disc

Two options deal with the games on several discs or in several files: one excludes the games that lack something, the
other completes a set with the disc of another dump.

**Complete sets only (requires the DAT)** excludes a game that lacks a disc, or a file the DAT lists for one of its
discs (a track, the `.cue`), whether it has one disc or several. The reason tells what is missing:

| Reason | Case |
|---|---|
| "Incomplete multi-disk set (1/2 disks found)" | An absent disc |
| "Incomplete disc: 1/9 files of the DAT found" | A disc that lacks tracks |
| "Incomplete game" | A game without a descriptor |
| "Disk of a multi-disk set (according to the DAT) whose name gives no disk number" | The DAT calls the disc part of a set but its name gives no number |

* The number of discs of a set comes from the DAT: a set that lacks its last disc is incomplete.
* A file only completes the disc whose name it bears, even when an identical track is on another disc.
* The ROMs the DAT says were never dumped (`nodump`) do not count, and a CHD linked to its game by **Identify CHDs by
  their name** stands for its whole disc.
* The option prevails over **Still keep the games that exist in none of these languages** (or countries): a game none
  of whose releases is complete is never kept by that fallback.

**Complete a set with the disks of another dump**: an incomplete set borrows the disk it lacks from another dump of the
same edition.

* Only the set with the most discs borrows, and never a disc of another edition (`(Premium Box)`).
* It always borrows the same dump: the one that shares the most tags with the set, then the one with the fewest tags,
  then the first name.
* *(TOSEC)* A set is often incomplete because disk 1 carries a trainer `[t]` or a fix `[f]` that the data disks do not:
  RomSieve completes it with the clean data disks of the same game. It borrows in the same way the clean sides that a
  disk lacks when its boot side only exists cracked (`Disk 1 of 2 Side A [cr]` with `Disk 1 of 2 Side B`).
* *(No-Intro / Redump)* A disc dumped in several pressings, told apart by their mastering codes
  (`Phantasm (Japan) (Disc 6) (4M)` and `(Disc 6) (5M)`), completes the set whose other discs have none.
* The option has no effect on MAME sets and software lists.

*(No-Intro / Redump)* A disc often carries its own label after its number: `Command & Conquer (USA) (Disc 1) (GDI
Disc)` and `(Disc 2) (NOD Disc)`, `(Disc 1) (Allies)` and `(Disc 2) (Soviet)`. These discs form a single set, and its
playlist is named without the label of the first disc (`Command & Conquer (USA).m3u`). A tag that every disc of an
edition carries still keeps that edition apart, such as `(Disc 1) (Premium Box)` and `(Disc 2) (Premium Box)`. So does
a tag that tells a disc from another dump of the same disc (`(Disc 1) (EDC)` next to `(Disc 1)`). RomSieve compares the
discs of the DAT, when there is one, so the result does not depend on the discs that the source holds.

**Special cases**

* *(TOSEC, No-Intro)* A disk is only complete with each of its sides (`Disk 1 of 2 Side A`, or `Disk 1 Side B` of a
  Famicom Disk System floppy). These are the sides that the files of the same edition name, in the source as in the
  DAT; a cracked dump or a bad dump of a side also says that it exists. A dump without a side stands for the whole disk.
* The reason then names the missing side: "Incomplete multi-disk set (1/2 whole disks: side A of disk 1 missing)". For
  a single disk whose sides are named without a number (`Side A`, `Side B`), it is "Incomplete game (1/2 sides found:
  side B missing)".
* With the MAME convention, this group gives way to the **Complete sets only (ROMs and CHDs present)** option of the
  [MAME machines](#mame-machines) frame.
* For the software of a MAME list, **Complete sets only (requires the DAT)** excludes a software whose archive lacks a
  ROM.

## Amiga machine

*(TOSEC)* The **Amiga machine** list, under the Multi-disc group, says which Amiga the collection will be used on.
RomSieve excludes what this machine cannot run. With 1G1R and an AGA Amiga, it also brings together the AGA and OCS
versions of a game.

RomSieve reads the chipset from the system field of the TOSEC name:

* `(AGA)`, `(A1200)`, `(A4000)` or `(CD32)`: an AGA-only game;
* `(OCS-AGA)` or `(ECS-AGA)`: a game that also runs on AGA;
* `(ECS)`, `(A500+)` or `(A600)`: an ECS game;
* no mark: a game presumed OCS / ECS, which is never left out.

| Choice | Effect |
|---|---|
| **Every machine** (default) | Nothing is excluded; the AGA and OCS versions of a game stay two games. |
| **Amiga 500, 1000, 2000 (OCS)** | The AGA, ECS and `(ECS-AGA)` games are excluded (reason *Needs an AGA Amiga: does not run on the target machine*). |
| **Amiga 500+, 600, 3000 (ECS)** | The AGA games are excluded. |
| **Amiga 1200, 4000, CD32 (AGA)** | Nothing is excluded. With [1G1R](languages-regions-1g1r.md), the AGA and OCS versions of a game are one game, and the *Amiga chipset (AGA machine)* criterion keeps the AGA version first, then an `(OCS-AGA)` version, then a version fixed for AGA (`[f AGA NOMAD]`), then the OCS version. |

With an AGA Amiga, *Theme Park (AGA)* and *Theme Park* thus keep a single version; without 1G1R, every version stays. A
version fixed for AGA is a modified version: it only counts when the modified versions are kept, or used as a fallback
(*TOSEC names* option of the *Languages and 1G1R* page).

## ZX Spectrum machine

*(TOSEC)* The **ZX Spectrum machine** list, under the Amiga machine, says which ZX Spectrum the collection will be used
on. RomSieve excludes what this model cannot run, and brings together the machine versions of a game. A new
configuration starts on the 128K, the one the usual emulators and the MiSTer core emulate.

RomSieve reads the machine in the system field of the TOSEC name: `(16K)`, `(16K-48K)`, `(48K-128K)`, `(128K)`,
`(+2A-+3)`… A game without a mark is a 48K game and is never left out.

| Choice | Effect |
|---|---|
| **Every machine** | Nothing is excluded; each machine version of a game (48K, 48K-128K, 128K…, Timex) stays a game of its own. |
| **ZX Spectrum 16K, 48K** | The 128K, +2A / +3 and Timex games are excluded (reason *Needs a ZX Spectrum 128K: does not run on the target machine*). With 1G1R, the 48K version first, then 48K-128K, then 16K. |
| **ZX Spectrum 128K, +2** (default) | The +2A / +3 and Timex games are excluded. With 1G1R, the 128K version first, then 48K-128K, then 48K, then 16K. |
| **ZX Spectrum +2A, +3** | The Timex games are excluded. With 1G1R, the +2A / +3 version first, then 128K, then 48K-128K, then 48K. |

With a chosen model, the machine versions of a game are one game for [1G1R](languages-regions-1g1r.md): *Arc of Yesod*,
*Arc of Yesod (48K-128K)* and *Arc of Yesod (128K)* thus keep a single version, the 128K one on a 128K. The *ZX Spectrum
machine* criterion comes after *Original release*: a clean 48K-128K version wins over a modified 128K one. The sides of
two machine versions are never mixed.

**Special cases**

* When the title ends with one of the machines of that field, as in *Apulija 13 v2.01 - 128K (…)(48K-128K)*, that
  machine is the one that counts, and the title is that of the other versions of the game.
* The Timex machines (`(TC2048-TS2068)`, `(Timex Tx2068)`) are not ZX Spectrums: a version for them runs on no model.
  It is excluded as soon as a model is chosen (reason *Version for the Timex TC2048-TS2068: does not run on a ZX
  Spectrum*). With **Every machine**, it stays a game of its own and never replaces the Spectrum version.
* A configuration saved by an earlier version keeps *Every machine* (see
  [Configuration from an earlier version](settings-and-profiles.md#configuration-from-an-earlier-version)).

## RetroAchievements

[RetroAchievements](https://retroachievements.org) adds achievements to retro games, in the emulators that support it
(RetroArch and the frontends that use it). The achievements of a game only trigger with the dumps RetroAchievements
recognizes, from their hash. The **RetroAchievements** frame, below the dump quality, compares your files with these
hashes:

* **Use RetroAchievements data** gives its effect to the 1G1R criterion **Recognized by RetroAchievements** (see
  [how the best release is chosen](languages-regions-1g1r.md#how-the-best-release-is-chosen)): between two releases of
  a game, the one RetroAchievements recognizes wins.
* **Only versions recognized by RetroAchievements**, greyed without the first box, excludes each release of a covered
  DAT that RetroAchievements does not recognize, with the reason "Version not recognized by RetroAchievements
  excluded". A release that could not be compared (DAT not covered, unreadable file) is kept.

Both boxes are unchecked by default, and saved with the other settings and in the profiles. The frame shows whatever
the convention of **Settings for:**. Its boxes are greyed for MAME software lists. With the MAME convention, the frame
comes down to its title and "No effect on MAME sets.".

Below the title, a line gives the state of the data: "No data: download it in Preferences, RetroAchievements.", or the
number of systems downloaded and the date of the oldest. The data is downloaded in
[the preferences](settings-and-profiles.md#retroachievements), with the key of your RetroAchievements account. A sort
only reads the downloaded data, without ever reaching the network: its result depends on that data alone.

In the table, a recognized release has the **RA** badge next to its status. The details of the selected row say which
game recognizes it, with its achievements and points (see [the simulation table](simulation-table.md)). The log gives,
for each DAT, the number of files recognized and not recognized, then the date of the data. It warns when the data is
more than 30 days old, when the system of a DAT was not downloaded, or when no data was.

### Covered DATs

Only the **No-Intro DATs** of the following platforms are compared. Each one is compared with the RetroAchievements
systems of its platform alone: a Master System ROM is never recognized by an MSX game that would have the same hash.

* Nintendo: NES, Famicom Disk System, Super Nintendo, Nintendo 64, Game Boy, Game Boy Color, Game Boy Advance,
  Virtual Boy, Pokémon Mini;
* Sega: Mega Drive, Master System, Game Gear, SG-1000, 32X;
* NEC: PC Engine and SuperGrafx;
* SNK: Neo Geo Pocket and Neo Geo Pocket Color; Bandai: WonderSwan and WonderSwan Color;
* Atari: 2600, 7800, Lynx, Jaguar;
* ColecoVision, Intellivision, Vectrex, Odyssey 2, Mega Duck, Channel F, Supervision, MSX and MSX2.

A file with a header is compared on its data after the header, as RetroAchievements does: NES, Famicom Disk System,
Atari 7800, Lynx, Super Nintendo or PC Engine with 512 extra bytes. A Nintendo 64 ROM is compared in the byte order of
RetroAchievements, whatever its own. A file is only compared when identified by its content with a game of the DAT:
neither a file recognized by its name alone, nor a patched version, nor an unmatched file.

Not covered, and their files stay without a result (neither the criterion nor the filter act on them):

* the TOSEC DATs, even of a platform RetroAchievements knows (MSX, Amstrad CPC): their dumps are rarely those of the
  reference of RetroAchievements, and a "not recognized" would mislead;
* the Redump DATs and the other optical media, the Nintendo DS, the GameCube, the Wii and the PSP, which
  RetroAchievements identifies otherwise than by the hash of the file;
* the computers on floppy disks (Amstrad CPC, Apple II, PC-8801), which RetroAchievements hashes disk by disk;
* the MAME sets and software lists.

### Games the filter removes

**Only versions recognized by RetroAchievements** keeps only the games that have achievements. They are a minority of
the games of a No-Intro DAT, which also holds hacks, prototypes, games without achievements and the releases of other
regions: in the Game Boy DAT, about 470 recognized releases out of 2,000.

The headerless No-Intro DATs recognize 96 to 100 % of the games of RetroAchievements. The others are mostly Japanese
games whose achievements RetroAchievements made on a patched translation (*Bahamut Lagoon*, *Emerald Dragon*, *Shining
Force Gaiden*), Satellaview games and 64DD games. No No-Intro release of these games is recognized: the filter removes
them from the sort, which is right (none would trigger achievements). To keep them, leave the filter unchecked and let
the criterion choose.

## MAME machines

With the MAME convention, the **MAME machines** frame is shown at the top of the page, in the colours of the MAME badge
of the *Collection* step, above the No-Intro / Redump settings that the sets also follow. It sorts the machines out
according to what the MAME DAT says of them; by default, all of them are kept. It shows the essential settings:
**Machines to keep**, then, on the right, **Emulation to keep** and **Complete sets only (ROMs and CHDs present)**.

The finer filters are under **Refine**, in a row of buttons that each open a panel over the page:

* **Cabinet** and **Controls**: the [cabinet](#cabinet-and-controls);
* **Categories**: the [categories](#categories);
* **Ratings** and **Size**: [Ratings and size](#ratings-and-size).

Each button says what it excludes: *Cabinet: any* without restriction, the restriction itself when there is only one
(*Cabinet: vertical screen*), otherwise their number (*Cabinet: 3 restrictions*). It turns bold while it excludes
machines, and its tooltip names all its restrictions.

**Machines to keep**:

| Option | Unchecked, excludes |
|---|---|
| **BIOS** | The BIOS sets (`neogeo`, `pgm`...). A *non-merged* set already holds the ROMs of its BIOS, but in a *merged* or *split* collection, the games take them from the BIOS set. A BIOS a kept game needs is sorted anyway. |
| **Devices (components)** | The *device* sets, components MAME does not start by themselves but that some games need. A *device* a kept game needs is sorted anyway. |
| **Mechanical machines** | Pinballs, slot machines and other mechanical machines, which MAME only partly emulates. |
| **Machines needing artwork** | The machines MAME only shows properly with an external artwork (*artwork* files installed separately). Almost all of them are mechanical machines; the others are mostly handheld electronic games and fruit machines. |
| **Machines without emulated sound** | The machines whose sound MAME does not emulate. A machine with no sound hardware at all is not concerned. With **Playable**, unchecking this box keeps the playable games with their sound. |
| **Machines with nothing to dump** | Unchecked by default. The machines with no ROM nor disk to dump: consoles that MAME runs without any file, with the software of its lists (`genesis`, `famicom`...), and machines none of whose ROMs was ever dumped. In a *merged* collection, their archive only holds the ROMs of their clones; a filtered DAT, which describes them without any ROM, has nothing to build for them either. |
| **Variants (set 2, alt)** | The variants of a machine: the sets whose description says `set 2` or more, or `alt`. The main set stays. The [dump quality](#dump-quality) settings do not apply to MAME sets. |

**Emulation to keep** keeps the machines according to the status MAME gives their driver, one box per status. Any
combination is possible, for instance only the machines that do not work yet:

| Box | Checked, keeps |
|---|---|
| **Good** | The machines MAME emulates properly (`good` status). |
| **Imperfect** | The playable machines, with flaws in sound, graphics or other features (`imperfect` status). |
| **Preliminary** | The machines whose emulation is incomplete, often unplayable (`preliminary` status). |
| **Playable** | Also, whatever their status, the machines whose core (processors, game logic) is well emulated, even if sound, graphics or another feature is only partly emulated or not at all. A silent game, whose driver is preliminary for lack of sound, is kept. Greyed when the three statuses are checked, as it then changes nothing. |

The three statuses are checked by default. With no status and no playable machines, a sentence warns that only the
machines without a status are kept. The overall driver status is also a [1G1R](languages-regions-1g1r.md) criterion.

**Complete sets only (ROMs and CHDs present)**, under the emulation, only keeps the sets that have all their ROMs and
all their disks, including those they find in the set of their BIOS; the others are excluded. An incomplete set a kept
game needs is sorted anyway.

**Special cases**

* Only the DAT made by `mame -listxml` gives this information (status, sound and artwork): a machine without a status
  (a *device*, or a SabreTools DAT) is always kept.
* The mechanical machines are all preliminary in MAME 0.289: only **Preliminary** keeps them all, and **Playable** a
  few hundred, whose core is well emulated.
* When **Mechanical machines** is checked but no mechanical machine of the DAT has a checked status, a sentence under
  the boxes says so: *No mechanical machine of the DAT has these statuses.* They are then all excluded; check other
  statuses to keep some. The sentence only appears once the whole DAT is read.

### Cabinet and controls

These settings keep the machines that suit a cabinet or a control panel, from what the DAT made by `mame -listxml` says
of their screen and controls. The **Cabinet** button opens the settings of the screen, players and buttons; the
**Controls** button, the list of controls. A value the DAT does not give (a *device*, a SabreTools DAT, a machine whose
controls MAME does not describe yet) never excludes a machine.

| Setting | Effect |
|---|---|
| **Any orientation**, **Horizontal only**, **Vertical only** (drop-down list) | Keeps the machines according to the orientation of their screen: a screen turned by a quarter turn (most shoot'em ups and games of the 1980s) is vertical. |
| **Vector screens** | Unchecked, excludes the machines with a vector screen (Asteroids, Tempest, Star Wars...). |
| **LCD screens (handhelds)** | Unchecked, excludes the electronic games with an LCD screen (Game & Watch, Tiger...). |
| **Players** | Only keeps the machines that accept at least this number of players. |
| **Buttons** | Excludes the machines with a control that has more buttons than your panel. |
| **Controls** | Opens the list of controls: uncheck those your panel lacks (joystick, analog stick, trackball or mouse, spinner, paddle or wheel, pedals, light gun, keyboard, mahjong or gambling panel); the machines that use them are excluded. The button says how many controls are kept (*Controls: 8 out of 9*), and its tooltip names the missing ones. |

The detail panel of the [simulation table](simulation-table.md) describes, under the **MAME set** line, the screen,
players, controls and buttons of the machine.

### Categories

With a [category file](naming-conventions-and-dats.md#machine-categories) chosen in the *Collection* step, the
**Categories** button opens the settings that sort the machines out according to their genre. Without a file, it is
greyed out and shows *Categories: no file*, and its tooltip says where to choose one. A machine the file does not class
is never excluded.

| Setting | Effect |
|---|---|
| **Machines for adults (Mature)** | Unchecked, excludes the machines the file marks `* Mature *`. |
| **Non-arcade machines (consoles, computers...)** | Unchecked, excludes the machines the file does not class as arcade. Only a file that marks the arcade machines (`catlist.ini`) allows it: otherwise, the box is greyed out and a sentence under it says so. With `catver.ini`, uncheck the non-arcade genres instead (`Computer`, `Game Console`, `Handheld`...). |
| **Genres** | List of the genres of the file, under the two boxes: uncheck those whose machines you do not want (`Casino`, `Quiz`, `Computer`...). Its title says how many genres are kept, and its tooltip names the excluded ones. An excluded genre stays in the list even if another file does not have it. **Check all** keeps every genre; **Uncheck all** excludes them all, so that you check again only those you want to keep. The excluded genres are what is saved: a genre a new category file brings is therefore kept. |

### Ratings and size

The **Ratings** button uses the [rating file](naming-conventions-and-dats.md#machine-ratings) chosen in the
*Collection* step; without a file, it is greyed out (*Ratings: no file*) and no machine is excluded for its rating. The
**Size** button opens the size limit, which also works without a rating file, and shows the chosen size (*Size: 64 GB at
most*).

| Setting | Effect |
|---|---|
| **Minimum rating** | Only keeps the machines rated at least at this level: *70 or more* keeps the *Good*, *Very Good* and *Best Games* ranges. An unrated machine is not concerned. |
| **Unrated games** | Unchecked, excludes the machines the file does not rate. |
| **Limit to … GB** | Only keeps what fits in this size, in GB of 10⁹ bytes as on a memory card (64 GB offered). RomSieve keeps the best rated games first, then, at equal rating, the smallest, and leaves out those that no longer fit (reason *Beyond the limit*); a smaller game may still fit afterwards. Each game counts with its CHDs and the sets it needs (BIOS, *devices*, parent of a *split* clone), counted once whatever the number of games that use them. Without a rating file, the smallest come first. |

The size limit applies after the other filters and the 1G1R; a 1G1R choice made by hand in the table must fit in the
limit too. The log gives the size used and the number of sets left out.

## Tips

* Start with the defaults, simulate, then click the **Excluded** chip of the banner to review what was removed and why.
* An option that seems to have no effect may simply concern the other convention: check **Settings for:** and the badge
  of the *Collection* step.
* To keep a single release per game, filters are not enough: enable [1G1R](languages-regions-1g1r.md). All its options
  are in the *Languages and 1G1R* page, including, for TOSEC, the modified releases kept as a fallback and the preferred
  media format.
