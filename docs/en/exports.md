# Exports

The **Export** menu saves what a simulation or a sort found, and what your settings keep of the DAT alone: reports,
DATs, missing ROMs, audit.

It is at the right of the action bar, and each of its entries is enabled only when its export is possible:

* the first entries export the results of the last run: they need a simulation or a sort;
* the last two, under a line, only need the DAT: they are enabled as soon as a DAT file is chosen.

The menu itself is enabled when at least one of them is. No export is ever written over the DAT read: choosing its file
as the target is refused, so that the DAT stays whole.

![The Export menu, before any simulation](../images/export_menu.png)

## Report (JSON, CSV)...

Saves the result of the last run:

* **JSON** (`.json`): every file with its status, reason, title, checksum and target path, plus the statistics;
  suited to scripts and archiving.
* **CSV** (`.csv`): the same table, to open in a spreadsheet.

What each line names:

* Each file a DAT knows also names its DAT (`dat` field, last column of the CSV), with a single DAT as with a
  [lot of DATs](#lot-of-dats). With a lot, the JSON also details what was found of each DAT.
* A [patched version](patches.md) names its patch, its format and its original ROM: `patch`, `patch_format` and
  `patched_from` fields of the JSON, three last columns of the CSV. These columns are only present when the run has
  patched versions.
* A game on disc patched by several patches gives them all in the same field, separated by ` | `, in the same order
  for the three.

## DAT of your collection...

Generates a DAT file listing the ROMs of your source the last run **kept**. Other ROM managers can then check your
sorted collection. Two formats are offered:

* **Logiqx XML** (`.xml`), the most widely supported format;
* **ClrMamePro** (`.dat`).

The entry is available once at least one file is kept. What the DAT holds:

* A file identified by the DAT takes its size and checksums from the DAT, without being read again. The checksums of
  the other files are computed while exporting.
* A patched version is written as a file not identified, in a game named after it, with its own checksums. They are
  those of the file the sort wrote or, after a simulation, those of the result of the patch, applied again to a
  temporary file.
* With a MAME DAT, each kept set is written as its machine in the DAT (ROMs, disks, parent and BIOS), without reading
  the archives. A merged set is written with the clones whose ROMs its archive holds.

The message at the end counts the files of the DAT as a ROM manager does: a ROM that MAME lists several times in a
machine under the same name counts once. While the export runs, a progress bar shows the files already written, and
**Stop export** stops it without writing anything.

The DAT follows the check boxes of the table. While some games are unchecked
([Sorting part of the simulation](simulation-table.md#sorting-part-of-the-simulation)), it only describes the checked
games and the MAME sets they need: the same files as **Sort Selection** would write. With every game checked, it
describes the whole simulation.

## Miss List (TXT, CSV, fixdat)...

Lists the ROMs of the DAT that are **missing** from your collection. It requires a DAT and a finished run. Three
formats are offered:

* **Text** (`.txt`): a short header (DAT name and version, counts) then one missing ROM name per line;
* **CSV** (`.csv`): to open in a spreadsheet;
* **Fixdat Logiqx XML** (`.xml`): a standard DAT holding only the missing ROMs, grouped by game with their parent /
  clone relations. Load it in another ROM manager to look for exactly what you lack.

ROMs of games recognized only by the name of a CHD (see
[Naming conventions and DAT files](naming-conventions-and-dats.md#chd-files)) are neither found nor missing: they are
not listed.

## Filtered DAT of the catalog (no source)...

Generates the DAT of the games of the **catalog** (the DAT file chosen at the Collection step) that your settings keep,
**without a simulation and without reading the source**. Load the result in a ROM manager to build or check a
collection of the games you want only: RomSieve itself never rebuilds a set.

The settings are applied to the games of the DAT as they would be to a complete collection named after it. They are
the filters, the languages and countries, the 1G1R and, for MAME, the machine filters, the categories, the ratings and
the volume.

The two DAT exports describe different things:

| | DAT of your collection | Filtered DAT of the catalog |
|---|---|---|
| Needs | A finished run | A DAT file |
| Describes | The files of your collection that the run kept (the checked games only, if some are unchecked) | The games of the DAT your settings would keep |
| 1G1R winner | The best version among those you have | The best version in the DAT |

With the same settings and a complete collection, both keep the same games. Otherwise they differ: the same settings do
not choose among the same versions.

* For instance, with the priorities FR, then EU, then US, and a source that only holds *Zelda (USA)*. The DAT of your
  collection names *Zelda (USA)*, and the filtered DAT of the catalog *Zelda (France)*, which you do not have.
* A game missing from your source is only in the latter.
* The filtered DAT of the catalog thus describes the collection to reach, to load in a ROM manager, and the DAT of your
  collection what you have.

A few settings have no effect on the filtered DAT of the catalog:

* **Complete sets only**, the borrowing of clean disks and the "complete multi-disk set" criterion: every game of the
  catalog is complete.
* The checks made on files (SHA-1, copier headers, CHDs read) and the manual 1G1R choices of the results table.
* **Volume** (MAME): the size of a set is that of its ROMs as the DAT gives them, before compression. Its CHDs count
  for nothing, the DAT not giving their size.

What the DAT written holds:

* Each game is written whole, with all its ROMs (and the tracks of a disc).
* A MAME set is written as its machine of the DAT, like a non-merged set: the sets it needs (devices whose ROMs it does
  not list) are kept with it.
* A relation to a game left out (the parent of a kept clone, the BIOS of a kept game) is removed, the game then
  standing alone.
* The header of the DAT keeps its name, followed by " (RomSieve)", and its version.

The format follows the extension chosen:

* `.xml` for Logiqx XML;
* `.dat` for ClrMamePro;
* `.txt` for the [list of the names of its games](#list-of-the-names-of-the-games).

The DATs of a lot and those of MAME software lists are written into a folder: see below. The footer shows the step
under way, and **Stop export** stops it without writing anything. When the settings keep no game, no file is written.

### List of the names of the games

Choose the file type **Game Name List (*.txt)** to write, instead of the DAT, the names of the games it would hold, one
per line: the same games, chosen the same way. The list is meant for a script that compares it with the files of a
collection, to find the games missing and those that do not belong there.

* Each line is the name of a game as the DAT gives it. It is also the name of its file without its extension in a
  No-Intro, Redump or TOSEC set: `Tetris (World) (Rev 1)` for `Tetris (World) (Rev 1).gb` or `.zip`.
* A MAME set or software is named by its short name (`sf2`), as its archive.
* A game of several discs has a name per disc, as in the DAT. A script that compares the list with a collection sorted
  into multi-disk subfolders or playlists has to look in them.
* The names are sorted by code point without case, then with case, so that two lists compare line by line.
* The file is in UTF-8 without a byte order mark, each line ended by the line break of the system. A batch file (cmd)
  that reads names with accents or in other scripts runs `chcp 65001` first.

With a lot of DATs or MAME software lists, RomSieve first asks whether to write **Filtered DATs** or **Lists of names
(.txt)**, then asks for the folder.

* A list per DAT or per software list is written at its root, named as its DAT with `.txt` (`Nintendo - Game Boy
  (RomSieve).txt`, `megadriv.txt`).
* When the folder already holds `.txt` files, RomSieve names them and asks before writing: each list replaces the file
  of its name.
* The DATs of the folder are left alone.

To know why each game is kept or left out, the [audit of the catalog](#audit-of-the-catalog-no-source) makes the same
choice and shows it game by game.

**Special cases**

With a lot of DATs, the audit also tells which games share their ROMs with other DATs of the lot. A sort only writes
such a file with the first DAT of the lot that knows it. The DAT of your collection, even a complete one, may therefore
differ on these games from the filtered DAT of the catalog.

## Audit of the catalog (no source)...

Shows what your settings do with each game of the **catalog**, without reading the source nor writing any file: the
same choices as the filtered DAT of the catalog (previous section), but game by game, with their reasons. It serves to
review your settings before a sort: check the 1G1R choices, see which games a filter leaves out, find the duplicates
of a pack of DATs.

The entry is available as soon as a DAT is chosen at the Collection step, without a simulation.

![The audit of the catalog](../images/catalog_audit.png)

The window starts the audit when it opens, with the settings of the moment: filters, languages and countries, 1G1R,
DATs checked in **Choose DATs…**. The 1G1R choices made by hand in the table do not count. The footer shows its
progress, DAT by DAT for a lot; **Stop** interrupts it, and so does closing the window.

Once the audit is done, the window shows:

* **At the top**, the summary:
  * DATs, games, kept, excluded and duplicates;
  * for a lot, the ROMs shared between DATs, the games a sort would put in another DAT and those split between two
    DATs;
  * then the 1G1R anomalies: winners from several editions, or two winners for the same disk.

  When 1G1R is turned off, or no priority language or country is chosen, it decides nothing, and the line says why.
* **On the left**, **All DATs**, then each DAT with its games kept out of its games. ⇄ marks a DAT whose games share
  ROMs with other DATs of the lot, ⚠ a DAT with anomalies. The path of the DAT is in the tooltip.
* **On the right**, the games of the DAT chosen: their status (in the colors of the simulation table), the reason, the
  1G1R criterion that decided, the DAT and what the other DATs of the lot do with it.
  * The list on the right of the search (**All games**, **Kept**, **Excluded**, **1G1R duplicates**, **ROMs shared
    with other DATs**, **Put in another DAT**, **1G1R anomalies**) keeps only those games.
  * The search covers the name of the game, its DAT, its winner, the other DATs and games that hold its ROMs, and the
    reason, like the search of the table.
* **At the bottom**, the detail of the game selected:
  * status and full reason;
  * game key (two games of the same key are decided between by 1G1R);
  * number and size of its ROMs;
  * other DATs that know them, and DAT a sort would write its files with;
  * other games of the same DAT that hold its ROMs;
  * anomaly.

**Audit again** reads the settings again. **Export the report…** writes the audit shown, without making it again:

* as CSV, one line per game;
* or as JSON, detailed, with the shared ROMs and the anomalies.

It is the same report as the `romsieve-cli audit` command. The [Command line](command-line.md#options-of-audit) page
describes each field, and the rules of the [duplicates between DATs](command-line.md#duplicates-between-dats) and of
the [anomalies](command-line.md#1g1r-anomalies). The outcome of the export is shown in the footer of the window.

The audit checks neither the identification of the files nor the transfers: for those, run a simulation on your
collection. It keeps every game in memory: a complete TOSEC pack (more than 4,000 DATs, a million games) takes about a
minute and 1 GB. Uncheck DATs in **Choose DATs…** for a lighter audit.

## Files to download from a torrent (no source)

Choosing the files of a torrent before downloading them has its own page: [Torrents](torrents.md). While a torrent
is open, the **Export** menu also offers **Torrent Report (CSV)...**, which writes what becomes of each file of the
torrent: see [The games of the torrent in the table](torrents.md#the-games-of-the-torrent-in-the-table).

## MAME software lists

With [MAME software lists](naming-conventions-and-dats.md#mame-software-lists), one list or a folder of lists, the DAT
of your collection and the filtered DAT of the catalog ask for a **folder**, not a file. A DAT per list is written at
its root, named after the list (`megadriv.xml`, `gamegear.xml`...), as MAME looks for them.

The header of each DAT holds the name of the list alone. A ROM manager may indeed name the folder of a DAT after its
header, and MAME only finds the software of a list in the folder of that name.

* When the lists come from MAME's own files (its `hash` folder, or the output of `mame -getsoftlist`), the DATs are
  written as **MAME software lists**, the format MAME reads in its `hash` folder:
  * each software kept is copied as it is from the file of MAME, with its parts, data areas and features;
  * a clone whose parent is left out loses its `cloneof`;
  * the folder can be given to MAME as its `hashpath`.
* Otherwise (SabreTools DATs), they are written in Logiqx XML. The ClrMamePro format is not offered for the lists: it
  would lose what MAME needs.
* When the folder already holds DATs, RomSieve names them and asks before writing: the DAT of each exported list
  replaces the one of the same name, and the others stay.
* After the export, the journal names the DATs of the folder that the export did not replace. A ROM manager that reads
  the folder reads them too: remove those of the lists you no longer want.
* RomSieve never writes over the files the lists were read from: choose another folder than MAME's `hash` folder.
* The fixdat (**Miss List (TXT, CSV, fixdat)...**, `.xml`) is written as a fixdat per list that lacks something, named
  `fixDat_<list>.xml`, into the folder of the file you choose.
* The Miss List names each software with its list (`gamegear/shinobi`).

## Lot of DATs

With a [lot of DATs](naming-conventions-and-dats.md#several-dats), the DAT of your collection, the filtered DAT of the
catalog and the fixdat ask for a **folder**. A DAT per DAT of the lot is written at its root, even when the lot is read
with its subfolders, named after its header:

* `Nintendo - Game Boy (Filtered).xml` for the DAT of your collection;
* `Nintendo - Game Boy (RomSieve).xml` for the filtered DAT of the catalog;
* `fixDat_Nintendo - Game Boy.xml` for the fixdat.

Each DAT keeps the format of the one it describes (Logiqx XML or ClrMamePro); the fixdat is always written in Logiqx
XML.

* The DAT of your collection only holds the DATs with a file kept, the filtered DAT of the catalog those with a game
  kept.
* The Miss List and the fixdat only list the DATs with ROMs missing and at least a game found. A complete DAT has
  nothing to list, and the list of a DAT none of whose games is in the source would be the whole DAT. The log counts
  the DATs so left out.
* The text Miss List has a section per DAT, the CSV Miss List a `dat` column.
* RomSieve refuses to write these DATs into the folder of the lot or one of its subfolders: the next sort would read
  them as DATs of the lot.
* The filtered DAT of the catalog reads, chooses and writes the DATs of the lot one after the other, without keeping
  them all in memory. The files only take their names at the end, so a stopped export writes nothing.

## From the command line

The [command line](command-line.md) writes the same exports:

* `romsieve-cli run` writes the report, the Miss List and the fixdat with `--report`, `--miss-list` and `--fixdat`;
* `romsieve-cli dat --output <file>` writes the filtered DAT of the catalog (a folder for a lot or MAME software
  lists), or the list of the names of its games with a `.txt` file (`--names` for a folder);
* `romsieve-cli audit --output <file>` writes the audit report of the catalog;
* `romsieve-cli torrent --torrent <file>` chooses the files of a torrent to download.
