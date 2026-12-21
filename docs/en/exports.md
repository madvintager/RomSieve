# Exports

The **Export** menu, at the right of the action bar, is available after a simulation or a sort, and as soon as a DAT
file is chosen for the filtered DAT and the audit of the catalog. Its first
entries export the results of the last run; the last two, under a line, only need the DAT. Each is enabled only when its export is possible, and the menu itself when at least
one of them is. No export is ever written over the DAT read: choosing its file as the target is refused, so that the
DAT stays whole.

![The Export menu, before any simulation](../images/export_menu.png)

## Report (JSON, CSV)...

Saves the result of the last run:

* **JSON** (`.json`): every file with its status, reason, title, checksum and target path, plus the statistics;
  suited to scripts and archiving.
* **CSV** (`.csv`): the same table, to open in a spreadsheet.

Each file a DAT knows also names its DAT (`dat` field, last column of the CSV), with a single DAT as with a
[lot of DATs](#lot-of-dats); with a lot, the JSON also details what was found of each DAT.

A [patched version](patches.md) names its patch, its format and its original ROM (`patch`, `patch_format` and
`patched_from` fields of the JSON; three last columns of the CSV, only present when the run has patched versions). A
game on disc patched by several patches gives them all in the same field, separated by ` | `, in the same order for the
three.

## DAT of your collection...

Generates a DAT file listing the ROMs of your source the last run **kept**, so that other ROM managers can check
your sorted collection:

* **Logiqx XML** (`.xml`), the most widely supported format;
* **ClrMamePro** (`.dat`).

A file identified by the DAT takes its size and checksums from the DAT, without being read again; the checksums of the
other files are computed while exporting. A patched version is written as a file not identified, in a game named
after it, with its own checksums: those of the file the sort wrote, or, after a simulation, those of the result of the
patch, applied again to a temporary file. With a MAME DAT, each kept set is written as its machine in the DAT (ROMs,
disks, parent and BIOS), without reading the archives; a merged set is written with the clones whose ROMs its archive
holds. The message at the end counts the files of the DAT as a ROM manager does: a ROM that MAME lists several times in
a machine under the same name counts once. While the export runs, a progress bar shows the files already
written, and **Stop export** stops it without writing anything. The entry is available once at least one file is kept.

The DAT follows the check boxes of the table: while some games are unchecked
([Sorting part of the simulation](simulation-table.md#sorting-part-of-the-simulation)), it only describes the checked
games and the MAME sets they need, the same files as **Sort Selection** would write. With every game checked, it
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
**without a simulation and without reading the source**: the filters, the languages and countries, the 1G1R and, for
MAME, the machine filters, the categories, the ratings and the volume are applied to the games of the DAT as they would
be to a complete collection named after it. Load the result in a ROM manager to build
or check a collection of the games you want only: RomSieve itself never rebuilds a set.

The two DAT exports describe different things:

| | DAT of your collection | Filtered DAT of the catalog |
|---|---|---|
| Needs | A finished run | A DAT file |
| Describes | The files of your collection that the run kept (the checked games only, if some are unchecked) | The games of the DAT your settings would keep |
| 1G1R winner | The best version among those you have | The best version in the DAT |

With the same settings and a complete collection, both keep the same games. Otherwise they differ: the same settings do
not choose among the same versions. For instance, with the priorities FR, then EU, then US, and a source that only
holds *Zelda (USA)*, the DAT of your collection names *Zelda (USA)* and the filtered DAT of the catalog *Zelda
(France)*, which you do not have; a game missing from your source is only in the latter. The filtered DAT of the
catalog thus describes the collection to reach, to load in a ROM manager, and the DAT of your collection what you have.
A few settings have no effect on the filtered DAT of the catalog:

* **Complete sets only**, the borrowing of clean disks and the "complete multi-disk set" criterion: every game of the
  catalog is complete.
* The checks made on files (SHA-1, copier headers, CHDs read) and the manual 1G1R choices of the results table.
* **Volume** (MAME): the size of a set is that of its ROMs as the DAT gives them, before compression, and its CHDs
  count for nothing, the DAT not giving their size.

Each game is written whole, with all its ROMs (and the tracks of a disc). A MAME set is written as its machine of the DAT,
like a non-merged set: the sets it needs (devices whose ROMs it does not list) are kept with it. A relation to a game
left out (the parent of a kept clone, the BIOS of a kept game) is removed, the game then standing alone. The header of
the DAT keeps its name, followed by " (RomSieve)", and its version. The format follows the extension chosen: `.xml`
for Logiqx XML, `.dat` for ClrMamePro, `.txt` for the [list of the names of its games](#list-of-the-names-of-the-games)
(the DATs of a lot and those of MAME software lists are written into a folder: see below). The footer shows the step
under way, and **Stop export** stops it without writing anything; when the settings keep no game, no file is written.

### List of the names of the games

Choose the file type **Game Name List (*.txt)** to write, instead of the DAT, the names of the games it would hold, one
per line: the same games, chosen the same way. The list is meant for a script that compares it with the files of a
collection, to find the games missing and those that do not belong there.

* Each line is the name of a game as the DAT gives it, which is also the name of its file without its extension in a
  No-Intro, Redump or TOSEC set: `Tetris (World) (Rev 1)` for `Tetris (World) (Rev 1).gb` or `.zip`. A MAME set or
  software is named by its short name (`sf2`), as its archive. A game of several discs has a name per disc, as in the
  DAT: a script that compares the list with a collection sorted into multi-disk subfolders or playlists has to look in
  them.
* The names are sorted by code point without case, then with case, so that two lists compare line by line. The file is
  in UTF-8 without a byte order mark, each line ended by the line break of the system: a batch file (cmd) that reads
  names with accents or in other scripts runs `chcp 65001` first.
* With a lot of DATs or MAME software lists, RomSieve first asks whether to write **Filtered DATs** or **Lists of names
  (.txt)**, then asks for the folder: a list per DAT or per software list at its root, named as its DAT with `.txt`
  (`Nintendo - Game Boy (RomSieve).txt`, `megadriv.txt`). When the folder already holds `.txt` files, RomSieve names
  them and asks before writing: each list replaces the file of its name. The DATs of the folder are left alone.

To know why each game is kept or left out, the [audit of the catalog](#audit-of-the-catalog-no-source) makes the same
choice and shows it game by game. With a lot of DATs, it also tells which games share their ROMs with other DATs of the
lot. A sort only writes such a file with the first DAT of the lot that knows it, so the DAT of your collection, even a
complete one, may differ on these games from the filtered DAT of the catalog.

## Audit of the catalog (no source)...

Shows what your settings do with each game of the **catalog**, without reading the source nor writing any file: the
same choices as the filtered DAT of the catalog (previous section), but game by game, with their
reasons. It serves to review your settings before a sort: check the 1G1R choices, see which games a filter leaves out,
find the duplicates of a pack of DATs. The entry is available as soon as a DAT is chosen at the Collection step,
without a simulation.

![The audit of the catalog](../images/catalog_audit.png)

The window starts the audit when it opens, with the settings of the moment (filters, languages and countries, 1G1R,
DATs checked in **Choose DATs…**), without the 1G1R choices made by hand in the table. The footer shows its
progress, DAT by DAT for a lot; **Stop** interrupts it, and so does closing the window. Once the audit is done:

* **At the top**, the summary: DATs, games, kept, excluded and duplicates; for a lot, the ROMs shared between DATs, the
  games a sort would put in another DAT and those split between two DATs; then the 1G1R anomalies (winners from
  several editions, or two winners for the same disk). When 1G1R is turned off, or no priority language or country
  is chosen, it decides nothing, and the line says why.
* **On the left**, **All DATs**, then each DAT with its games kept out of its games; ⇄ marks a DAT whose games share
  ROMs with other DATs of the lot, ⚠ a DAT with anomalies. The path of the DAT is in the tooltip.
* **On the right**, the games of the DAT chosen: their status (in the colors of the simulation table), the reason, the
  1G1R criterion that decided, the DAT and what the other DATs of the lot do with it. The list on the right of the search (**All games**,
  **Kept**, **Excluded**, **1G1R duplicates**, **ROMs shared with other DATs**, **Put in another DAT**, **1G1R
  anomalies**) keeps only those games. The search covers the name of the game, its DAT, its winner, the other DATs and games
  that hold its ROMs, and the reason, like the search of the table.
* **At the bottom**, the detail of the game selected: status and full reason, game key (two games of the same key are
  decided between by 1G1R), number and size of its ROMs, other DATs that know them and DAT a sort would write its files
  with, other games of the same DAT that hold its ROMs, anomaly.

**Audit again** reads the settings again. **Export the report…** writes the audit shown, without making it again, as
CSV (one line per game) or JSON (detailed, with the shared ROMs and the anomalies): the same report as the
`romsieve-cli audit` command, whose [Command line](command-line.md#options-of-audit) page describes each field, the
rules of the [duplicates between DATs](command-line.md#duplicates-between-dats) and of the
[anomalies](command-line.md#1g1r-anomalies). The outcome of the export is shown in the footer of the window.

The audit checks neither the identification of the files nor the transfers: for those, run a simulation on your
collection. It keeps every game in memory: a complete TOSEC pack (more than 4,000 DATs, a million games) takes about a
minute and 1 GB; uncheck DATs in **Choose DATs…** for a lighter audit.

## Files to download from a torrent (no source)

RomSieve chooses, among the files of a torrent, those your settings keep, **before downloading them**: out of a torrent that
holds a whole set, one release per game for instance. It shows its games in the
[simulation table](simulation-table.md), as those of an ordinary source: you see why a release wins, you can prefer another one or
leave a game aside, then you give the result to aria2, to another program or to qBittorrent. The choice is made on the
names in the `.torrent` file and on the DAT; RomSieve downloads nothing and does not reach the network, except your
qBittorrent when you ask for it.

![A torrent open, with a release forced and a game unchecked](../images/torrent_table.png)

1. Choose the DAT of the set at the **Collection** step, and your filters, languages and countries as for a sort. Neither a
   source nor a destination is needed.
2. **Open a torrent…**, in the **Source** frame of the **Collection** step, then choose the `.torrent` file. A
   magnet link does not hold the list of the files: the file itself is needed. A torrent that only exists in version 2 of the
   format is refused.
3. Look at the games in the table, and change what does not suit you (see
   [The games of the torrent in the table](#the-games-of-the-torrent-in-the-table)). At the bottom of the window, a sentence
   tells what is to download: the number of files and their size.
4. Click **Download…**, in place of the sort button, and say what becomes of the files: a list (a `.txt` file, in both forms)
   or qBittorrent.
   * **For aria2**: a list to give to [aria2](https://aria2.github.io/), which then only downloads the files chosen:
     `aria2c --input-file="list.txt"`. It names the `.torrent` file by its path: leave that file in its place.
     aria2 saves the files in the folder you run the command from, in a subfolder named after the torrent; to save them
     elsewhere, add `--dir`: `aria2c --dir="D:\Downloads" --input-file="list.txt"`.
   * **Paths**: the path of each file in the torrent, one per line, for you to tick them in another program.
   * **Send to qBittorrent**: checks them in qBittorrent, on this computer or on another one. Nothing is written, and the
     next step is not asked: see [With qBittorrent](#with-qbittorrent).
5. For a list, choose where to write it, then whether to write a **report** next to it (same name, `.csv`).
6. When the torrent holds files that no game of the DAT is named as, but that your settings would keep from their name,
   a window suggests them: keep checked those you want to download (see
   [Files unknown to the DAT](#files-unknown-to-the-dat)), then **Write the list**, or **Continue** to qBittorrent.

Cancelling one of these questions neither writes nor sends anything, and leaves the table as it is. The message at the end
gives the number of files to download and their size, out of those of the torrent, then what is worth a look: files left
out, files the DAT does not know, games the torrent lacks. Its text can be selected, to copy the aria2 command. When there is
no file to download, the message says so, and why.

### The games of the torrent in the table

A row is a game, with all its files of the torrent: the tracks of a disc and its `.sbi` are a single row. Everything the
[simulation table](simulation-table.md) offers is still there, the search, the status chips and the view grouped by game
included.

* **Prefer another release**: right-click its row, then **Keep this version as 1G1R winner** ⭐. It takes the place of the
  release kept. **Restore automatic 1G1R choice for this game** goes back. RomSieve remembers it for the sort of the files
  received: see [Finding these releases again in the sort](#finding-these-releases-again-in-the-sort).
* **Leave a game aside**: uncheck it. **Download…** only takes the checked games. The arrow next to it also offers
  **Download the Whole Simulation…**, whatever is checked, and **Download the Checked Games Shown…**, to only take what a
  search shows.
* **Path in the Torrent** replaces the target path. The **Selected Row Details** panel gives all the files of the game and,
  under **Better version**, the one of the DAT that the torrent lacks.
* A file the DAT does not know, or of another size than the DAT's, is **Unmatched**, with its reason. It cannot be checked in
  the table: the window of the [unknown files](#files-unknown-to-the-dat) suggests those that deserve it.
* **Changing a setting** makes the table outdated and greys **Download…** out, so that what you download is always what you
  see: click **Simulate (Dry-Run)**, which chooses in the same torrent again and keeps your choices.
* The banner counts the files of the torrent. The **Completion** is the share of the ROMs of the DAT it holds, from their
  names, and the **Volume** gives the size of the torrent, then that of the files to download. In the **Export** menu,
  **Torrent Report (CSV)...** writes what becomes of each file, with your choices; the DAT of your collection and the Miss
  List are greyed out, since nothing is on your disk yet.
* **Nothing can be sorted** while the torrent is open. **Close Torrent**, choosing another source or loading a profile with
  another one goes back to your source and empties the table. The open torrent is kept neither in the settings nor in a
  profile.

### Completing your collection

**Compare with My Collection**, above the table, only leaves to download what your collection lacks. RomSieve reads its
files, recognises them with the DAT, then applies your filters and 1G1R to your releases and to those of the torrent
together.

![A torrent compared with a collection: the games already there are no longer to download](../images/torrent_collection.png)

1. Open the torrent, then click **Compare with My Collection** and say where it is: **The sources of the Collection step**,
   **The destination of the Output step**, both, or **Other folders…**. Changing the source closes the torrent: use
   **Other folders…** for a folder that is not a source.
2. Wait for the reading to end. The first one may be long, since the content of each file is checked; the next ones are much
   shorter. Stopping it leaves the table as it is.
3. The banner names the folders compared and counts their whole and incomplete games. Look at the table, then click
   **Download…**.

| Your collection | The torrent | What is downloaded |
|---|---|---|
| does not have it, or only in a release your settings leave out | has one your settings keep | this release |
| has the best release | has the same one, or one not as good | nothing |
| has a release your settings keep | has a better one | nothing, unless you ask for it (see below) |
| has an incomplete game | has it whole | the whole game, with the tracks you already had |
| has one disk of a game on two | has both | the disk you lack |

* **In the table**, a game you have is a **Duplicate**: its box is inactive and it does not count in the volume to download. The
  **Selected Row Details** panel gives its file, under **Your collection**. A release you have and the torrent lacks has its
  own row, next to the other releases of the game. Your other games are not shown.
* **A release better than yours** is not downloaded by itself: a complete collection of another region would be downloaded
  again as a whole. Its row is **Excluded**, and its reason names the release you have. **Also download better versions**, in
  the banner, takes them all. For a single game, force its release with a right click instead.
* **Your games are recognised by their content**, whatever the names of the files, archives included. A CHD or an RVZ is by its
  name only: the details of its row say so.
* **Nothing is modified in these folders**, which are read with their subfolders.
* **The comparison lasts as long as the session**: it goes neither into the settings nor into a profile. Changing a filter or
  opening another torrent does not read your files again, unless the DAT or an identification option has changed. To take
  into account files received or removed since: **Read the collection again**, in the same menu. **Stop comparing** goes
  back to the choice of the torrent alone.

The message at the end counts what you already have, the disks that complete a game and the releases that replace one of
yours. In these last two cases, it asks you to sort the files received **with** your collection: see
[Sorting what was downloaded](#sorting-what-was-downloaded). On the command line:
[`--collection`](command-line.md#completing-a-collection).

### Finding these releases again in the sort

The sort of the files received applies your filters as usual: it would leave out a release you forced that they exclude, a
beta for instance. So RomSieve keeps the releases you forced when the list is written, or when the choice is sent to
qBittorrent, and the message at the end names those the sort would leave out.

When you then simulate the folder the files arrived in, even days later and with the torrent closed, RomSieve recognises
these releases there, whatever the name of their file. If the sort is to leave one out, it asks you:

* **Force Here Too**: they win the 1G1R of their game ⭐, as if you had forced them in this table, and you can still change
  them. Like your other choices made by hand, they are forgotten when you close RomSieve or change the source; the next
  simulation of this source will then ask you again.
* **Do Not Force**: your filters and the 1G1R decide. You will not be asked again for this source, unless you force
  other releases in this torrent and download it again.
* **Cancel**: nothing is forced, and the question comes back at the next simulation.

RomSieve never forces anything without asking. The question follows a simulation, never a sort started directly, and needs
the same DAT file as for the torrent. A game you already forced a release of in the source is left as it is. Nothing is asked
when the sort keeps the received releases by itself: one that 1G1R alone had left out is kept if the one that beat it is not
in the source. The [command line](command-line.md) does not apply these choices.

### With qBittorrent

**Send to qBittorrent** opens, once the files are chosen, a window that gives this choice to qBittorrent 5.0 or later,
through its web interface. Nothing changes there before you click **Send to qBittorrent** in this window.

![The Send to qBittorrent window, for a torrent qBittorrent already has](../images/qbittorrent_window.png)

1. Once only, in the options of qBittorrent, **WebUI** page: turn the web interface on, give it a user name and a password,
   without which it does not start, and check **Bypass authentication for clients on localhost**. For only your computer to
   reach it, give it the IP address `127.0.0.1`. For a qBittorrent on another computer or in Docker, create an **API key**
   on this page instead (from version 5.2).
2. Give the address of the web interface, and the API key when one is needed, then **Test the connection**. A connection
   that succeeds is kept: the window makes it again by itself the next time. When it fails, the window says why and what to
   set; it stays open to try again.
3. **Download folder**: the one of qBittorrent when you leave the field empty. For a qBittorrent on another computer or
   in Docker, the path is the one that computer, or the container, sees (`/downloads/roms`), not the one your computer sees.
   **Browse...** then shows the folders qBittorrent sees, from its own: double-click a folder to open it, then **Choose this
   folder** takes the one selected, or the one open. RomSieve creates none; for a new folder, add its name at the end of the
   path, and qBittorrent will create it. The button is greyed out when your version of qBittorrent does not list its folders:
   type the path then. On your own computer, the folder can neither be in the destination of the sort nor contain it: a purge
   would move files qBittorrent writes. A torrent qBittorrent already has keeps its folder.

   When qBittorrent keeps the incomplete torrents apart (option **Keep incomplete torrents in**), the preview says so: the
   files stay there until every file checked is there, then qBittorrent moves them to the folder of the torrent. When
   qBittorrent does not find this folder, the preview warns you, and the window asks for a confirmation before it sends the
   choice to a folder you typed: qBittorrent will create it, but in Docker, a folder that is not that of a volume shared
   with the container stays in the container, and the files never reach your disk.
4. Read **What will change in qBittorrent**. When files RomSieve did not choose are already checked there, choose to keep
   them too or to uncheck them. Those the DAT does not know are counted apart: you may have checked them by hand. So are
   those your collection already has, when you [compared the torrent with it](#completing-your-collection): most often you
   received them from this torrent, and unchecking them would stop sharing them.
5. **Send to qBittorrent**. The torrent stays **stopped**: check its selection in qBittorrent, then start it.

* **RomSieve starts and removes no torrent, and deletes no file.** A running torrent whose selection changes is stopped; a
  torrent whose selection is already the right one is left alone.
* **To download more games later**, make the choice again with the same torrent: RomSieve finds it in qBittorrent and only
  checks there what is missing. Compare it with your collection first if you have already sorted the former ones, then
  leave **Keep these files too** checked.
* **A file qBittorrent renamed**, because its system refuses its name, is not found: the window gives its path, to copy, and
  you check it yourself.
* **Closing without having sent** loses the boxes you changed in the window of the unknown files: RomSieve then asks for a
  confirmation. The choices made in the table stay while the torrent is open.
* **The API key** is kept in plain text with the address in `qbittorrent.json`, next to the settings (readable by you alone
  on Linux), never in the settings nor in a profile. It is only sent to the address it is kept with: changing the address
  empties the field. To another computer in `http://`, it travels in clear on the network, and the window says so. RomSieve
  never asks for a password.
* Also check **Append .!qB extension to incomplete files** in qBittorrent: RomSieve then leaves these files out of the
  sort until they are downloaded.

On the command line: [Sending to qBittorrent](command-line.md#sending-to-qbittorrent).

### How the files are chosen

* A file is the one of a game when it has the name of one of its ROMs, when the archive or the disc image (`.zip`, `.7z`,
  `.rar`, `.chd`, `.rvz`) has the name of the game, or when it is in a folder that has this name. Case does not
  count, but the name must be the same, save for what follows: use a DAT of about the same date as the torrent, above all
  when many files are unknown.
* Three changes of the names of the DATs are recognised, for a torrent older than the DAT: `(v1.1)` now `(Rev 1)` (and
  `(v1.0)`, which has no tag any more), `(Europe)` now `(Europe, Australia)`, and `(No EDC)`, which has no tag any more.
  The spelling of the title may change too: punctuation, accents, place of the words (`Pac-Man World 20th Anniversary` and
  `Pac-Man World - 20th Anniversary`, `La Cite` and `Cite, La`). The report then gives `former_name` in the `match` column.
  A name that may be the one of two games of the DAT is not recognised. The sort then gives the files their names of today, and
  [corrects the `.cue` of a disc](naming-conventions-and-dats.md#optical-media).
* An uncompressed file must also have the size the DAT gives, give or take the copier header: another size tells another
  version. The size of an archive, a CHD or an RVZ says nothing, so only its name counts.
* 1G1R chooses **among the releases the torrent holds**, as a sort of the whole torrent would. When the DAT has a better
  one, the file is still chosen, and the report names the better release.
* The box **1G1R across the DATs of a platform** counts too: a game that several DATs of a platform keep is only chosen with
  one of them, as a sort only writes it once.
* A companion file named after a game (an `.sbi`, for instance) follows its game.
* A file the DAT does not know is only chosen if you ask for it: the report lists them all.
* With a [lot of DATs](naming-conventions-and-dats.md#several-dats), a name that several DATs know goes to the one with
  a ROM of that very name, extension included, then to the one its folder or the torrent is named after, otherwise to the
  one that knows the most files of its folder. When nothing settles it, the file is chosen if one of these DATs keeps its game.

### Files unknown to the DAT

A game whose **title** has changed in the DAT since the torrent is not recognised: `Coupe du Monde FIFA 2002 (France)`
is now `2002 FIFA World Cup (France)`. RomSieve does not guess titles, but it can choose these files from their name
alone:

* your filters and 1G1R apply to the tags of the name (country, languages, demo, revision…), with the games recognised: an
  unknown release not as good as a game already chosen is left, and a game recognised is never left out for it;
* with 1G1R, an unknown release that only differs from a game already chosen by its version is not suggested, even newer:
  `Mortal Kombat Trilogy (Europe) (v1.1)` next to the `(v1.0)`. The DAT may know it under another name, and you would have
  downloaded both. It stays among the **Other unknown files**, where you can check it;
* once the files are there, the sort identifies them **by their content**: a game of the DAT gets its name of today;
* some may be too many: nothing is decided between two releases whose titles differ, and a game the DAT lacks stays
  non-conforming;
* when the torrent is [compared with your collection](#completing-your-collection), another release of a game you already
  have is not suggested either, and stays among the **Other unknown files**;
* never suggested: a file without a tag in parentheses, a CHD or an RVZ, which the sort would not identify, and the files of a
  folder the DAT hardly knows, probably of another platform.

The window **Files unknown to the DAT** opens after **Download…**, once the questions are answered, when there is at least one to suggest:

* **Suggested** shows these files, already checked: uncheck those you do not want. **Other unknown files** shows those your
  settings leave out, with the reason (demo, language, another release preferred…), to take one back; **Checked** shows
  what you have kept.
* **Already chosen, same title** names the files already chosen that have this title: the file may be one too many.
* A disc in several files is a single line, with its `.sbi`. Leave the mouse on a name to see the paths in the torrent.
* **Check all** and **Uncheck all** act on the lines shown, so on what the search finds. The space bar changes the box of
  the lines selected.
* At the bottom, the number of files to download and their size follow your boxes.

Your boxes are for this choice only: they are not kept for the next time. On the command line, `--include-unknown` chooses
every file suggested.

In the report, the files suggested have `kept_by_name` in the `match` column, chosen or not, and the others you checked
have `chosen_by_hand`.

### What it does not do

* **An archive that holds a whole set** is a single file of the torrent: nothing can be chosen inside it. When no file
  has the name of a game, the message says so.
* **MAME DATs and software lists** are not covered, and grey **Open a torrent…** out: a set may hold the games of other sets, which
  a torrent does not say.
* **Your collection** is only compared with the torrent when [you ask for it](#completing-your-collection): otherwise, a
  game you already have is chosen all the same.
* The content is not checked: the sort does it, on the files received. The message counts the files chosen that it will
  not identify: an RVZ, which RomSieve does not read, a CHD when **Identify CHDs by their name** (*Advanced options*) is
  unchecked, and a companion file, absent from the DAT.

### Sorting what was downloaded

Once the files are downloaded, add their folder as a source and sort as usual. In **Hard link** mode, the sorted
collection takes no more space and the torrent can still be shared, provided both folders are on the same disk; check **Add to a
non-empty destination** to complete a collection already sorted. For a torrent of archives, also check **Preserve
single-game archives**: without it, their content is extracted, which takes the space of a second copy.

**To complete games you had in part**, or to replace your releases with better ones, sort the folder of the downloads
**and** your collection together instead, as [two sources](quick-start.md#several-sources), to a new destination. Sorted
alone, a disk does not make a complete game, and a better release is added to the former one in the destination without
replacing it.

* **A download still under way** is left out of the analysis: a file with a `<name>.aria2` file next to it, or with the
  extension `.!qB`, `.part` or `.crdownload`. It is neither sorted nor isolated in `_unmatched/`, and the log names it. A
  game on disc one of whose tracks is still downloading waits as a whole.
* **aria2 keeps a single `.aria2` file for the folder of a torrent**, which does not tell the files that are complete,
  and leaves it there after a download of some files only. RomSieve therefore reads this folder, and only says that its
  download may not be over: wait for the end before sorting. The extension some clients give the incomplete
  files avoids the doubt.
* **A file you did not choose may stay there, incomplete**, next to the others, sometimes with its normal size: a torrent
  is cut into pieces that overlap two files. It is non-conforming. The aria2 option `--bt-remove-unselected-file=true`
  removes these files at the end; otherwise, uncheck **Isolate non-conforming files in _unmatched** so that they are not
  copied.
* **To download more files of the same torrent later** into the same folder, with a longer list, add
  `--check-integrity=true` to the aria2 command. Without it, after `--bt-remove-unselected-file=true`, aria2 takes the
  removed pieces for received and announces as complete files that are not. The same option repairs these files.

## MAME software lists

With [MAME software lists](naming-conventions-and-dats.md#mame-software-lists), one list or a folder of lists, the DAT
of your collection and the filtered DAT of the catalog ask for a **folder**, not a file: a DAT per list is written at
its root, named after the list (`megadriv.xml`, `gamegear.xml`...), as MAME looks for them. The header of each DAT holds the name of the list alone: a ROM manager may name the folder of
a DAT after its header, and MAME only finds the software of a list in the folder of that name.

* When the lists come from MAME's own files (its `hash` folder, or the output of `mame -getsoftlist`), the DATs are
  written as **MAME software lists**, the format MAME reads in its `hash` folder: each software kept is copied as it
  is from the file of MAME, with its parts, data areas and features, and a clone whose parent is left out loses its
  `cloneof`. The folder can be given to MAME as its `hashpath`. Otherwise (SabreTools DATs), they are written in
  Logiqx XML. The ClrMamePro format is not offered for the lists: it would lose what MAME needs.
* When the folder already holds DATs, RomSieve names them and asks before writing: the DAT of each exported list
  replaces the one of the same name, and the others stay. After the export, the journal names the DATs of the folder
  that the export did not replace: a ROM manager that reads the folder reads them too, so remove those of the lists
  you no longer want.
* RomSieve never writes over the files the lists were read from: choose another folder than MAME's `hash` folder.
* The fixdat (**Miss List (TXT, CSV, fixdat)...**, `.xml`) is written as a fixdat per list that lacks something, named
  `fixDat_<list>.xml`, into the folder of the file you choose. The Miss List names each software with its list
  (`gamegear/shinobi`).

## Lot of DATs

With a [lot of DATs](naming-conventions-and-dats.md#several-dats), the DAT of your collection, the filtered DAT of the
catalog and the fixdat ask for a **folder**: a DAT per DAT of the lot is written at its root, even when the lot is read
with its subfolders, named after its header: `Nintendo - Game Boy (Filtered).xml` for the DAT of your collection,
`Nintendo - Game Boy (RomSieve).xml` for the filtered DAT of the catalog, `fixDat_Nintendo - Game Boy.xml` for the
fixdat. Each DAT keeps the format of the one it describes (Logiqx XML or ClrMamePro); the fixdat is always written in
Logiqx XML.

* The DAT of your collection only holds the DATs with a file kept, the filtered DAT of the catalog those with a game kept.
* The Miss List and the fixdat only list the DATs with ROMs missing and at least a game found: a complete DAT has
  nothing to list, and the list of a DAT none of whose games is in the source would be the whole DAT. The log counts the
  DATs so left out. The text Miss List has a section per DAT, the CSV Miss List a `dat` column.
* RomSieve refuses to write these DATs into the folder of the lot or one of its subfolders: the next sort would read
  them as DATs of the lot.
* The filtered DAT of the catalog reads, chooses and writes the DATs of the lot one after the other, without keeping
  them all in memory; the files only take their names at the end, so a stopped export writes nothing.

## From the command line

`romsieve-cli run` writes the same exports with `--report`, `--miss-list` and `--fixdat`, and
`romsieve-cli dat --output <file>` the filtered DAT of the catalog (a folder for a lot or MAME software lists), or the
list of the names of its games with a `.txt` file (`--names` for a folder), and `romsieve-cli audit --output <file>` the
audit report of the catalog. `romsieve-cli torrent --torrent <file>` chooses the files of a torrent to download: see
[Command line](command-line.md).
