RomSieve 1.5.0 sorts several source folders in one pass, and adds an audit of the catalog that tells, without any ROM,
what your settings keep of each game of a DAT or a pack of DATs, and why. Frontends gain an option that writes a game
several DATs of a platform keep only once, and MiSTer gets the folder of the core of each computer. 1G1R now tells apart
the different TOSEC games that share a title. Your settings, profiles and journals stay as they are, and a sort made
with an earlier version can still be undone.

## New

### Several sources

- **One sort for a scattered collection.** **Add a source…**, in the **Source** frame of the **Collection** step, adds
  one or more folders: several disks, a NAS, a folder of recent downloads, an older collection to merge. You can also
  drop them on the frame from your file manager, or paste them with **Ctrl+V**.
- **Sorted together**, as if they were the subfolders of one folder: 1G1R chooses the best release of each game among
  all the sources, a file found in two sources is written once, a multi-disc set is completed from one source to
  another, a MAME set found twice is taken from the most complete copy, and the Miss List, the fixdat, the DAT of your
  collection and the statistics cover them all. The order of the sources only decides between copies of the same file.
- **A numbered list** from two sources on: ▲ and ▼ change the rank of a source, ✕ removes it, a double click or **F2**
  edits its path, and a ⚠ marks a source the sort would refuse, with the reason in its tooltip.
- **Every source is checked.** RomSieve does not sort while a source cannot be found (an unplugged disk, a share out of
  reach), since 1G1R would choose among an incomplete collection. It refuses the same source twice, a source inside
  another one with a recursive scan, and a destination that overlaps any of them, links and junctions included.
- **On the command line**, `--source` is repeatable: `romsieve-cli run -s /roms/incoming -s /mnt/nas/roms --execute`.
  The sources given replace those of the settings, in their order.

### Audit of the catalog

- **Your settings, game by game.** **Export** → **Audit of the catalog (no source)...** opens a window that applies your
  settings (filters, languages and countries, 1G1R, DATs checked) to every game of the DAT, without reading the source
  nor writing any file. It is available as soon as a DAT is chosen, without a simulation.
- **For each game**: kept or left out, the reason, the release 1G1R prefers and the criterion that decided. Filter the
  list (**Kept**, **Excluded**, **1G1R duplicates**...) and search it like the simulation table.
- **Duplicates between DATs.** For a pack of DATs, the audit tells which games share ROMs with other DATs, and with which
  DAT a sort would write their files: a sort only writes such a file with the first DAT of the lot that knows it.
- **1G1R anomalies**, such as winners from several editions or two winners for one disk, are reported.
- **Export the report…** writes the audit as CSV (one line per game) or JSON (detailed, with the shared ROMs and the
  anomalies). A complete TOSEC pack, more than 4,000 DATs and a million games, takes about a minute.
- **On the command line**: `romsieve-cli audit --dat <file or folder> --output <report>.csv` (or `.json`).

### Frontends

- **1G1R across the DATs of a platform**, a new box beside the **Frontend** list (with a lot of DATs and a frontend):
  a game that several DATs of one platform and one convention keep is written once, with the best version by the 1G1R
  criteria. The CAS, DSK and ROM DATs of the MSX, or the genre DATs of the C64, no longer write a game two or three
  times in `MSX` or `C64`. The **Preferred media type** criterion chooses between the formats. It is off by default.
- **MiSTer computers.** RomSieve now knows more than a hundred platforms, among which the computers and the small
  consoles that have a MiSTer core (`Apple-II`, `BBCMicro`, `C16`, `PC8801`, `ChannelF`...). A core that runs several
  systems gets all their DATs: the Dragon goes into `CoCo2`, the Famicom Disk System into `NES`, every MSX into `MSX`.
- **Formats the MiSTer cores load.** The simulation warns once per DAT and extension when a file written is not one the
  core of its folder loads, for instance a `.p00` in `C64` or an `.a2r` in `Apple-II`.
- **A folder per game.** Two different games of the same title no longer share the folder of a game (multi-disk, or disc
  game): each takes its year and its publisher, `Boom (1991)(Brainstorm)/` and `Boom (1996)(Comgame)/`.

### DAT categories

