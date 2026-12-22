# Command line

`romsieve-cli` runs the same analysis and the same sort as the interface, without a window: on a NAS, on a server over
SSH, or in a scheduled task. It uses the settings of the interface (or a [profile](settings-and-profiles.md)), and only
**simulates** unless you add `--execute`.

## Commands

| Command | Role |
|---|---|
| `romsieve-cli run` | Simulates the sort (default) or runs it (`--execute`) |
| `romsieve-cli undo` | Shows the last real sort; undoes it with `--yes` |
| `romsieve-cli dat` | Writes the filtered DAT of the catalog (`--output`), or the list of the names of its games (`.txt`), without reading the source |
| `romsieve-cli audit` | Writes the [audit of the catalog](#options-of-audit) (`--output`): what your settings do with each game of each DAT, and why, without reading the source |
| `romsieve-cli torrent` | Chooses the [files of a torrent to download](#options-of-torrent) (`--torrent`) with your settings, and writes their list (`--output`) or [checks them in qBittorrent](#sending-to-qbittorrent) (`--qbittorrent`), without downloading anything |
| `romsieve-cli quarantine` | Shows the quarantine of the purges of the destination; empties it with `--empty --yes` |
| `romsieve-cli profiles` | Lists the saved profiles |
| `romsieve-cli patches` | Simulates the sort and lists its [patches](patches.md): not applied, with the ROMs proposed, applied, with their ROM, and set aside; saves your choices (`--link --rom`, `--ignore`, `--auto`, with `--yes`); with `--name-from-notes --yes`, writes the CRC32 in the name of the IPS applied thanks to their readme |
| `romsieve-cli retroachievements status` | Shows the downloaded [RetroAchievements data](#options-of-retroachievements), without reaching the network |
| `romsieve-cli retroachievements update` | Downloads the RetroAchievements data of the systems of the No-Intro DATs of the settings, or of all of them with `--all-systems` |
| `romsieve-cli --help` | Shows the help (also `run --help`...) |
| `romsieve-cli --version` | Shows the version |

## Examples

```bash
# Simulation with the settings of the interface, report and missing ROMs exported
romsieve-cli run --report report.json --miss-list missing.txt

# Real sort with a profile saved from the interface ("Save as profile…")
romsieve-cli run --profile "Amiga 1G1R" --execute

# Other folders, DAT or transfer mode than those of the settings
romsieve-cli run -s /roms/incoming -d /roms/sorted --dat "Commodore - Amiga.dat" --mode zip --execute

# Several sources sorted together, in this order, instead of those of the settings
romsieve-cli run -s /roms/incoming -s /mnt/nas/roms -s /roms/old-collection --execute

# Apply the patches of a folder, and only write the patched versions
romsieve-cli run --patches /roms/patches --patch-only --execute

# Simulate without applying the patches, keeping the folder of the patches of the settings
romsieve-cli run --no-patches

# A lot of DATs: a whole TOSEC pack, subfolders included, laid out as the pack
romsieve-cli run --dat /dats/TOSEC --dat-recursive --dir-dat-mirror --execute
# ... or two of its DATs only
romsieve-cli run --dat /dats/No-Intro --dat-only "Nintendo - Game Boy" --dat-only "Nintendo - Game Boy Color"
# ... or the No-Intro daily pack as it was downloaded, without extracting it
romsieve-cli run --dat "No-Intro Love Pack (PC XML).zip" --dat-only "Nintendo - Game Boy"

# Complete a non-empty destination, or purge it first (its content is set aside in _purged/)
romsieve-cli run --execute --append
romsieve-cli run --execute --purge --yes

# The patches of a simulation
romsieve-cli patches --patches /roms/patches

# Apply an IPS to a ROM, set a patch aside, then forget that choice
romsieve-cli patches --patches /roms/patches --link "Game (T-Fr).ips" --rom "Game (Japan).sfc"   # shows the choice
romsieve-cli patches --patches /roms/patches --link "Game (T-Fr).ips" --rom "Game (Japan).sfc" --yes
romsieve-cli patches --patches /roms/patches --ignore "Game (Hack).bps" --yes
romsieve-cli patches --patches /roms/patches --auto "Game (Hack).bps" --yes

# The CRC32 written in the name of the IPS applied thanks to their readme, for other tools
romsieve-cli patches --patches /roms/patches --name-from-notes          # shows the new names
romsieve-cli patches --patches /roms/patches --name-from-notes --yes    # renames

# Undo the last real sort
romsieve-cli undo           # shows what would be undone
romsieve-cli undo --yes     # undoes it

# Quarantine of the purges of the destination (_purged folder)
romsieve-cli quarantine                         # shows what it holds
romsieve-cli quarantine --empty --yes           # empties it for good
romsieve-cli quarantine -d /mnt/roms/sorted     # the one of another destination

# Filtered DAT of the catalog: the games of the DAT the settings keep, without source nor simulation
romsieve-cli dat --output "Amiga (RomSieve).xml"
romsieve-cli dat --profile "Amiga 1G1R" --dat "Commodore - Amiga.dat" -o amiga-1g1r.dat
romsieve-cli dat --dat /dats/No-Intro -o /dats/No-Intro-1G1R      # a lot: a folder, a DAT per DAT
romsieve-cli dat --dat "Nintendo - Game Boy.dat" -o "Game Boy (1G1R).txt"   # the names of the games kept, one per line
romsieve-cli dat --dat /dats/No-Intro -o /lists/No-Intro --names            # a lot: a list of names per DAT

# RetroAchievements data: its state, then its update (key in the environment variable, or the one of the interface)
romsieve-cli retroachievements status
romsieve-cli retroachievements update --dat "Nintendo - Game Boy.dat"
romsieve-cli retroachievements update --all-systems --quiet

# Audit of the catalog: what the settings do with each game, and the ROMs the DATs of a lot share
romsieve-cli audit --dat /dats/TOSEC --dat-recursive -o audit-tosec.csv --quiet
romsieve-cli audit --profile "Amiga 1G1R" --dat /dats/TOSEC --dat-recursive --dat-only "Commodore Amiga - Games - [ADF]" -o amiga.json

# Files of a torrent to download: one release per game, chosen from the DAT before the download
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat"                      # shows the summary
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat" -o list.txt --report report.csv
aria2c --input-file=list.txt   # aria2 only downloads the files chosen
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat" --collection ~/roms/gb -o list.txt   # only what your collection lacks
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat" --qbittorrent        # shows what would change in qBittorrent
romsieve-cli torrent --torrent set.torrent --dat "Nintendo - Game Boy.dat" --qbittorrent --yes  # sends it; the torrent stays stopped
```

`quarantine` reads the destination of the settings or of the profile (`--profile`), or that of `--destination`.

## Options of `dat`

| Option | Role |
|---|---|
| `-o`, `--output <file>` | File to write (required): `.xml` for Logiqx XML, `.dat` for ClrMamePro, `.txt` for the [list of the names of the games kept](exports.md#list-of-the-names-of-the-games), one per line. With [MAME software lists](naming-conventions-and-dats.md#mame-software-lists), the **folder** where a DAT per list is written at the root (`megadriv.xml`...), as MAME software lists when they were read from MAME's `hash` files, otherwise in Logiqx XML; with a [lot of DATs](naming-conventions-and-dats.md#several-dats), the **folder** where a DAT per DAT of the lot is written, each in the format of its own. A file `.xml`, `.dat` or `.txt` is then refused (code 2), and the DATs of the folder that the export did not replace are named |
| `--names` | Writes the names of the games kept, one per line, instead of the DAT: for a lot of DATs or MAME software lists, a `.txt` per DAT or per list into the folder `--output` (the DATs of the folder are left alone); for a single DAT, a `.txt` output says the same, and `--names` with an output `.xml` or `.dat` is refused (code 2) |
| `-p`, `--profile <name>` | Uses a saved profile instead of the settings of the interface |
| `--dat <file>` | DAT file of the catalog, or folder or archive (ZIP, 7z, RAR) of DATs: a lot of No-Intro, Redump or TOSEC DATs, or MAME software lists; an archive of a single DAT is that DAT |
| `--dat-recursive` | Also reads the DATs of the subfolders of the folder of DATs; an archive is always read whole |
| `--dat-only <name>` | Only uses this DAT of the lot (see `run`) |
| `--categories <file>` | Category file of the MAME machines |
| `--ratings <file>` | Rating file of the MAME machines |

`dat` reads neither the source nor the destination: see [Exports](exports.md) for what the filtered DAT holds. When the
settings keep no game, no file is written and the exit code is 4.

## Options of `audit`

`audit` makes the same choice as the [filtered DAT of the catalog](exports.md). It applies your settings (filters,
languages and countries, 1G1R, MAME machine filters) to the games of the DAT, as to a complete collection named after
it, and keeps exactly the same games. Instead of a DAT, it writes a **report** that tells, for each game of each DAT,
whether it is kept or left out and why, which release 1G1R prefers and which criterion decided. For a [lot of
DATs](naming-conventions-and-dats.md#several-dats), it also tells which games share ROMs with other DATs of the lot, and
with which DAT a sort would write their files. It serves to review your settings on a whole catalog, without a
collection: check the 1G1R choices, spot the games a filter leaves out, find the duplicates of a pack of DATs. In the
interface, **Export** → **Audit of the catalog (no source)...** shows the same audit in a window (see
[Exports](exports.md#audit-of-the-catalog-no-source)).

| Option | Role |
|---|---|
| `-o`, `--output <file>` | Report to write (required): `.json` (detailed, with the shared ROMs and the anomalies) or `.csv` (one line per game). Another extension is refused before anything is read (code 2) |
| `-p`, `--profile <name>` | Uses a saved profile instead of the settings of the interface |
| `--dat <file>` | DAT file of the catalog, or folder or archive (ZIP, 7z, RAR) of DATs: a lot of No-Intro, Redump or TOSEC DATs, or MAME software lists |
| `--dat-recursive` | Also reads the DATs of the subfolders of the folder of DATs; an archive is always read whole |
| `--dat-only <name>` | Only audits this DAT of the lot (see `run`). Repeatable |
| `--categories <file>` | Category file of the MAME machines |
| `--ratings <file>` | Rating file of the MAME machines |

`audit` reads neither the source nor the destination, and only writes the report: a stopped audit (Ctrl+C) or a report
that cannot be written (code 4) leaves no file. It therefore checks neither the identification of the files (checksums,
archives, copier headers) nor the transfers: for those, run a simulation on a collection. On a complete TOSEC pack (more
than 4,000 DATs, a million games), it takes about a minute, and the JSON report weighs several hundred MB: prefer the
CSV, or `--dat-only` for a few DATs.

### Content of the report

Each game of each DAT (a set per MAME machine) has a line of the CSV, or an entry of the JSON:

| Field | Content |
|---|---|
| `dat`, `game` | The DAT and the name of the game in the DAT |
| `title`, `game_key` | The title read from the name, and the key that gathers the releases of a same game: two games of the same key are decided between by 1G1R |
| `roms`, `size_bytes` | The number of its ROMs (those never dumped do not count) and their total size |
| `version`, `publisher`, `date`, `system`, `country`, `language`, `dump_status` | What the name tells of the release |
| `status` | `valid` (kept), `excluded` (left out by a filter or by 1G1R) or `duplicate` (another dump of a disk 1G1R keeps) |
| `status_reason`, `status_reason_key` | The reason, as the simulation table shows it (in the language of `--lang`), and its key, the same in every language, to filter on (`reason.1g1r_discarded`, `reason.crack_excluded`...) |
| `is_1g1r_winner`, `winner`, `eliminated_by` | Whether the game is the release 1G1R keeps; otherwise the release that left it out and the criterion that decided (`language`, `country`, `good_dump`...; empty for a game a filter leaves out) |
| `sorted_with`, `also_in`, `duplicate` | For a lot: see [Duplicates between DATs](#duplicates-between-dats) |
| `same_dat_games` | The other games of the same DAT that hold one of its ROMs (a compilation and its games, for instance) |
| `anomaly` | See [1G1R anomalies](#1g1r-anomalies) |

In the CSV, the lists are joined by ` | `. The JSON leaves the empty fields out. It also gives, for each DAT, its
numbers of games kept and left out, by reason (`reasons`) and by 1G1R criterion (`eliminated_by`), then the list of the
ROMs shared between DATs (`shared_roms`), the anomalies (`anomalies`) and the totals (`summary`). The field
`settings.one_game_one_rom` tells whether 1G1R actually decided between the releases.

### Duplicates between DATs

In a sort with a lot, each file is written with the **first DAT of the lot** (in the order of their paths) that knows it
by its size and CRC32 (and its SHA-1, when it is verified). The tracks of a `.cue`, a `.gdi` or a `.ccd` follow their
descriptor. A game whose ROMs another DAT of the lot also knows therefore does not always reach the folder of its DAT.
The report tells it for each game:

* `also_in`: the other DATs of the lot that know one of its ROMs;
* `sorted_with`: the DATs a sort would write its files with, when it is not its own;
* `duplicate`:
  * `elsewhere` when all its files would go to another DAT (the game never reaches its own);
  * `split` when only part of them would (the game is split between two DATs);
  * `shared` when other DATs know its ROMs without its files changing DAT (a DAT that comes after it, or a track that
    follows its descriptor).

The JSON details each shared ROM (`shared_roms`): the games of each DAT that hold it, and the DAT a sort would write
each of their files with. The audit does not read the content of the descriptors: it counts on a descriptor naming all
the ROMs of its game, which is the case in the Redump and TOSEC DATs.

### 1G1R anomalies

When 1G1R decides between the releases (the box is checked and a [priority language or
country](languages-regions-1g1r.md#priority-languages-and-countries) is chosen), the audit checks its choices. The
winners of a game come from a single edition, and each disk (or side of a disk) has a single winner. A game that breaks
one of these rules is reported by a warning, counted in the summary and marked in the report (`anomaly`:
`several_editions` or `two_winners_for_one_medium`); the exit code stays 0. When the box is unchecked, or without a
priority language or country, 1G1R does not act, and the summary says which of the two it is.

The summary, written even with `--quiet`, gives:

* the numbers of DATs and of games kept and left out;
* the five most frequent reasons (by their key);
* for a lot, the shared ROMs and the games a sort would put in another DAT;
* the 1G1R line, then the path of the report.



## Options of `torrent`

`torrent` chooses the files of a torrent to download: those of the releases your settings keep among the ones it holds,
from their names and the DAT alone. Nothing is downloaded. The rules are those of the interface (see
[Torrents](torrents.md)). `--qbittorrent` gives this choice to qBittorrent (see [Sending to
qBittorrent](#sending-to-qbittorrent)).

| Option | Role |
|---|---|
| `-t`, `--torrent <file>` | The `.torrent` file to read (required), not a magnet link |
| `-o`, `--output <file>` | List of the files chosen to write (`.txt`, another extension is refused, code 2). Without it, only the summary is shown |
| `--format <format>` | Form of the list: `aria2` (by default), to give to `aria2c --input-file`, or `paths`, a path of the torrent per line. Needs `--output` |
| `--report <file>` | Report to write besides the list (`.csv`): what is decided of each file of the torrent. Needs `--output` |
| `--include-unknown` | Also chooses the [files unknown to the DAT](torrents.md#files-unknown-to-the-dat) that the filters and 1G1R would keep from their name. Without it, the summary gives their number |
| `--collection <directory>` | Compares the torrent with your collection: the games this folder already holds are not chosen (see [Completing a collection](#completing-a-collection)). Repeatable |
| `--better-versions` | With `--collection`, also chooses the releases your settings prefer to those you have. Without it, the summary gives their number |
| `-p`, `--profile <name>` | Uses a saved profile instead of the settings of the interface |
| `--dat <file>` | DAT file of the torrent, or folder or archive (ZIP, 7z, RAR) of DATs: a lot of No-Intro, Redump or TOSEC DATs. A MAME DAT and software lists are refused (code 3) |
| `--dat-recursive` | Also reads the DATs of the subfolders of the folder of DATs; an archive is always read whole |
| `--dat-only <name>` | Only uses this DAT of the lot (see `run`). Repeatable |

The summary, written even with `--quiet`, gives the number of files to download and their size, then, when there are
some, the files left out, unknown to the DAT or of another size, and the games the torrent lacks. When no file is
chosen, nothing is written and the exit code is 4. The releases forced and the games unchecked in the interface do not
count: the command only follows your settings.

### Completing a collection

With `--collection`, RomSieve reads the files of your collection and only chooses in the torrent what it lacks:

* **The folders** are read with their subfolders, archives included, and never modified. Your games are recognized by
  their content, as in a sort, whatever the names of the files; a CHD or an RVZ is by its name. A folder that does not
  exist is refused (code 3). The source folder of your settings is not read: give it if it is part of your collection.
* **A game you have in a release your settings keep** is not chosen. If the torrent has a better one, the summary says
  so, and `--better-versions` chooses it.
* **An incomplete game** is downloaded again when the torrent has more of its files than you do. Of a game on several
  disks, only the disks you lack are chosen.
* **When your collection already has everything**, nothing is written nor sent to qBittorrent, and the exit code is 4,
  as whenever no file is chosen.
* **After the download**, sort the files received together with your collection, as two sources, to a new destination,
  when the summary asks for it. A disk received alone does not make a complete game, and a better release only replaces
  yours if the sort sees both.

```bash
romsieve-cli torrent -t set.torrent --dat gb.dat --collection ~/roms/gb --collection /mnt/nas/gb -o list.txt
aria2c --input-file=list.txt --dir ~/downloads
romsieve-cli run --dat gb.dat --source ~/downloads --source ~/roms/gb --source /mnt/nas/gb --destination ~/roms/gb-complete   # simulation
```

### Sending to qBittorrent

With `--qbittorrent`, RomSieve checks the files chosen in qBittorrent (5.0 or later), through its web interface, on
Windows and on Linux. Without `--yes`, it connects to it, shows what would change and exits with code 6.

| Option | Role |
|---|---|
| `--qbittorrent` | Shows what sending the choice to qBittorrent would change, and sends it with `--yes`. `--output`, `--report` and `--include-unknown` can still be used |
| `--qbittorrent-url <address>` | Address of the web interface; by default, the one the window **Send to qBittorrent** of the interface keeps, otherwise `http://127.0.0.1:8080`. An address with a user name or a password is refused |
| `--save-path <directory>` | Folder to download a torrent that qBittorrent does not have yet to; by default, the one of qBittorrent. Full path on the computer it runs on, or in its container (`/downloads`). On this computer, neither it nor the destination of the sort may be inside the other. The preview warns you when qBittorrent does not find this folder |
| `--keep-checked` | For a torrent already there, also keeps the files checked that RomSieve has not chosen |
| `--replace-checked` | For a torrent already there, unchecks the files RomSieve has not chosen, even those you checked by hand |
| `-y`, `--yes` | Sends the choice |

* **Once only**, in the options of qBittorrent, **WebUI** page: turn the web interface on, give it a user name and a
  password, without which it does not start, and check **Bypass authentication for clients on localhost**. For a
  qBittorrent on another computer, create an API key instead (from version 5.2) and give it in the environment variable
  `ROMSIEVE_QBITTORRENT_API_KEY`; without it, the key the interface keeps is used, for the address it is kept with
  alone. Before 5.2, add the address of your computer to **Bypass authentication for clients in whitelisted IP
  subnets**. RomSieve never asks for a password.
* **The torrent stays stopped**, and a running one whose selection changes is stopped: you start it yourself. RomSieve
  deletes neither a torrent nor a file.
* **Files already checked that RomSieve has not chosen**: you have to say what becomes of them, with `--keep-checked` or
  `--replace-checked`. Without either, the command gives the total in both cases and exits with code 2.
* **A file qBittorrent renamed**, because its system refuses its name, is not found: the rest of the choice is sent, the
  command names that file, for you to check, and exits with code 4.
* **When the selection is already the right one**, nothing is changed and the exit code is 0.

```bash
# qBittorrent in Docker or on a NAS, with an API key kept out of the history of the shell
ROMSIEVE_QBITTORRENT_API_KEY="$(cat ~/.qbt-key)" romsieve-cli torrent -t set.torrent --dat gb.dat --qbittorrent \
  --qbittorrent-url http://nas:8080 --save-path /downloads/roms --yes
```

### Content of the report of a torrent

A line per file of the torrent, in its order, then a line per game your settings would keep and that the torrent lacks:

| Field | Content |
|---|---|
| `number`, `path`, `size_bytes` | The number of the file in the torrent, from 1, its path and its size; for a missing game, the size of its ROMs alone |
| `status` | `chosen`, `excluded` (left out by a filter or by 1G1R), `owned` (already in your collection, when it is compared with the torrent), `size_differs` (of another size than the DAT's), `unknown` (no game of this name in the DAT) or `missing` (a game the torrent lacks) |
| `match` | What tells the game of the file: `rom_name`, `game_name` (the archive or the disc image), `former_name` (a former name of the game, which the DAT has changed since, or another spelling of its title), `folder` or `companion` (a file named after the game that the DAT does not list); `kept_by_name` for a file unknown to the DAT that the options would keep from its name, only chosen with `--include-unknown` (the interface may also write `chosen_by_hand`, for another unknown file you checked) |
| `game`, `dat`, `other_dats` | The game and its DAT; the other DATs of the lot that know this name, when nothing settles it |
| `reason`, `reason_key` | Why the release is kept or left out, in the language of `--lang`, and the key of this reason, the same in every language |
| `better_version` | For a file chosen, the better release of the DAT that the torrent lacks |
| `sort_issue` | Why the sort will not identify the file once received: `chd_by_name_off` (CHD, with **Identify CHDs by their name** unchecked), `rvz_not_read` or `companion` |
| `owned_version` | With `--collection`, the release of the game you have |

## Options of `patches`

`patches` takes the options of `run` that choose what is simulated (`--profile`, `--source`, `--destination`, `--dat`,
`--dat-recursive`, `--dat-only`, `--dir-dat-mirror`, `--chd`, `--patches`, `--categories`, `--ratings`, `--frontend`),
without writing anything into the destination. It requires a folder of the patches and a DAT (code 3 otherwise), and
refuses a MAME sort. It applies the patches even when **Apply the patches** is unchecked in the settings.

| Option | Role |
|---|---|
| `--link <patch>` | Applies this IPS, xdelta or PPF to the ROM `--rom` gives, whatever its name and its readme say (see [Choosing the ROM of a patch](patches.md#choosing-the-rom-of-a-patch)). One per command; refused for a UPS, a BPS or a PPF whose extract a single ROM has, which designates its own ROM, and for an xdelta made from a descriptor (code 2) |
| `--rom <ROM>` | The ROM of `--link`: its name, or the CRC32 of the form the patch was made for (8 hexadecimal digits). A ROM with a copier header has two forms: its name is refused (code 2), with its two CRC32 |
| `--ignore <patch>` | Sets this patch aside, whatever its format: the next simulation does not apply it (see [Not applying a patch](patches.md#not-applying-a-patch)). Repeatable |
| `--auto <patch>` | Forgets your choice for this patch: it applies again from what it records, its name or its readme. Repeatable; refused for a patch without a choice (code 2) |
| `--name-from-notes` | Shows the name each IPS applied thanks to its readme would take, with the CRC32 of its ROM (`Hack.ips` becomes `Hack [47e70e08].ips`), for other tools. An IPS stored in an archive is not renamed. Does not go with the choices (code 2) |
| `-y`, `--yes` | Saves the choices, or renames the IPS of `--name-from-notes`. Without it, the command shows what it would do, and the exit code is 6 |

The list gives:

* for each patch not applied, its reason and the ROMs proposed for an IPS, an xdelta or a PPF, each with what proposes
  it;
* for each patch applied, its ROM and what designates it (the patch itself, the extract it holds, its name, its readme
  or your choice);
* then the patches set aside.

A ROM proposed is never taken on its own: choose it with `--link --rom`, or in the **Patches** window of the interface.
A patch is named by its path in the folder of the patches or by its name, case ignored. An unknown patch, a name several
patches have, a patch that cannot be read or named twice are refused (code 2), and nothing is saved. Your choices go to
`patch_links.json`, next to the settings file in use (`--config`): no file of a patch is changed. A choice that cannot
be saved, or a renaming refused (a name already taken, for example), gives the code 4.

## Options of `retroachievements`

`retroachievements status` shows:

* where the API key comes from: the environment variable, the file of the interface, or none, never the key itself;
* each downloaded system with its RetroAchievements number, its number of games and the date of its data;
* if RetroAchievements asked to wait, the date from which an update is possible again.

It does not reach the network.

`retroachievements update` downloads the data the options of the [RetroAchievements](filters.md#retroachievements) frame
compare, as the **Update the data** button of the [preferences](settings-and-profiles.md#retroachievements) does, with
the same rules:

* one system at a time;
* no system downloaded less than 24 hours ago asked again (not an error: the line of the system says *already up to
  date*);
* nothing before the date RetroAchievements gave;
* stop at the first refusal.

With that button, it is the only way RomSieve reaches the network for this data.

| Option | Role |
|---|---|
| `--all-systems` | Downloads every system whose hashes RomSieve computes, not only those of the No-Intro DATs of the settings |
| `-p`, `--profile <name>` | Takes the DATs of a saved profile instead of those of the settings of the interface |
| `--dat <file>` | DAT file, or folder or archive of DATs, whose systems are downloaded |
| `--dat-recursive` | Also reads the DATs of the subfolders of the DAT folder |
| `--dat-only <name>` | Only takes this DAT of the lot (see `run`). Repeatable; without it, the DATs kept of the lot |

Only the No-Intro DATs of a [covered platform](filters.md#covered-dats) have a system; without any, and without
`--all-systems`, the command exits with code 3. The key comes from the environment variable `ROMSIEVE_RA_API_KEY`,
otherwise from the `retroachievements.json` file the interface saves, next to the settings file used (`--config`);
without a key, the command exits with code 3. There is no option to give it, which would stay in the history of the
shell, and the command line never writes it. The data goes into `retroachievements_cache.json`, next to the checksum
cache.

A refused key, a wait asked by RetroAchievements, a server or network error give code 4; the lines of the failed systems
show even with `--quiet`, and the systems already downloaded keep their data. **Ctrl+C** stops the update (code 5) while
keeping the systems already downloaded.

```bash
# In a script, the key only goes through the environment, read here from a file only you can read
ROMSIEVE_RA_API_KEY="$(cat ~/.ra-key)" romsieve-cli retroachievements update --profile "Game Boy" --quiet
```

`run` has no RetroAchievements option: it reads the data already downloaded when **Use RetroAchievements data** is
checked in the settings or the profile.

## Options of `run`

| Option | Role |
|---|---|
| `--execute` | Actually sorts. Without it, nothing is written. |
| `-p`, `--profile <name>` | Uses a saved profile instead of the settings of the interface |
| `-s`, `--source <folder>` | Source folder. Repeatable: several sources sorted together, in this order, which replace all those of the settings; the summary names them, even with `--quiet` ([Several sources](sources.md#several-sources)) |
| `-d`, `--destination <folder>` | Destination folder |
| `--dat <file>` | DAT file, or folder or archive (ZIP, 7z, RAR) of DATs: a lot of No-Intro, Redump or TOSEC DATs, or MAME software lists; an archive of a single DAT is that DAT ([DATs in an archive](naming-conventions-and-dats.md#dats-in-an-archive)). Once only. |
| `--dat-recursive` | Also reads the DATs of the subfolders of the folder of DATs (a lot); an archive of DATs is always read whole |
| `--dat-only <name>` | Only sorts with this DAT of the lot, named by the name of its header, case ignored. Repeatable; replaces the DATs unchecked in the settings. A name the lot does not have is refused (code 2), with the names of the lot |
| `--dir-dat-mirror` | Places the folder of each DAT of the lot under the folders of its path in the folder or the archive of DATs. Refused (code 2) when **A folder per DAT** is unchecked in the settings, or with a frontend (`--frontend`, or that of the settings) |
| `--chd <folder>` | Folder of the CHDs of a MAME collection, when they are not in the source |
| `--patches <folder>` | Folder of the [patches](patches.md) (IPS, UPS, BPS, xdelta, PPF) to apply to the identified ROMs, even when **Apply the patches** is unchecked in the settings |
| `--patch-only` | Only writes the patched versions of the games that have one: neither their original ROM, nor (with 1G1R) the ROM kept for their game |
| `--no-patches` | Applies no patch, without changing the folder of the patches of the settings (refused with `--patches`, code 2) |
| `--categories <file>` | Category file of the MAME machines (`catver.ini`, `catlist.ini`) |
| `--ratings <file>` | Rating file of the MAME machines (`bestgames.ini`) |
| `--mode <mode>` | `copy`, `move`, `hardlink`, `symlink` or `zip` |
| `--preserve-archives` | Preserves single-game source archives without extracting them (copy, move, hardlink, symlink modes) |
| `--frontend <frontend>` | Puts each DAT into the folder this frontend gives its platform ([For a frontend](destination-and-transfers.md#for-a-frontend)): `none`, `batocera`, `retropie`, `es-de`, `recalbox` or `mister`. Replaces the frontend of the settings for the run; another value is refused (code 2), with the list |
| `--append` | Completes a non-empty destination |
| `--purge` | Purges a non-empty destination first (requires `--execute` and `--yes`) |
| `-y`, `--yes` | Confirms a purge or an undo (and, with `patches`, a renaming) |
| `--force-foreign-purge` | Allows purging a folder without the `.romsieve` marker |
| `--report <file>` | Exports the report (`.json` or `.csv`) |
| `--miss-list <file>` | Exports the missing ROMs (`.txt` or `.csv`, requires a DAT) |
| `--fixdat <file>` | Exports the fixdat of the missing ROMs (requires a DAT); with MAME software lists or a lot of DATs, the folder where a fixdat per list or per DAT is written (`fixDat_megadriv.xml`...) |

Options common to all commands:

| Option | Role |
|---|---|
| `--config <file>` | Another settings file. Its profiles, journals, crash reports and checksum cache are those next to it. |
| `--lang <fr\|en\|es>` | Language of the messages (by default, the one of the interface, otherwise English) |
| `-q`, `--quiet` | Shows only warnings, errors and the summary |

Every other setting (filters, 1G1R, pattern, folder of the patched versions, conflicts...) comes from the settings file
or the profile: prepare it in the interface, then save it as a profile.

With a [lot of DATs](naming-conventions-and-dats.md#several-dats), the summary gives, after the totals, a line per DAT
with a game found (*Nintendo - Game Boy: 12 games found, 14/1600 ROMs (0.9 %)*), then the number of the other DATs. With
`--miss-list` or `--fixdat`, a line counts the complete DATs and those without any game found, which have nothing to
export.

When the patches are applied, a line of the summary counts the patched versions and the patches not applied (*Patches: 2
patched versions, 1 patch not applied.*); each patch not applied has its line in the log.

With a [frontend](destination-and-transfers.md#for-a-frontend), the summary ends with *Frontend: MiSTer*, followed by
the notes of the run, even with `--quiet`: the DATs that keep their name for want of a platform, the archives the
frontend does not read, and the folders that gather several DATs.

With the [RetroAchievements data](filters.md#retroachievements), the summary says so (*RetroAchievements: data used by
the 1G1R criterion*, with *only the recognized versions kept* when the filter is checked), followed by the
RetroAchievements lines of the run, even with `--quiet`. They give the date of the data, and for each DAT the files
recognized and not recognized, or why nothing was compared.

## Safeguards

* Without `--execute`, nothing is written.
* Each source must exist and the DAT must be found. Two sources may not overlap (the same one twice, or one inside the
  other with a recursive scan), and the destination may overlap neither a source, nor the folder of the patches. When
  the patches are applied, a folder of the patched versions that would leave the destination (absolute path, `..`,
  `_purged` as first folder...) is refused with code 3, for `run` as for `patches`. A folder of DATs the sort would
  refuse (two DATs of the same name, a DAT of MAME machines, software lists mixed with other DATs, every DAT unchecked)
  is refused before anything else, with code 3.
* A real sort into a non-empty destination requires `--append`, or `--purge --yes`; a folder without the `.romsieve`
  marker also requires `--force-foreign-purge` to be purged. **Add to a non-empty destination**, checked in the
  configuration or the profile, does not replace `--append`, just as the interface still asks for a confirmation; and
  `--purge --yes` purges the destination even when this option is checked.
* `undo` only shows the sort to undo until `--yes` is added. After an incomplete undo (a locked file, an occupied
  original place), `undo --yes` resumes the operations left only.
* `patches` saves no choice and renames nothing without `--yes`; `--name-from-notes` only touches the name of the IPS of
  the folder of the patches.
* `quarantine --empty` requires `--yes`, and only touches the quarantine of a destination marked by RomSieve: the
  deleted content can no longer be put back by undoing the sorts that purged it.
* `dat`, `audit` and `torrent` read neither the source nor the destination; `torrent --collection` reads the folders
  given, without modifying anything in them.
* Only `retroachievements update` and `torrent --qbittorrent` reach the network, the latter at the address of your
  qBittorrent alone; no command shows or writes an API key.
* `torrent --qbittorrent` changes nothing in qBittorrent without `--yes`.
* **Ctrl+C** stops the run cleanly: the file being written is removed.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | Unexpected error (a crash report is saved in `crashes/` next to the settings, and its path printed) |
| 2 | Invalid arguments (unknown option, invalid value, incompatible options, `--dat` repeated, `--dat-only` without a lot or of a DAT not in it, `--dir-dat-mirror` without a folder per DAT or with a frontend, `--frontend` of an unknown value, unsupported export format (including an `audit` report neither `.json` nor `.csv`), `dat --names` with an output `.xml` or `.dat`, `dat --output` over the DAT read, `torrent --output` that is not a `.txt` or would replace the torrent or the DAT, `torrent --report` that is not a `.csv`, `torrent --format` or `--report` without `--output`, `--better-versions` without `--collection`, an option of qBittorrent without `--qbittorrent`, files already checked in qBittorrent without `--keep-checked` or `--replace-checked`, `patches --link` without `--rom`, of a patch that designates its own ROM or was made from a descriptor, or of an unknown, ambiguous or two-form ROM, `patches` of an unknown or ambiguous patch, `--auto` without a saved choice, `--name-from-notes` with a choice, `--no-patches` with `--patches`) |
| 3 | Invalid configuration (settings file or profile missing or unreadable, source, DAT or destination not found, folder or archive of DATs refused, DAT or `.torrent` that cannot be read, MAME DAT with `torrent`, folder of `--collection` not found, overlapping folders, pattern that starts with `_purged` or `.romsieve`, folder of the patched versions that would leave the destination, `retroachievements update` without a key or without a system to download, malformed address or key of qBittorrent, folder of `--save-path` refused) |
| 4 | Finished, but some files are in error (including a sort stopped by a full destination or a journal that cannot be written), an export failed (or `dat` kept no game, or `torrent` chose no file), some operations could not be undone or some items of the quarantine could not be deleted, `retroachievements update` failed (key refused, wait asked, server or network error), qBittorrent cannot be reached, refused, or renamed files chosen |
| 5 | Cancelled (Ctrl+C) |
| 6 | Confirmation required (`--yes`, `--append` / `--purge --yes`, `--force-foreign-purge`, `quarantine --empty`, `patches --link`, `--ignore`, `--auto` or `--name-from-notes`, or `torrent --qbittorrent` without `--yes`) |
| 7 | Nothing to undo |

For instance, in a script:

```bash
romsieve-cli run --profile "Daily" --execute --append --quiet
case $? in
  0) echo "Sorted" ;;
  4) echo "Sorted with errors, see the log" ;;
  *) echo "Not sorted" ;;
esac
```
