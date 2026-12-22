# Torrents

RomSieve chooses among the files of a torrent those your settings keep, **before downloading them**: one release per
game out of a whole set, for instance.

It shows its games in the [simulation table](simulation-table.md), as those of an ordinary source. You see why a release
wins, and you can prefer another one or leave a game aside. Then you give the result to aria2, to another program or to
qBittorrent.

The choice is made on the names in the `.torrent` file and on the DAT. RomSieve downloads nothing and does not reach the
network, except your qBittorrent when you ask for it.

![A torrent open, with a release forced and a game unchecked](../images/torrent_table.png)

1. Choose the DAT of the set at the **Collection** step, and your filters, languages and countries as for a sort.
   Neither a source nor a destination is needed.
2. **Open a torrent…**, in the **Source** frame of the **Collection** step, then choose the `.torrent` file. A magnet
   link does not hold the list of the files: the file itself is needed. A torrent that only exists in version 2 of the
   format is refused.
3. Look at the games in the table, and change what does not suit you (see [The games of the torrent in the
   table](#the-games-of-the-torrent-in-the-table)). At the bottom of the window, a sentence tells what is to download:
   the number of files and their size.
4. Click **Download…**, in place of the sort button, and say what becomes of the files: a list (a `.txt` file, in both
   forms) or qBittorrent.
   * **For aria2**: a list to give to [aria2](https://aria2.github.io/), which then only downloads the files chosen:
     `aria2c --input-file="list.txt"`. It names the `.torrent` file by its path: leave that file in its place. aria2
     saves the files in the folder you run the command from, in a subfolder named after the torrent; to save them
     elsewhere, add `--dir`: `aria2c --dir="D:\Downloads" --input-file="list.txt"`.
   * **Paths**: the path of each file in the torrent, one per line, for you to tick them in another program.
   * **Send to qBittorrent**: checks them in qBittorrent, on this computer or on another one. Nothing is written, and
     the next step is not asked: see [With qBittorrent](#with-qbittorrent).
5. For a list, choose where to write it, then whether to write a **report** next to it (same name, `.csv`).
6. When the torrent holds files that no game of the DAT is named as, but that your settings would keep from their name,
   a window suggests them. Keep checked those you want to download (see [Files unknown to the
   DAT](#files-unknown-to-the-dat)), then **Write the list**, or **Continue** to qBittorrent.

Cancelling one of these questions neither writes nor sends anything, and leaves the table as it is. The message at the
end gives the number of files to download and their size, out of those of the torrent. It then tells what is worth a
look: files left out, files the DAT does not know, games the torrent lacks. Its text can be selected, to copy the aria2
command. When there is no file to download, the message says so, and why.

## The games of the torrent in the table

A row is a game, with all its files of the torrent: the tracks of a disc and its `.sbi` are a single row. Everything the
[simulation table](simulation-table.md) offers is still there, the search, the status chips and the view grouped by game
included.

* **Prefer another release**: right-click its row, then **Keep this version as 1G1R winner** ⭐. It takes the place of
  the release kept. **Restore automatic 1G1R choice for this game** goes back. RomSieve remembers it for the sort of the
  files received: see [Finding these releases again in the sort](#finding-these-releases-again-in-the-sort).
* **Leave a game aside**: uncheck it. **Download…** only takes the checked games. The arrow next to it also offers
  **Download the Whole Simulation…**, whatever is checked, and **Download the Checked Games Shown…**, to only take what
  a search shows.
* **Path in the Torrent** replaces the target path. The **Selected Row Details** panel gives all the files of the game
  and, under **Better version**, the one of the DAT that the torrent lacks.
* A file the DAT does not know, or of another size than the DAT's, is **Unmatched**, with its reason. It cannot be
  checked in the table: the window of the [unknown files](#files-unknown-to-the-dat) suggests those that deserve it.
* **Changing a setting** makes the table outdated and greys **Download…** out, so that what you download is always what
  you see: click **Simulate (Dry-Run)**, which chooses in the same torrent again and keeps your choices.
* The banner counts the files of the torrent. The **Completion** is the share of the ROMs of the DAT it holds, from
  their names, and the **Volume** gives the size of the torrent, then that of the files to download. In the **Export**
  menu, **Torrent Report (CSV)...** writes what becomes of each file, with your choices; the DAT of your collection and
  the Miss List are greyed out, since nothing is on your disk yet.
* **Nothing can be sorted** while the torrent is open. **Close Torrent**, choosing another source or loading a profile
  with another one goes back to your source and empties the table. The open torrent is kept neither in the settings nor
  in a profile.

## Completing your collection

**Compare with My Collection**, above the table, only leaves to download what your collection lacks. RomSieve reads its
files, recognises them with the DAT, then applies your filters and 1G1R to your releases and to those of the torrent
together.

![A torrent compared with a collection: the games already there are no longer to download](../images/torrent_collection.png)

1. Open the torrent, then click **Compare with My Collection** and say where it is: **The sources of the Collection
   step**, **The destination of the Output step**, both, or **Other folders…**. Changing the source closes the torrent:
   use **Other folders…** for a folder that is not a source.
2. Wait for the reading to end. The first one may be long, since the content of each file is checked; the next ones are
   much shorter. Stopping it leaves the table as it is.
3. The banner names the folders compared and counts their whole and incomplete games. Look at the table, then click
   **Download…**.

| Your collection | The torrent | What is downloaded |
|---|---|---|
| does not have it, or only in a release your settings leave out | has one your settings keep | this release |
| has the best release | has the same one, or one not as good | nothing |
| has a release your settings keep | has a better one | nothing, unless you ask for it (see below) |
| has an incomplete game | has it whole | the whole game, with the tracks you already had |
| has one disk of a game on two | has both | the disk you lack |

* **In the table**, a game you have is a **Duplicate**: its box is inactive and it does not count in the volume to
  download. The **Selected Row Details** panel gives its file, under **Your collection**. A release you have and the
  torrent lacks has its own row, next to the other releases of the game. Your other games are not shown.
* **A release better than yours** is not downloaded by itself: a complete collection of another region would be
  downloaded again as a whole. Its row is **Excluded**, and its reason names the release you have. **Also download
  better versions**, in the banner, takes them all. For a single game, force its release with a right click instead.
* **Your games are recognised by their content**, whatever the names of the files, archives included. A CHD or an RVZ is
  by its name only: the details of its row say so.
* **Nothing is modified in these folders**, which are read with their subfolders.
* **The comparison lasts as long as the session**: it goes neither into the settings nor into a profile. Changing a
  filter or opening another torrent does not read your files again, unless the DAT or an identification option has
  changed. To take into account files received or removed since: **Read the collection again**, in the same menu. **Stop
  comparing** goes back to the choice of the torrent alone.

The message at the end counts what you already have, the disks that complete a game and the releases that replace one of
yours. In these last two cases, it asks you to sort the files received **with** your collection: see [Sorting what was
downloaded](#sorting-what-was-downloaded). On the command line:
[`--collection`](command-line.md#completing-a-collection).

## Finding these releases again in the sort

The sort of the files received applies your filters as usual: it would leave out a release you forced that they exclude,
a beta for instance. So RomSieve keeps the releases you forced when the list is written, or when the choice is sent to
qBittorrent, and the message at the end names those the sort would leave out.

When you then simulate the folder the files arrived in, even days later and with the torrent closed, RomSieve recognises
these releases there, whatever the name of their file. If the sort is to leave one out, it asks you:

* **Force Here Too**: they win the 1G1R of their game ⭐, as if you had forced them in this table, and you can still
  change them. Like your other choices made by hand, they are forgotten when you close RomSieve or change the source;
  the next simulation of this source will then ask you again.
* **Do Not Force**: your filters and the 1G1R decide. You will not be asked again for this source, unless you force
  other releases in this torrent and download it again.
* **Cancel**: nothing is forced, and the question comes back at the next simulation.

RomSieve never forces anything without asking. The [command line](command-line.md) does not apply these choices.

**Special cases**

* The question follows a simulation, never a sort started directly, and needs the same DAT file as for the torrent.
* A game you already forced a release of in the source is left as it is.
* Nothing is asked when the sort keeps the received releases by itself: one that 1G1R alone had left out is kept if the
  one that beat it is not in the source.

## With qBittorrent

**Send to qBittorrent** opens, once the files are chosen, a window that gives this choice to qBittorrent 5.0 or later,
through its web interface. Nothing changes there before you click **Send to qBittorrent** in this window.

![The Send to qBittorrent window, for a torrent qBittorrent already has](../images/qbittorrent_window.png)

1. Once only, in the options of qBittorrent, **WebUI** page: turn the web interface on, give it a user name and a
   password, without which it does not start, and check **Bypass authentication for clients on localhost**. For only
   your computer to reach it, give it the IP address `127.0.0.1`. For a qBittorrent on another computer or in Docker,
   create an **API key** on this page instead (from version 5.2).
2. Give the address of the web interface, and the API key when one is needed, then **Test the connection**. A connection
   that succeeds is kept: the window makes it again by itself the next time. When it fails, the window says why and what
   to set; it stays open to try again.
3. **Download folder**: the one of qBittorrent when you leave the field empty.
   * For a qBittorrent on another computer or in Docker, the path is the one that computer, or the container, sees
     (`/downloads/roms`), not the one your computer sees.
   * **Browse...** then shows the folders qBittorrent sees, from its own: double-click a folder to open it, then
     **Choose this folder** takes the one selected, or the one open.
   * RomSieve creates none; for a new folder, add its name at the end of the path, and qBittorrent will create it.
   * The button is greyed out when your version of qBittorrent does not list its folders: type the path then.
   * On your own computer, the folder can neither be in the destination of the sort nor contain it: a purge would move
     files qBittorrent writes.
   * A torrent qBittorrent already has keeps its folder.

   **Special cases**

   * When qBittorrent keeps the incomplete torrents apart (option **Keep incomplete torrents in**), the preview says so.
     The files stay there until every file checked is there, then qBittorrent moves them to the folder of the torrent.
   * When qBittorrent does not find this folder, the preview warns you, and the window asks for a confirmation before it
     sends the choice to a folder you typed. It will be created by qBittorrent, but in Docker, a folder that is not that
     of a volume shared with the container stays in the container: the files never reach your disk.
4. Read **What will change in qBittorrent**. When files RomSieve did not choose are already checked there, choose to
   keep them too or to uncheck them. Those the DAT does not know are counted apart: you may have checked them by hand.
   So are those your collection already has, when you [compared the torrent with it](#completing-your-collection): most
   often you received them from this torrent, and unchecking them would stop sharing them.
5. **Send to qBittorrent**. The torrent stays **stopped**: check its selection in qBittorrent, then start it.

* **RomSieve starts and removes no torrent, and deletes no file.** A running torrent whose selection changes is stopped;
  a torrent whose selection is already the right one is left alone.
* **To download more games later**, make the choice again with the same torrent: RomSieve finds it in qBittorrent and
  only checks there what is missing. Compare it with your collection first if you have already sorted the former ones,
  then leave **Keep these files too** checked.
* **A file qBittorrent renamed**, because its system refuses its name, is not found: the window gives its path, to copy,
  and you check it yourself.
* **Closing without having sent** loses the boxes you changed in the window of the unknown files: RomSieve then asks for
  a confirmation. The choices made in the table stay while the torrent is open.
* **The API key** is kept in plain text with the address in `qbittorrent.json`, next to the settings (readable by you
  alone on Linux), never in the settings nor in a profile. It is only sent to the address it is kept with: changing the
  address empties the field. To another computer in `http://`, it travels in clear on the network, and the window says
  so. RomSieve never asks for a password.
* Also check **Append .!qB extension to incomplete files** in qBittorrent: RomSieve then leaves these files out of the
  sort until they are downloaded.

On the command line: [Sending to qBittorrent](command-line.md#sending-to-qbittorrent).

## How the files are chosen

* A file is the one of a game when it has the name of one of its ROMs, or when the archive or the disc image (`.zip`,
  `.7z`, `.rar`, `.chd`, `.rvz`) has the name of the game. It also is when it is in a folder that has this name. Case
  does not count, but the name must be the same, save for what follows: use a DAT of about the same date as the torrent,
  above all when many files are unknown.
* Three changes of the names of the DATs are recognised, for a torrent older than the DAT: `(v1.1)` now `(Rev 1)` (and
  `(v1.0)`, which has no tag any more), `(Europe)` now `(Europe, Australia)`, and `(No EDC)`, which has no tag any more.
  The spelling of the title may change too: punctuation, accents, place of the words (`Pac-Man World 20th Anniversary`
  and `Pac-Man World - 20th Anniversary`, `La Cite` and `Cite, La`). The report then gives `former_name` in the `match`
  column. A name that may be the one of two games of the DAT is not recognised. The sort then gives the files their
  names of today, and [corrects the `.cue` of a disc](naming-conventions-and-dats.md#optical-media).
* An uncompressed file must also have the size the DAT gives, give or take the copier header: another size tells another
  version. The size of an archive, a CHD or an RVZ says nothing, so only its name counts.
* 1G1R chooses **among the releases the torrent holds**, as a sort of the whole torrent would. When the DAT has a better
  one, the file is still chosen, and the report names the better release.
* The box **1G1R across the DATs of a platform** counts too: a game that several DATs of a platform keep is only chosen
  with one of them, as a sort only writes it once.
* A companion file named after a game (an `.sbi`, for instance) follows its game.
* A file the DAT does not know is only chosen if you ask for it: the report lists them all.
* With a [lot of DATs](naming-conventions-and-dats.md#several-dats), a name that several DATs know goes first to the one
  with a ROM of that very name, extension included. Otherwise it goes to the one its folder or the torrent is named
  after, then to the one that knows the most files of its folder. When nothing settles it, the file is chosen if one of
  these DATs keeps its game.

## Files unknown to the DAT

A game whose **title** has changed in the DAT since the torrent is not recognised: `Coupe du Monde FIFA 2002 (France)`
is now `2002 FIFA World Cup (France)`. RomSieve does not guess titles, but it can choose these files from their name
alone:

* your filters and 1G1R apply to the tags of the name (country, languages, demo, revision…), with the games recognised.
  An unknown release not as good as a game already chosen is left, and a game recognised is never left out for it;
* with 1G1R, an unknown release that only differs from a game already chosen by its version is not suggested, even
  newer: `Mortal Kombat Trilogy (Europe) (v1.1)` next to the `(v1.0)`. The DAT may know it under another name, and you
  would have downloaded both. It stays among the **Other unknown files**, where you can check it;
* once the files are there, the sort identifies them **by their content**: a game of the DAT gets its name of today;
* some may be too many: nothing is decided between two releases whose titles differ, and a game the DAT lacks stays
  non-conforming;
* when the torrent is [compared with your collection](#completing-your-collection), another release of a game you
  already have is not suggested either, and stays among the **Other unknown files**;
* never suggested: a file without a tag in parentheses, a CHD or an RVZ, which the sort would not identify, and the
  files of a folder the DAT hardly knows, probably of another platform.

The window **Files unknown to the DAT** opens after **Download…**, once the questions are answered, when there is at
least one to suggest:

* **Suggested** shows these files, already checked: uncheck those you do not want. **Other unknown files** shows those
  your settings leave out, with the reason (demo, language, another release preferred…), to take one back; **Checked**
  shows what you have kept.
* **Already chosen, same title** names the files already chosen that have this title: the file may be one too many.
* A disc in several files is a single line, with its `.sbi`. Leave the mouse on a name to see the paths in the torrent.
* **Check all** and **Uncheck all** act on the lines shown, so on what the search finds. The space bar changes the box
  of the lines selected.
* At the bottom, the number of files to download and their size follow your boxes.

Your boxes are for this choice only: they are not kept for the next time. On the command line, `--include-unknown`
chooses every file suggested.

In the report, the files suggested have `kept_by_name` in the `match` column, chosen or not, and the others you checked
have `chosen_by_hand`.

## What it does not do

* **An archive that holds a whole set** is a single file of the torrent: nothing can be chosen inside it. When no file
  has the name of a game, the message says so.
* **MAME DATs and software lists** are not covered, and grey **Open a torrent…** out: a set may hold the games of other
  sets, which a torrent does not say.
* **Your collection** is only compared with the torrent when [you ask for it](#completing-your-collection): otherwise, a
  game you already have is chosen all the same.
* The content is not checked: the sort does it, on the files received. The message counts the files chosen that it will
  not identify: an RVZ, which RomSieve does not read, a CHD when **Identify CHDs by their name** (*Advanced options*) is
  unchecked, and a companion file, absent from the DAT.

## Sorting what was downloaded

Once the files are downloaded, add their folder as a source and sort as usual. Three settings help:

* the **Hard link** mode: the sorted collection takes no more space and the torrent can still be shared, provided both
  folders are on the same disk;
* **Add to a non-empty destination**, to complete a collection already sorted;
* for a torrent of archives, **Preserve single-game archives**: without it, their content is extracted, which takes the
  space of a second copy.

**To complete games you had in part**, or to replace your releases with better ones, sort the folder of the downloads
**and** your collection together instead, as [two sources](sources.md#several-sources), to a new destination. Sorted
alone, a disk does not make a complete game, and a better release is added to the former one in the destination without
replacing it.

* **A download still under way** is left out of the analysis: a file with a `<name>.aria2` file next to it, or with the
  extension `.!qB`, `.part` or `.crdownload`. It is neither sorted nor isolated in `_unmatched/`, and the log names it.
  A game on disc one of whose tracks is still downloading waits as a whole.
* **aria2 keeps a single `.aria2` file for the folder of a torrent**, which does not tell the files that are complete,
  and leaves it there after a download of some files only. RomSieve therefore reads this folder, and only says that its
  download may not be over: wait for the end before sorting. The extension some clients give the incomplete files avoids
  the doubt.
* **A file you did not choose may stay there, incomplete**, next to the others, sometimes with its normal size: a
  torrent is cut into pieces that overlap two files. It is non-conforming. The aria2 option
  `--bt-remove-unselected-file=true` removes these files at the end; otherwise, uncheck **Isolate non-conforming files
  in _unmatched** so that they are not copied.
* **To download more files of the same torrent later** into the same folder, with a longer list, add
  `--check-integrity=true` to the aria2 command. Without it, after `--bt-remove-unselected-file=true`, aria2 takes the
  removed pieces for received and announces as complete files that are not. The same option repairs these files.

## On the command line

`romsieve-cli torrent --torrent <file>` makes the same choice without the interface: see [Options of
`torrent`](command-line.md#options-of-torrent).
