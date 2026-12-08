# Destination and transfers

Everything on this page is set in the **Output** step, in four frames: **Destination** (the folder, and what to do
when it is not empty), **Writing the files** (mode, conflicts, verification, single-game archives), **Multi-disk
games** (subfolder, playlist) and **Directory tree** (layout and [frontend](#for-a-frontend), pattern, folder of the
patched versions, articles, folders of the DATs of a lot, preview). The cross at the end of the destination field
empties it.

![The Output step](../images/output_settings.png)

## Folder pattern

The **Pattern** describes the folders created for each game, with variables in braces. For instance, with
`{publisher}/{year}/{title}/`, the file `Another World (1991)(Delphine)(FR)[!].adf` goes to
`Delphine/1991/Another World/`.

Type the pattern in the field, or use the two menus under it:

* **Insert Variable** inserts a variable at the caret (at the end, as a new folder, if you have not clicked in the
  field). The variables of every convention come first; those of TOSEC names (publisher, year, chipset...) follow, then
  those of the MAME categories (genre, category), then that of the DAT. All stay in the menu: those without a value with
  the current convention are greyed out, and their tooltip says when they apply (the TOSEC variables when the convention
  is TOSEC or not known yet, or a TOSEC DAT of a lot is checked, those of the categories with MAME, that of the DAT as
  soon as a DAT is chosen).
* **Presets** replaces the pattern with a ready-made one:

| Preset | Pattern | Suits |
|---|---|---|
| **Publisher / Year / Title (TOSEC)** | `{publisher}/{year}/{title}/` | TOSEC collections |
| **Country / Title (No-Intro, Redump)** | `{country}/{title}/` | Consoles sorted by region |
| **Letter / Title** | `{letter}/{title}/` | Alphabetical folders |
| **Chipset / Letter / Title (Amiga)** | `{chipset}/{letter}/{title}/` | A folder per Amiga (AGA, OCS-AGA, OCS-ECS) |

Choosing a preset goes back to **In folders, from the pattern** if **All at the root** was chosen (see below).

Under the pattern, the **Patched versions** field, with menus of its own, places the patched versions of a
[folder of the patches](patches.md): empty, next to their original ROM; otherwise, in the folders it describes, from the
root of the destination, even with **All at the root** (see
[A folder for the patched versions](patches.md#a-folder-for-the-patched-versions)). It is greyed out without a folder of
the patches.

### Live preview

At the bottom of the *Directory tree* frame, the preview shows where the sort would write three files with the current options: destination,
folders and file name (a `.zip` archive in ZIP mode). It is refreshed as you type, and when the source, the convention,
the DAT, the destination, the mode or the options below change.

* The files are the first ones of the source whose name follows the convention. Only their names are read: no CRC is
  computed and no archive is opened. An archive is therefore shown under its own name.
* Without a source, or when none of its first files follows the convention, the preview shows built-in examples of the
  convention, captioned **Examples**.
* With a DAT, the sort names a file identified by the DAT after the DAT entry: the preview, which reads no CRC, keeps
  the source name.
* With a [lot of DATs](naming-conventions-and-dats.md#several-dats), the examples go into the folder of the first DAT
  checked of their convention, as its files would.
* With a [frontend](#for-a-frontend) and a DAT, the examples go into the folder of the platform of that DAT.
* With a [folder of the patches](patches.md), a line shows, in place of the third example, where a patched version of
  the first one would go (*Patched version: …*), from the **Patched versions** field.

The preview warns about a pattern that would not do what it says: an unknown variable (the sort drops it), a brace
without its pair (it would stay in the folder name), or a pattern that writes into `_unmatched`, the folder of the
non-conforming files. It also reports a folder of the patched versions that is refused, and says why.

A pattern whose first folder is `_purged` or `.romsieve` is **refused**: these names are reserved to the
[quarantine of the purges and to the marker](safety-and-undo.md) of the destination, and emptying the quarantine would
delete what the sort wrote there. The preview reports it, a line says so under the **Output** step (*Pattern refused*),
and both the simulation and the sort are refused (code 3 on the command line). With **All at the root**, the pattern is
not used, and not refused.

### Variables

| Variable | Content | Example |
|---|---|---|
| `{title}` | Title, without technical tags | `Another World` |
| `{letter}` | First letter of the title (`#` for digits and symbols) | `A` |
| `{country}` | Country or region, as written in the name | `FR`, `Europe` |
| `{language}` | Language, as written in the name; otherwise the language of its country (a TOSEC name such as `(FR)` omits it) | `fr`, `M3` |
| `{version}` | Version or revision | `v1.1` |
| `{publisher}` | Publisher (TOSEC) | `Delphine` |
| `{year}` | Year of release (TOSEC) | `1991` |
| `{system}` | System or computer model (TOSEC) | `A500` |
| `{chipset}` | Chipset an Amiga release needs (TOSEC): `AGA` (AGA only), `OCS-AGA` (both, or fixed for AGA), `OCS-ECS` (anything else, a name without a mark included) | `AGA` |
| `{video}` | Video standard (TOSEC) | `PAL` |
| `{dump_status}` | Dump status (TOSEC) | `Verified`, `Clean`, `Cracked`, `BadDump` |
| `{genre}` | Genre of the machine, from the [category file](naming-conventions-and-dats.md#machine-categories) (MAME) | `Shooter` |
| `{category}` | Genre and subgenre of the machine (MAME) | `Shooter - Flying Vertical` |
| `{dat}` | Header name of the DAT of the file: the DAT chosen, or the DAT of the lot it is sorted with | `Nintendo - Game Boy` |
| `{origin_folder}` | Patched versions only: the whole folder of the original ROM (folder of its DAT in a lot, then folders of the pattern) | `Nintendo - Game Boy/Tetris` |
| `{dat_folder}` | Patched versions only: the folder of the DAT of the original ROM in a lot, none for a single DAT; with a [frontend](#for-a-frontend), the folder of its platform | `Nintendo - Game Boy`, `gb` |

An unknown value gives `Unknown` (empty for `{version}`). The names are cleaned of the characters forbidden by Windows
or Linux, and very long paths are supported on Windows. The first folder under the destination is never `_purged` nor
`.romsieve`: a value that would give them (a game titled `_purged` under `{title}`, a DAT of a lot named so) takes a
final `_` (`_purged_`).

### Output at the root

The **Layout** line, at the top of the *Directory tree* frame, offers two choices: **In folders, from the pattern** (the
default) or **All at the root (no subfolders)**, which puts every file at the root of the destination. It is an option
of its own: the pattern stays in its field, greyed with **Insert Variable**, and is used again when you go back to the
folders or choose a preset. A sentence under the two choices recalls it, and says that the folder of the patched
versions still applies. **Restore leading articles** stays active, as it
also applies to the subfolder of a multi-disk game. A multi-disk game still gets its subfolder if **One subfolder per game** (*Multi-disk games* frame) is checked.

A software of a [MAME software list](naming-conventions-and-dats.md#mame-software-lists) always goes into the folder of
its list, where MAME looks for it: with **All at the root**, `megadriv/sonic.zip` under the destination; with a
pattern, its folders come above that of the list.

### A folder per DAT

With a [lot of DATs](naming-conventions-and-dats.md#several-dats), two boxes next to **Restore leading articles** keep
the files of each DAT apart:

* **A folder per DAT** (checked by default): the files of each DAT go into a folder named after it, above the folders of
  the pattern. With `{title}`, `Tetris (World).gb` goes into `Nintendo - Game Boy/Tetris/`. Unchecked, every DAT shares
  the same folders: the `{dat}` variable then places the DAT elsewhere in the pattern, and two files of different DATs
  that aim at the same target follow the [conflict](#conflicts) rule.
* **Mirror the folders of the DATs**: the folder of each DAT goes under the folders of its path in the folder or the
  archive of DATs, as in the pack (`TOSEC/Commodore/Amiga/Commodore Amiga - Games - [ADF]/...`). Only with a folder per
  DAT, and for the DATs kept in subfolders (`--dir-dat-mirror` on the command line).

Both boxes are greyed out with a DAT file or an archive of a single DAT: a single DAT never gets a folder of its own,
and its output does not change. They are too with a [frontend](#for-a-frontend), which puts each DAT into the folder of
its platform.
The `_unmatched` folder of the non-conforming files stays at the root of the destination.

### Related options

* **Restore leading articles**, under the pattern and the folder of the patched versions: `Legend of Zelda, The`
  becomes `The Legend of Zelda` in the folder names. An article that TOSEC puts at the end of the whole title, after a
  subtitle that already has its own, goes back to the front: `Question of Scruples - The Computer Edition, A` becomes
  `A Question of Scruples - The Computer Edition`.

The **Multi-disk games** frame, next to *Writing the files*:

* **One subfolder per game**: the disks of a multi-disk game go to a subfolder named after it.
* **One .m3u playlist per game**: writes a playlist listing the disks of a multi-disk game, so that emulators and
  frontends (RetroArch, Batocera, Recalbox...) can swap them. Each side of a disk is an image of its own
  (`Disk 1 of 2 Side A`, `Disk 1 of 2 Side B`): the playlist lists them all, in the order of the disks then of the
  sides. Its name keeps neither the disk, nor the side, nor the label of a disk (`(Boot)` in
  `Game (1988)(Publisher)(Disk 1 of 2 Side A)(Boot).d64`): `Game (1988)(Publisher).m3u`. **Placement**, indented just
  below, chooses where it goes:
  * *Parent folder (recommended)*: the playlist sits next to the game folder (recommended for frontends);
  * *Parent folder with hidden subfolder (.\*)*: the game folder starts with a dot, so that frontends only show the
    playlist;
  * *Inside game subfolder*: the playlist sits with the disks;
  * *In a folder named after it (ES-DE)*: the game subfolder takes the name of its playlist (`Game (USA).m3u/`), which
    goes there with the disks: ES-DE reads that folder as a single game.
* **One folder per disc game**: each game on a disc image (`.cue` and its tracks, `.gdi`, `.ccd`, `.chd`, `.iso`...)
  goes into a folder named after its title, even with a single disk, as the CD cores of MiSTer require. Cartridges,
  floppies and MAME sets do not change.

## For a frontend

The **Frontend** list, at the end of the **Layout** line, organizes the destination for a frontend to read it as it is:
each DAT goes into the folder this frontend gives its platform, under the name it expects, above the chosen layout. The
destination is then the `roms/` folder of the frontend (`games/` for MiSTer). A lot of No-Intro and Redump DATs sorted
in one pass thus gives that folder directly.

| Frontend | Game Boy | Mega Drive | Mega-CD | PlayStation | Amiga (OCS / AGA) |
|---|---|---|---|---|---|
| **Batocera** | `gb` | `megadrive` | `megacd` | `psx` | `amiga500` / `amiga1200` |
| **RetroPie** | `gb` | `megadrive` | `segacd` | `psx` | `amiga` |
| **ES-DE** | `gb` | `megadrive` | `segacd` | `psx` | `amiga` / `amiga1200` |
| **Recalbox** | `gb` | `megadrive` | `segacd` | `psx` | `amiga600` / `amiga1200` |
| **MiSTer** | `GAMEBOY` | `MegaDrive` | `MegaCD` | `PSX` | `Amiga500` |

* RomSieve knows more than a hundred platforms, read from the files of each frontend (and, for MiSTer, from the folders
  its update scripts create and the documentation of its cores). It recognizes a No-Intro or Redump DAT by its header
  name, variants and formats included (`Nintendo - Game Boy (Private)`, `(Headered)`, `(Parent-Clone)`,
  `Atari - Atari 7800 (A78)`, `Atari - Atari Lynx (LYX)`...), and a TOSEC DAT by its system
  (`Commodore Amiga - Games - [ADF]` is an Amiga DAT).
* For MiSTer, RomSieve also knows the computers and the small consoles that have a core (`Apple-II`, `BBCMicro`, `C16`,
  `PC8801`, `ChannelF`...). A core that runs several systems gets all their DATs: the Dragon goes into `CoCo2`, the
  Famicom Disk System into `NES`, every MSX (MSX, MSX2, MSX2+, turbo R) into `MSX`. The other frontends keep the
  [name of the DAT](#falling-back-on-the-name-of-the-dat) for these systems.
* An Amiga release that needs an AGA Amiga (`(AGA)`, `(A1200)`) goes into the folder of the AGA Amigas of the frontend,
  the others into that of the OCS / ECS Amigas.
* A DAT of MAME machines goes into `mame` (`arcade` for RetroPie), a FinalBurn Neo arcade DAT into `fbneo` (`fba` for
  RetroPie).
* A folder already at the root of the destination whose name only differs by case (`GameBoy` for `GAMEBOY`) is taken
  as it is.
* The [live preview](#live-preview) shows the folder of the platform of its examples, as the sort does.

### Falling back on the name of the DAT

A DAT RomSieve does not know, or whose platform has no folder with this frontend (the Nintendo DS under MiSTer), keeps
its name as folder, as with **A folder per DAT**; the log says so, once per DAT. Without a DAT, no platform is known:
the files go where the layout puts them, and the log says so. The `_unmatched` folder stays at the root of the
destination, and a software of a MAME list stays in the folder of its list.

### Recommended settings

Choosing a frontend offers the output settings it reads best, in a question that only lists what would change:

| Frontend | Layout | One subfolder per game | One .m3u playlist per game | Placement | One folder per disc game |
|---|---|---|---|---|---|
| **Batocera**, **Recalbox** | All at the root | no | yes | | no |
| **RetroPie** | All at the root | yes | yes | Parent folder with hidden subfolder (.\*) | no |
| **ES-DE** | All at the root | yes | yes | In a folder named after it (ES-DE) | no |
| **MiSTer** | unchanged | yes | no | | yes |

* Batocera and Recalbox hide the disks a playlist names when they are in its folder: the disks stay next to their
  playlist, and the game only shows once.
* The EmulationStation of RetroPie skips the folders whose name starts with a dot: the disks go into `.Game/`, the
  playlist next to it.
* ES-DE reads a folder named as a playlist (`Game (USA).m3u/`) as a single game: the disks and the playlist go there.
* MiSTer reads no playlist: it swaps disks among the files of a folder, names the memory card of a PlayStation game
  after its folder, and its CD cores want each disc game in a folder of its own. Under the folder of the system, the
  layout stays yours.

Refusing keeps the chosen frontend and your settings. The pattern, the filters, the languages, the 1G1R and the
transfer mode are never touched. Nothing is asked when the settings or a profile are loaded.

### Frontend and lot of DATs

With a [lot of DATs](naming-conventions-and-dats.md#several-dats), each DAT goes into the folder of its platform, in
place of its own folder: **A folder per DAT** and **Mirror the folders of the DATs** are greyed out. Several DATs of one
platform (`Nintendo - Game Boy` and `Nintendo - Game Boy (Private)`, or a No-Intro and a TOSEC DAT of one system) share
its folder: two files that aim at the same target follow the [conflict](#conflicts) rule. The 1G1R is still computed DAT
by DAT: a game present in two of these DATs may be written twice, unless **1G1R across the DATs of a platform** is
checked, beside the **Frontend** list (active with a lot of DATs and a frontend). Each DAT then keeps its 1G1R, and a game
that several DATs of one platform and one convention keep is written once, with the best version by the order of the
1G1R criteria: the CAS, DSK and ROM DATs of the MSX, or the genre DATs of the C64, no longer write a game two or three
times in `MSX` or `C64`. The **Preferred media type** criterion chooses between the formats (*Cartridges* to keep the ROM
version), a winner forced by hand wins, and the versions set aside say so in the table ("retained with the DAT …"). DATs
of different conventions (a No-Intro and a TOSEC DAT of one system) each keep their games. The filtered DAT of the
catalog and the audit of the catalog still describe each DAT for itself. Two different games of the same title never share
the folder of a game (multi-disk, or disc game): each takes its year and its publisher there, or else its country
(`Boom (1991)(Brainstorm)/` and `Boom (1996)(Comgame)/`), then a number if they are not enough, and the log names these
folders. The versions of one game, kept without 1G1R, stay together. The log names, once per folder, the DATs it gathers.
In the **DATs of the lot** window, each line shows on the right the folder of its DAT (`→ gb`); a DAT that keeps its
name is in a warning colour, and its tooltip says why.

### Frontend and archives

A frontend does not read archives everywhere: Batocera and RetroPie read no `.zip` for the PlayStation, MiSTer never
reads a CD image in an archive, nor any `.7z`. In **ZIP** mode, or with **Preserve single-game archives**, the
simulation warns once per DAT when the frontend does not read the archives written into the folder of its platform.
Nothing is refused: your emulator may be set up otherwise.

Likewise, for MiSTer, RomSieve knows the formats the core of each computer (and of a few consoles) loads: the
simulation warns once per DAT and extension when a file written is not one of them, for instance a `.p00` or a `.z64`
in `C64`, an `.a2r` in `Apple-II`, an `.sp` in `Spectrum`. In **ZIP** mode, the format of the file inside the archive
counts. Leave these DATs out in the window of the DATs of the lot, or convert their files.

### What the frontend does not do

* It does not choose the version of the MAME sets, which each frontend expects precisely, and does not place the BIOS.
* It writes neither metadata (`gamelist.xml`) nor RetroArch playlists (`.lpl`).
* The arcade of MiSTer (`.mra` files, `games/mame` folder) follows its own layout, installed by its scripts: a MAME sort
  has no folder there, and keeps the name of its DAT.

## Transfer modes

**Mode** is a list: each entry gives the name of the mode and a sentence saying what it does (its tooltip has the
details), and the sentence of the selected mode stays under the list.

| Mode | What happens | Source | Notes |
|---|---|---|---|
| **Copy** | Files are copied | Unchanged | The safest choice. |
| **Move** | Files are moved | Emptied of the kept files | Instant on the same disk; across disks, copied, written to the disk, then deleted. An inspected archive is never moved: its members are extracted (except when *Preserve single-game archives* is active). |
| **Hard link** | A second name for the same data | Unchanged | No extra space. Same disk only; not on FAT32 / exFAT. An emulator that writes to the file (an ADF floppy in WinUAE, for instance) also changes the one in the source: they are the same data. |
| **Symlink** | A shortcut pointing to the source | Must stay in place | No extra space. On Windows, creating symbolic links may require the Developer Mode or administrator rights. An emulator that writes to the file changes the one in the source. |
| **ZIP** | One ZIP archive per file | Unchanged | A descriptor and its tracks share one archive. |

About the **ZIP** mode: the archives are in the *TorrentZip* format. This format fixes everything that could differ
from one tool to another (order of the files, date, compression, headers): an archive only depends on its content, and
two sorts of the same files give byte-identical archives. A ROM
manager therefore takes them as already in order, without compressing them again, and a shared collection stays the same
from one user to another. Compressing takes longer than copying. With **Verify copied files**, every archive is read
again and its TorrentZip signature checked. A MAME set, which
already is an archive, and its CHDs are copied as they are (see [MAME DATs](naming-conventions-and-dats.md#mame-dats)),
and so is a software of a MAME list.

Files **Excluded** by a filter and **Duplicates** are never written: they stay in the source, even in Move mode.

A patched version (see [Patches](patches.md#transfer-modes)) is written as a copy in every mode, links included, since a
link cannot hold modified data, next to its original ROM or in its
[folder](patches.md#a-folder-for-the-patched-versions); in Move mode, it is written before its original ROM leaves the
source, and in ZIP mode, it has its own archive.
**Non-conforming** files are transferred to `_unmatched/` at the root of the destination.

### Isolate non-conforming files in _unmatched

**Isolate non-conforming files in _unmatched**, below *Preserve single-game archives*, is checked by default. Uncheck
it to leave the non-conforming files in the source: the results still show them as **Non-conforming**, with *left in
the source* in their reason and no target, but the sort does not write them, even in Move mode. They do not count in
the volume written nor in the FAT32 warning, their box in the results cannot be checked, and the log counts them in one
line. The option is saved in the configuration and in the profiles, so the command line follows it too.

### Verify copied files

With **Verify copied files**, below *Conflicts*, every file copied, extracted from an archive or moved to another disk is read again and
its CRC32 is compared with the data read from the source (in ZIP mode, every file of the archive, and the TorrentZip
signature of the archive). On a mismatch (faulty disk, cable, network), the copy is
deleted, the source is kept, and the file is marked in error. Links are not verified. This slows the sort down, since
every file is read twice.

### Preserve single-game archives

**Preserve single-game archives**, next to *Verify copied files*, is unchecked by default. Checked, a source archive
(ZIP, 7z, RAR) is written as it is, instead of having its content extracted, when it holds a single game (one file, or
a descriptor and its tracks) and the sort keeps every file it holds. An archive that holds one more file, such as a
readme or a `.nfo`, has its content extracted, as without the option.

The archive is copied, moved (instantly on the same disk; across disks, copied, then deleted) or linked, according to
the mode: a disc image of several gigabytes is neither decompressed nor compressed again. The option is greyed out in
ZIP mode, which always writes a new TorrentZip archive.

* The archive takes the name of its game, as the DAT names its file (without a DAT, as the archive names it), with its
  own extension: `tetris.7z`, which holds `tetris.gb` identified as `Tetris (World).gb`, becomes `Tetris (World).7z`.
  The files it holds keep their names, even when the DAT gives them others: the archive still holds `tetris.gb`.
* With **Verify copied files**, an archive copied, or moved to another disk, is read again, and its CRC32 is compared
  with that of the source archive.
* The space needed on the destination and the FAT32 warning count the size of the archive, not that of its content.
* The `.m3u` playlist of a multi-disk game lists the archives of its disks. Some emulators open a `.cue` inside a
  `.zip`, but most open none inside a `.7z` or a `.rar`.
* The patched version of a ROM held in a preserved archive is a file of its own, written where the patched versions
  go: the patch reads the ROM inside the archive, which stays intact ([Patches](patches.md)).

## Conflicts

**Conflicts** decides what happens when a file with the same name already exists at the target:

* **Auto-rename (suffix _01)**: the new file becomes `name_01.ext`, `name_02.ext`...
* **Skip**: the existing file is kept and the new one is not written.
* **Overwrite**: the existing file is replaced, once the new one is completely written: if the transfer fails (full
  disk, lost network share, locked file), the existing file is kept. The replaced file is lost: **Undo Last Sort**
  cannot put it back, as the confirmation of the sort reminds you.

A descriptor and its tracks are always resolved together: they all receive the same suffix, and the descriptor is
rewritten to reference the renamed tracks.

An `.m3u` playlist follows the same rule: a playlist already there is kept (**Skip**), joined by a new `name_01.m3u`
(**Auto-rename**) or replaced (**Overwrite**). A playlist in a folder named after it (ES-DE) is never renamed, as its
folder could not follow: with **Auto-rename**, the one already there is kept.

A MAME set and its CHDs are never renamed, nor is a software of a MAME list, since MAME only finds them by their names:
with **Auto-rename**, they are skipped as duplicates.

## A non-empty destination

* With **Add to a non-empty destination** checked, the sort adds its files to the existing content;
  the conflict rule applies.
* Otherwise, RomSieve offers to **purge** the destination first. Nothing is deleted: the previous content is moved to
  `_purged/<date>/` inside the destination, and [undo](safety-and-undo.md) puts it back.
* A [partial sort](simulation-table.md#sorting-part-of-the-simulation) never purges: it always adds to the destination.
