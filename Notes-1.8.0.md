RomSieve 1.8.0 shows you the games of a torrent before you download them, lets you choose the releases you want, or only
those your collection lacks, and checks their files in your qBittorrent. It also leaves the files still being downloaded out of your sorts, and helps you find the disc a PPF patch was made
for. Your settings, profiles and journals stay as they are, and a sort made with an earlier version can still be undone.

## New

### Files to download from a torrent

- **Choose before you download.** Give RomSieve a `.torrent` file and its DAT: it applies your filters, languages,
  countries and 1G1R to the releases the torrent holds, from their names alone, and tells how many files to download and
  their size. **Open a torrent…**, at the **Collection** step.
- **Every game in the simulation table**, as those of your collection: why a release is kept or left out, the search, the
  status filters, the view grouped by game. Right-click a release to prefer it to the one 1G1R chose, uncheck the games you do
  not want: the total to download follows.
- **Download…**, in place of the sort button, then gives the files to qBittorrent, to aria2 or to another program: always
  those the table shows.
- **The releases you forced are not forgotten**: when you later simulate the folder the files arrived in, RomSieve
  recognises them there and, if your filters would leave one out, offers to force them in that sort too.
- **Straight into qBittorrent**: RomSieve checks these files there for you (see below).
- **A list for aria2**, which then only downloads the files chosen, or the **paths** of these files, to tick them in
  another program.
- **A report** on request (`.csv`), with your choices: each file of the torrent, its game, why it is chosen or left out, the better
  release the torrent lacks, and the games you would keep that it does not have.
- **Games whose title has changed since the torrent** can be chosen too: before anything is written or sent, a window
  suggests the files the DAT does not know but that your settings would keep from their name. You check them one by
  one, see which already have another file of the same title, and can take back one of the others; the total to
  download follows. A file that is only another version of a game already chosen, as `(v1.1)` next to `(v1.0)`, is not
  suggested, so that you do not download both. The sort then identifies the files by their content. On the command line,
  `--include-unknown` takes all those suggested.
- **With a pack of DATs too**, for a torrent that covers several platforms. With **1G1R across the DATs of a platform**, a game
  that several of them keep is only downloaded once.
- **On the command line**: `romsieve-cli torrent --torrent <file> --output list.txt`.
- RomSieve downloads nothing itself, and a list is made without reaching any network.

### A torrent to complete your collection

- **Compare with My Collection**, above the table, reads the games you already have, in your sources, your destination or any
  other folder, and only leaves to download what they lack. Your files are recognised by their content, whatever their
  names, and nothing is modified there.
- **Your releases and those of the torrent are judged together**, by your filters and 1G1R: a game you have in a release you
  would keep is not downloaded again, not even for a better one. **Also download better versions** takes these too, or
  force the release of a single game.
- **Only the missing disk** of a game on several disks is downloaded. A disc some tracks of which are missing is
  downloaded as a whole.
- **You see where each game is**: a game you have is shown as a duplicate, with its file on your disk.
- **The same torrent, in several times**: the files already checked in qBittorrent whose games you have are counted apart,
  since unchecking them would stop sharing them.
- **On the command line**: `--collection <directory>`, as many times as needed, and `--better-versions`.

### Files checked in qBittorrent

- **Send to qBittorrent** gives the files chosen to qBittorrent 5.0 or later, through its web interface, on this computer,
  on a NAS or in Docker. The torrent is added there if needed, with only these files checked.
- **Choose the folder**: with a qBittorrent on another computer or in Docker, **Browse...** shows the folders qBittorrent
  itself sees, instead of a path to type.
- **Where the files go**: you are told the folder they wait in until the download is complete, and warned when qBittorrent
  does not find the folder of the torrent, as a folder of your NAS that its Docker container does not share.
- **You see what will change first**: how many files will be checked, their size, and the files already checked that
  RomSieve did not choose, to keep or to uncheck.
- **You stay in charge.** The torrent is left stopped, for you to start it. RomSieve starts and removes no torrent and
  deletes no file.
- **More games later?** Make the choice again with the same torrent: only what is missing is checked.
- **No password.** On the same computer, qBittorrent can let RomSieve in without one; elsewhere, use an API key
  (qBittorrent 5.2 or later). RomSieve only connects when you ask for it, at the address you gave.
- **On the command line**: `romsieve-cli torrent --torrent <file> --qbittorrent` shows what would change, and `--yes` sends
  it.

### Downloads under way

- **A file still being downloaded is no longer sorted**, nor copied into `_unmatched/` as a bad file: a file with a
  `.aria2` file next to it, or ending with `.!qB`, `.part` or `.crdownload`. The log names it, and a game on disc waits
  until all its tracks are there.

### PPF patches without the name of their ROM

- **The disc is found by a trial.** Many PPF say nothing of the game they were made for. RomSieve now tries them in memory
  on your identified discs, and the **Patches** window proposes first the one whose checksums agree, even when the patch
  has an unrelated name. All that is left is to confirm it: no patch is applied to a ROM found this way without you.
- **Games in several discs**: a patch named `Disc 2` is proposed the second disc first.

## Changes

- The text of the messages can be selected, to copy a path or a command.
- The user guide is easier to read: shorter sentences, lists, the special cases set apart at the end of each section,
  and a contents page in four groups. Two pages are new: **Sources**, for the folders to sort, and **Torrents**, for the
  files to download from a torrent. The settings an earlier version leaves behind are told in one place, in **Settings
  and profiles**.

## Fixed

- A disc whose files were renamed, by you or by a newer DAT, is identified again: its `.cue` or `.gdi`, which still names
  the tracks the former way, made the whole game non-conforming. RomSieve puts the names of the DAT in it, checks that the
  result is the very file of the DAT, and writes it corrected, in ZIP archives too.
- Hacks that come with the same file for each disc can now be applied to each of them: choosing the ROM of one no longer
  chooses it for the others.
- The preview of the directory tree showed the archives of the source under their own names, while the sort writes the
  files they hold. It now says so, and so does the sentence under **Copy**: check **Preserve single-game archives** to
  write the archives of a single game as they are.

## Good to know

- The sort of the files received applies your filters again, and never forces a release without asking: the question about
  those you forced in the torrent comes after a simulation, with the same DAT file, and not in the command line.
- After completing games you had in part, or taking better releases than yours, sort the downloads together with your
  collection, as two sources, to a new destination: the message at the end says when. The comparison itself is not
  kept once RomSieve is closed.
- The choice of the files of a torrent needs a DAT of about its date. The most common renames are recognised (`(v1.1)`
  now `(Rev 1)`, `(Europe)` now `(Europe, Australia)`, `(No EDC)` now without a tag, another punctuation of the title), but a
  game whose title has changed is unknown: it is only chosen if you keep it checked among the unknown files.
- The web interface of qBittorrent must be turned on once, in its options: the guide gives the steps. The API key is kept in
  plain text in `qbittorrent.json`, next to your settings, and never goes into a profile nor a log.
- A magnet link does not hold the list of the files: the `.torrent` file is needed. A torrent in version 2 only cannot
  be read.
- An archive that holds a whole set is a single file: nothing can be chosen inside it. MAME DATs and software lists are
  not covered.
- A `.aria2`, `.!qB`, `.part` or `.crdownload` file left by a download you gave up keeps its game out of the sorts:
  delete it.