- **Uncategorized**, a new box at the end of the **DAT categories** section, stands for the games a DAT that files its
  games leaves without category: the Super Nintendo DAT of September 2026 files neither `Super R-Type` nor
  `Final Fight 3 (Europe)` under `Games`. Uncheck it to exclude them, so that with **Applications** alone checked, only
  the applications are left. It is checked by default, which changes nothing.

### Collection step

- **Drag and drop.** A DAT file, a folder or an archive of DATs can be dropped on the **DAT catalogue** frame.
- The information line of a lot names the DATs checked when there are three at most.

## Changes

- **TOSEC results may change for existing configurations**, as 1G1R reads the TOSEC names more closely:
  - **different games that share a title are both kept.** Two publishers whose names share no word are two games when
    three years or more separate their releases, or when the year of one is unknown: `Kalah (1980)(Cursor Magazine)`
    and `Kalah (1989)(RUN-IDG Communications)`. A localized edition three years or more away from every game of its
    title is another game too: `Tank (1984)(Hebdogiciel)(fr)` and `Tank (1987)(Ocean)`. Re-releases and re-release
    labels stay releases of the nearest game;
  - the original edition of a game ranks before its re-release by a label that only re-released (Kixx, Encore,
    Hit Squad...): `Dragon's Lair (1986)(Software Projects)` rather than `(1990)(Encore)`;
  - a release whose name gives neither a country nor a language counts as **World** (`WO`) when your priority
    countries hold it, at its place, instead of coming after every country;
  - with a chosen ZX Spectrum model, a Timex version, which no Spectrum runs, is now excluded. With **Every machine**,
    it stays a game of its own.
- **More TOSEC names are read** instead of being non-conforming: a compilation named title by title
  (`Buggy Boy (1988)(Elite) & Ikari Warriors (1987)(Elite)`), the files TOSEC has not identified (`ZZZ-UNK-…`), new
  media (*File 1 of 3*, *Side 1 of 2*, *Disk A*), the ZX Spectrum Hobeta files, a ROM whose name follows no convention
  (read from the name of its game in the DAT), and the free software licences (`(MIT)`, `(GPLv3)`, `(CC BY 4.0)`...)
  of **Public domain and freeware**. The files of a program in several parts are one game, complete when all its files
  are there.
- **Allow modified releases [cr, t, h] if no clean version exists** now only lets the modified releases through:
  translations, development versions and public domain releases stay excluded when their boxes are checked.
- **Complete sets only** prevails over **Still keep the games that exist in none of these languages**: a game none of
  whose releases is complete is never kept by that fallback, and its reason is that of its completeness.
- A complete set that loses to a set of more disks is no longer called incomplete: "complete set of 4 disks preferred
  to a complete set of 2 disks".
- **More No-Intro demos and re-releases are recognized**: `(Auto Demo)`, Steam, Switch, and compilations such as
  `(Namco Museum Archives Vol 1)`. An unofficial release left out by its filter now says so ("Unofficial release
  excluded").
- **In a lot of DATs**, a DAT that knows a file by its size and CRC32 wins over one that only knows its CRC32: a C64 and
  an Atari ST disk image that share a CRC32 each go to their own DAT.
- The 1G1R reason names the winner as the sort writes it, by its name in the DAT or by its own name, never by that of
  its archive.
- **The log** is emptied at the start of each simulation and each sort, so that their lines never mix. The lines of an
  earlier run stay in its file, whose path the last line of the log gives.

## Downloads

- Windows x64: `RomSieve-1.5.0-win-x64.zip`
- Linux x64: `RomSieve-1.5.0-linux-x64.tar.gz`

Each archive holds the interface (`RomSieve`) and the command line (`romsieve-cli`). Both are self-contained, so no
.NET installation is needed. The archive also holds the user guide in English and French, which opens in a browser
(`docs/index.html`), and the licenses of the third-party components. Check a download with
`sha256sum -c <archive>.sha256`.

## Good to know

- **Windows:** the executables are not signed, so SmartScreen may warn on the first launch.
- **Linux:** RomSieve needs ICU and OpenSSL, plus X11 and Fontconfig for the interface. Most desktops already have
  them, and the user guide (*Installation*) gives the commands to install them. Under Wayland, the interface runs
  through XWayland.
- **macOS** is not supported yet.
- RomSieve provides no game, and no patch. It only sorts the files you already have.
