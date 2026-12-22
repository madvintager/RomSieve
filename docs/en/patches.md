# Patches

A patch is a small file that only holds the **differences** between a ROM and a modified version of it: a translation, a
bug fix, a hack. It is shared instead of the modified ROM, since sharing the ROM would mean sharing the game; each user
applies it to their own copy.

RomSieve applies the patches of a folder to the ROMs of your collection: each patch whose original ROM is identified in
the source gives a **patched version**. It is written in the destination next to the original version, or in a folder of
its own (see [A folder for the patched versions](#a-folder-for-the-patched-versions)). The original ROM is **never
modified**.

A patch only applies to the exact ROM it was made for: same region, same revision, same dump. RomSieve finds it for you
by its checksum (CRC32), which needs a [DAT file](naming-conventions-and-dats.md#dat-files).

## Supported formats

| Format | Extension | Original ROM found by | Checks |
|---|---|---|---|
| **IPS** | `.ips` | your choice, otherwise the CRC32 written in the name of the patch, or in its readme (see [Matching](#matching)) | none: the format records no checksum |
| **IPS32** | `.ips` or `.ips32` | your choice, otherwise the CRC32 written in the name of the patch, or in its readme | none |
| **UPS** | `.ups` | the CRC32 and the size it records | CRC32 of the patch, of the original ROM and of the result |
| **BPS** | `.bps` | the CRC32 and the size it records | CRC32 of the patch, of the original ROM and of the result |
| **xdelta** | `.xdelta`, `.xdelta3`, `.xd3`, `.vcdiff`, `.delta` | your choice, otherwise the CRC32 written in the name of the patch, or in its readme | Adler-32 of each part of the result, when the patch records it (xdelta3 does by default) |
| **PPF** 1.0, 2.0, 3.0 | `.ppf` | the extract of its ROM it holds, if it has one (see [The extract of a PPF](#the-extract-of-a-ppf)); otherwise your choice, then the CRC32 written in the name of the patch, or in its readme; failing that, it is tried on your ROMs to propose its own (see [A PPF without extract](#a-ppf-without-extract)) | the extract and, when the patch records them, the original bytes it replaces; none for the others |

The format is read from the content of the file, not only from its extension. UPS and BPS are the safest: they only
apply to the right ROM and check their result. A damaged or truncated patch is refused before it is applied.

An **xdelta** patch (the VCDIFF format that xdelta3 writes) is often used for the disc images of CD consoles:

* It can be large: RomSieve reads it as it applies it, without loading it in memory, up to 4 GB for the patch and 16 GB
  for the result.
* Like an IPS, it does not record the CRC32 of its original ROM, but it checks each part of its result, which refuses
  the wrong ROM.
* An xdelta compressed with LZMA (`xdelta3 -S lzma`) is read; one compressed with DJW or FGK (`-S djw`, `-S fgk`) is
  refused, with the name of its compression.
* An xdelta made from a descriptor (`.cue`, `.gdi`) holds the whole disc image, not one of its tracks: no ROM is its
  origin, and it is refused.

A **PPF** patch (PlayStation Patch File) is used for the disc images of the PlayStation and the Saturn, sometimes for a
cartridge:

* Three versions exist, all applied.
* It records no checksum of its result.
* Its short description is shown in the **Patches** window.
* A PPF can enlarge the ROM, as an IPS can.

The APS (`.aps`), EBP (`.ebp`), RUP (`.rup`), BSDiff (`.bdf`, `.bsdiff`), PMSR (`.pmsr`) and DPS (`.dps`) formats are
not supported. Their files are never applied, but each one is reported among the patches not applied, with its format,
and can be set aside. The format is recognized from the signature of the file when it has one, otherwise from its
extension: an APS named `.ips` is reported as an APS. MAME arcade sets and the software of MAME software lists are never
patched.

## Folder of the patches

In the **Collection** step, the **Patches** card has the **Folder of the patches** field, with its **Browse...** button.
It is always shown, whatever the convention. Next to its title, **Manage patches…** opens the **Patches** window on the
last simulation (see [The Patches window](#the-patches-window)); it is greyed out until a simulation found patches.

* The folder is read with its **subfolders**. Only the `.ips`, `.ips32`, `.ups`, `.bps`, xdelta and `.ppf` files are
  applied; those of the formats not supported (see [Supported formats](#supported-formats)) are read to be reported. The
  `.txt` and `.nfo` texts that may give the original ROM of an IPS, an xdelta or a PPF are read too (see
  [Matching](#matching)).
* The patches stored in ZIP, 7z or RAR **archives** of the folder are read too.
* The folder may be inside the source: its files are not sorted as files of the collection. If it is the source itself,
  only the patches are set aside, those of a format not supported included, and your ROMs are sorted as usual.
* The destination must not overlap the folder of the patches, either way: under the **Output** step, a line says so
  (*Overlaps the patches*), and both the simulation and the sort are refused. A purge never touches the folder of the
  patches.

The **Apply the patches** box, next to the title of the card, is checked by default, and checks itself when you choose a
folder with **Browse...**. Unchecked, no patch is applied, but the folder stays in the settings and the profiles for
next time:

* it is not read;
* **Write the patched versions only** and the folder of the patched versions are greyed out;
* the log says that applying the patches is turned off.

The rest does not change: a folder of the patches inside the source is still not sorted as ROMs, and the destination
still may not overlap it, so that a purge never puts your patches in quarantine.

The log of the simulation tells how many patches were found and how many gave a patched version.

## Matching

Only a ROM **identified in the DAT** can receive a patch, whatever its status: a release left out by 1G1R receives its
patch like any other. This is often the case of a translation, made for the Japanese release of a game that 1G1R leaves
out in favour of the American release.

* **Your choice** comes first: an IPS, an xdelta or a PPF you applied to a ROM in the **Patches** window applies to that
  ROM, whatever its name and its readme say. A patch you set aside is never applied (see [Your choices](#your-choices)).
* A **UPS** or a **BPS** designates its original ROM by the CRC32 and the size it records.
* An **IPS** records nothing: without your choice, its name must give the CRC32 of the original ROM, as 8 hexadecimal
  digits, between brackets, between parentheses or apart from the rest of the name
  (`Game (Japan) (T-En) [47E70E08].ips`, `(0x47e70e08)`).
* An IPS whose name gives no CRC32 takes it from its **readme**, if it has one. Most patches give it, in the form
  romhacking.net uses (`File/ROM CRC32: 47E70E08`) or another (`CRC32 : 0x47e70e08`). See [Readme of an
  IPS](#readme-of-an-ips).
* An IPS without a CRC32, neither in its name nor in its readme, is not applied: choose its ROM in the **Patches**
  window (see [Choosing the ROM of a patch](#choosing-the-rom-of-a-patch)).
* An **xdelta** records no CRC32 either: its ROM is found the same way, by your choice, by the CRC32 of its name, or by
  that of its readme. It does tell the size of the file it was made from, at least, and often its name. A ROM smaller
  than that file is never its origin, and the **Patches** window proposes the ROM of that name, then the ROMs of about
  that size (see [Choosing the ROM of a patch](#choosing-the-rom-of-a-patch)).
* A **PPF** that holds an extract of its ROM applies to the ROM of the source that has it, whatever its name (see [The
  extract of a PPF](#the-extract-of-a-ppf)). Without an extract, its ROM is found like that of an IPS; if nothing
  designates it, RomSieve tries the patch on your ROMs and proposes the one it is consistent with (see [A PPF without
  extract](#a-ppf-without-extract)).
* A ROM with a **copier header** (iNES for the NES, 512-byte header for the Super Nintendo, Lynx header) is looked for
  in both forms, with and without its header: a patch made for either finds its ROM. The patch applies to the form it
  expects (see [NES, Lynx and Super Nintendo](#nes-lynx-and-super-nintendo) for the header of the result).
* When several files of the source have the same CRC32, the patch applies to the one the sort writes, otherwise to the
  first in the order of the paths.
* Several patches for the same ROM each give their own patched version.
* A **track** of a game on disc is a ROM like any other: the patch finds it the same way, and the patched version is the
  whole game (see [Games in several files](#games-in-several-files)).

### The extract of a PPF

A PPF 2.0, and about half of the PPF 3.0, hold an **extract** of the ROM they were made for: 1 KB, at the place where
the image of a disc gives its name. RomSieve reads the same place in each identified ROM, without extracting anything
from the archives, and compares.

* **A single ROM** has the extract: the patch applies to it, even if its name or its readme says otherwise. The patch
  checks it again when it is applied, and no other ROM can be chosen for it.
* **Several ROMs** have it (two revisions of the same disc, for example): the CRC32 of its name, or that of its readme,
  tells which. Without it, the patch is not applied, and these ROMs are proposed in the **Patches** window: choose one.
* **No ROM** has it: the patch was made for another game, another disc or another version. It is not applied, and only a
  ROM with the extract would do.
* A PPF 2.0 also records the **size** of its ROM: a PPF made from an image of the whole disc in a single `.bin` does not
  apply to the first track alone, and the reason says so.

### A PPF without extract

A PPF without extract, with no choice of yours and no CRC32 in its name or its readme, is **tried** on the identified
ROMs. The trial is made in memory, during the simulation or the sort: nothing is written, and the patch is not applied.
The ROM it is consistent with is proposed first in the **Patches** window, even if the patch is not named after the
game: `TK3MarshallLaw.ppf` thus leads to *Tekken 3*. All that is left is to confirm it.

The image of a CD is cut into **sectors**, small blocks that each hold a checksum of their content. Many patches only
change a few bytes of a sector, and update its checksum. RomSieve puts these bytes on the sector of your disc and
computes the checksum again:

* **it is right in every sector checked**: the rest of these sectors is that of the disc the patch was made for. The
  disc is proposed first ("The patch is consistent with this disc: 14 sectors checked");
* **it is wrong in one of them**: this is another disc, or another version of the game. It is no longer proposed from
  its name nor from the description of the patch. It still is if the readme names it, and the search always lets you
  choose it.

When the patch records the original bytes it replaces, RomSieve looks for them in the ROM instead, that of a cartridge
included ("This ROM has the original bytes the patch records"). A ROM without them is not proposed: the patch would
refuse to apply to it.

The trial is a very strong hint, not a proof:

* it only covers the sectors the patch changes. Two versions of a game may have them in common: both are then proposed,
  and the readme or the page of the patch usually tells which one to choose. This is why RomSieve never applies by
  itself a patch to a ROM found this way;
* it says nothing of a patch that does not update the checksums of the sectors, or whose sectors leave too little to
  judge. That is the case of sectors written whole, or those at the start of the disc, which the games of a console have
  in common. The ROMs are then proposed from the names, as for an IPS.

The ROMs stored in archives are tried too, those the names designate first, but they have to be decompressed: RomSieve
stops at 8 GB of data for each simulation, and the log then says how many ROMs were not tried. Once taken out of their
archives, they all will be. A patch whose ROM you chose is no longer tried.

### Readme of an IPS

A readme is a `.txt` or `.nfo` text file of at most 1 MB, stored next to the patch: in the same folder of the folder of
the patches, or in the same archive, at the same place. A readme on the disk never comes with a patch stored in an
archive, nor the reverse.

* A readme with the name of the patch (`Game (T-Fr).txt` for `Game (T-Fr).ips`, case ignored) is its own.
* Otherwise, the readmes of a folder or an archive that holds **a single patch** are its own.
* In a folder of several patches, a readme with the name of none comes with none: it does not tell which patch it is
  about.

For the CRC32, RomSieve only reads the lines where the word **CRC** appears, and on them the CRC32 that follow it. A
line of the word that gives none and ends with a colon (`CRC32 of the ISO:`) announces a list: the CRC32 of the lines
that follow it are read too (`US version: B01D3440`), up to the first line that gives none. A readme often also gives
the CRC32 of the patched result: it designates no ROM of the source, and it is ignored. Your choice, then the name of
the patch, always prevail over its readme, and a UPS or a BPS, which records its original ROM itself, never reads its
own. The readme of an xdelta or of a PPF is read the same way.

A readme sometimes gives the CRC32 of a ROM **with and without its copier header**, on two lines (for example
`File CRC32` and `ROM CRC32`). An IPS does not tell which of the two forms it expects: RomSieve does not apply it. The
readme usually tells which form the patch was made for: then choose that form in the **Patches** window (see [Choosing
the ROM of a patch](#choosing-the-rom-of-a-patch)).

The detail panel of a patched version names the readme that gave the CRC32.

A readme often also names the ROM the patch was made for, by its No-Intro name followed by its extension. For instance:
`Make sure to use the "Super Mario Bros. 2 (USA).nes" ROM`, `Mega Man 2 (USA).nes - NOINTRO`, or after
`Database match:`. When no CRC32 designates a ROM of the source, RomSieve **proposes** the ROM so named in the
**Patches** window ("readme.txt gives the name of this ROM"), never applying it on its own. A readme may name another
revision, or a ROM that must be translated first. The name is compared with those of the DAT, case ignored, as a file
name and as the name of the game (a readme writes `.nes` where a DAT without header writes `.unh`). A GoodTools name
(`(U) [!]`) or an approximate one designates no ROM. When the ROM named is in the DAT but not in the source, the reason
of the patch names it.

## The patched version

* **Name**: that of the original ROM, followed by a label of the patch in square brackets, with the extension of the
  original ROM (see [Name of the patched version](#name-of-the-patched-version)).
* **Folder**: the one the original ROM would have in the destination, even when 1G1R leaves it out, or the one the
  **Patched versions** field of the **Output** step gives (see [A folder for the patched
  versions](#a-folder-for-the-patched-versions)).
* **Game**: the patched version belongs to the game of its original ROM. It stays outside 1G1R, multi-disk sets and
  filters: it is never left out instead of its origin, and never leaves it out.
* **Conflicts**: a collision with a file already in the destination follows the chosen conflict mode (see
  [Conflicts](destination-and-transfers.md#conflicts)). If two patches give the same name (the same patch as an IPS and
  as a BPS, for example), the second patched version takes the suffix `_01` whatever the mode: both are written.

### NES, Lynx and Super Nintendo

A patch made for the whole file of a ROM with a copier header gives a result that has one: it is written as the patch
produces it. A patch made for the data without the header gives data alone:

* for the **NES** (iNES header, 16 bytes) and the **Lynx** (Lynx header, 64 bytes), RomSieve writes the header of the
  original ROM in front of them, since most emulators of these systems need it. The patched version starts like its
  original ROM;
* for the **Super Nintendo**, the patched version stays without its 512-byte copier header, which emulators do without.

When such a patch changes the size of the data (a patch that enlarges the ROM), the header is written as it is, and may
no longer give their right size: the log says so for each patched version concerned. A patch made for the whole file,
which can update the header itself, does not have this problem.

The header must still be the one of the original ROM when the patch is applied: a header changed since the simulation
puts the patched version in **Error**, without writing anything.

**Old iNES 1.0 header.** Current NES ROMs have a NES 2.0 header, which gives details in its last bytes. Older patches,
and the CRC32 their readmes and the romhacking.net page of each patch give, were made with the iNES 1.0 header of the
time, where these bytes were zero. Their CRC32 is that of no current file, nor of any ROM of the DAT. RomSieve thus also
looks for each NES ROM under this old header, computed from its own (the data stay the same). A patch made for it then
applies to the ROM read this way, and the result is written as the patch produces it, with the header it holds. The
detail panel says so ("under an old iNES 1.0 header"). A ROM that already has an iNES 1.0 header does not need this
form, and a ROM without a header cannot get it.

### Name of the patched version

The name always starts from that of the original ROM, as the DAT gives it. The region and the revision come from the
DAT, never from the author of the patch, and each patched version sorts next to its original ROM. The label in square
brackets comes from the name of the patch:

| Patch | Original ROM | Patched version |
|---|---|---|
| `Game (Japan) (T-En).bps` | `Game (Japan).sfc` | `Game (Japan) [T-En].sfc` |
| `Game (T-En v1.2).bps` | `Game (Japan).sfc` | `Game (Japan) [T-En v1.2].sfc` |
| `Game (T-En) [47E70E08].ips` | `Game (Japan).sfc` | `Game (Japan) [T-En].sfc` |
| `SMB3_eng_v1.2.ups` | `Super Mario Bros. 3 (Japan).nes` | `Super Mario Bros. 3 (Japan) [SMB3_eng_v1.2].nes` |
| `Alpha (1990)(Ocean)[h Hack].bps` | `Alpha (1990)(Ocean).adf` | `Alpha (1990)(Ocean)[h Hack].adf` |

* What repeats the original ROM is removed: its whole name or its title, when the name of the patch starts with them,
  and its CRC32, with its brackets or parentheses. The parentheses and brackets left are removed.
* Square brackets mark a modified dump, as in TOSEC (`[h]`, `[tr]`): in No-Intro and Redump, parentheses describe an
  official release. For a TOSEC ROM, the label follows the name without a space, as a TOSEC flag.
* A **generic** patch name gives way to another name. Generic names are `patch`, `patches`, `patched`, `hack`, `fix`,
  `translation`, `rom`, `game`, `english`, `eng`, `update`, the name of a format such as `ips` or `xdelta`, or a version
  alone such as `v1.1`. The other name is, in this order:
  1. the name of the archive that holds the patch, or of its folder in that archive;
  2. the name of its folder in the patch folder, if that folder holds no other patch. A folder of several patches sorts
     them, by system or by kind, and tells nothing of each one.

  So `CT Translation/patch.ips` gives `Chrono Trigger (Japan) [CT Translation].sfc`. Without a better label, the generic
  name is kept.
* A patch that gives no label (named as its original ROM, as emulators that apply a patch when they start a game ask)
  takes the label `patched`: `Game (Japan) [patched].sfc`. The patched version never has the name of its original ROM.

### Games in several files

A game on disc is often made of several files: a descriptor (`.cue`, `.gdi`, `.ccd`) and one or more tracks. A patch
only changes one track, nearly always the one that holds the data. The patched version is then the **whole game**, ready
to start:

* the track the patch is for is **patched**;
* the others are **copied** as they are, a second time next to those of the original game: allow the room of a second
  copy of the game, or check **Write the patched versions only**;
* the descriptor is **rewritten** with the names of the new files.

The label of the patch follows the name of the game, before the number of the track:

```
Game (USA) [T-Fr].cue
Game (USA) [T-Fr] (Track 1).bin   (patched)
Game (USA) [T-Fr] (Track 2).bin   (copied)
```

**Several patches for a game.** The patches stored in the same folder or in the same archive, for different tracks of
the same game, make **one version**. An example is a hack that replaces the music, for example, with a patch for each
track. It takes the label of their archive or of their folder. Two patches for the same track, or patches stored in
different places, each give their own version.

**Size of a track.** A patch may change the size of a track when the descriptor gives a file for each track, as the
`.cue` of Redump do. It is refused when the next tracks would move: in a `.ccd`, in a `.gdi` (except for the last track)
and in a `.cue` with a single file for several tracks. Likewise, an IPS or a PPF that writes after the end of a track
that others follow was made for an image of the disc in a single file: it is refused.

**Several discs.** Each disc of a game is patched on its own, and its patched version does not join the `.m3u` playlist
of the game: start it by its own descriptor.

The whole game succeeds or fails together, like any game in several files. The patched tracks are written first, so that
a patch refused while it is written leaves nothing of the patched game. When another file fails after that, the patched
version ends in **Error** (*Incomplete game in the destination*), and **Undo Last Sort** deletes its files.

### Write the patched versions only

Check **Write the patched versions only**, in the **Output** step, under the **Patched versions** field (*Directory
tree* frame), so that a game that has a patched version is only written in that form. With 1G1R, the ROM kept for that
game is not written, even when the patch was made for another release of the game. For instance, a patch made for
`Game (World) (Collection).md`, which 1G1R leaves out for `Game (World).md`, gives the only patched version, and
`Game (World).md` is not written. Without 1G1R, each ROM kept is a choice of its own, and only the original ROM of the
patch is replaced. The table shows a ROM replaced **Excluded**, with the reason *Replaced by a patched version*; a ROM
that 1G1R already left out keeps its reason. With the option unchecked, the ROM kept and the patched version are both
written. The option is greyed out without a folder of the patches, or with **Apply the patches** unchecked.

## A folder for the patched versions

By default, a patched version goes into the folder of its original ROM. The **Patched versions** field of the **Output**
step, in the *Directory tree* frame, under the **Pattern**, puts it elsewhere, for two uses:

* **keeping a clean set**: a DAT manager that checks the folder of a DAT finds no unknown file in it, since the patched
  versions are kept out of that folder;
* **showing the patched versions apart** in a frontend, in a folder of their own or in a subfolder of each game.

The field is a pattern of folders, like the **Pattern** (see [Variables](destination-and-transfers.md#variables)), but
it starts from the **root of the destination**, even with **All at the root**. The folders of a lot of DATs are not
added to it on their own. Its variables take the values of the original ROM (`{title}`, `{dat}`, `{publisher}`…), even
when 1G1R leaves it out, and two variables exist for it alone:

| Variable | Content |
|---|---|
| `{origin_folder}` | The whole folder the original ROM goes into: the folder of its DAT in a lot (under the folders of its path when they are mirrored), then the folders of the pattern; none with **All at the root** |
| `{dat_folder}` | The folder of the DAT of the original ROM in a lot, under the folders of its path when they are mirrored; none for a single DAT, or without **A folder per DAT** |

Each makes up a folder on its own, between two `/`: `{origin_folder}/Patches` is allowed, `{origin_folder}-patches` is
not. Empty, the field (*Next to the original ROM*) gives the same folder as `{origin_folder}`.

Examples with `Chrono Trigger (Japan).sfc`, the pattern `{title}` and a `(T-En)` patch:

| Patched versions | Single DAT | Lot, a folder per DAT | Lot, folders of the DATs mirrored (`No-Intro/`) |
|---|---|---|---|
| *(empty)* | `Chrono Trigger/` | `Nintendo - SNES/Chrono Trigger/` | `No-Intro/Nintendo - SNES/Chrono Trigger/` |
| `Patches/{title}` | `Patches/Chrono Trigger/` | `Patches/Chrono Trigger/` (every DAT together) | `Patches/Chrono Trigger/` |
| `Patches/{dat}/{title}` | `Patches/Nintendo - SNES/Chrono Trigger/` | `Patches/Nintendo - SNES/Chrono Trigger/` | `Patches/Nintendo - SNES/Chrono Trigger/` |
| `{dat_folder}/Patches` | `Patches/` | `Nintendo - SNES/Patches/` | `No-Intro/Nintendo - SNES/Patches/` |
| `{origin_folder}/Patches` | `Chrono Trigger/Patches/` | `Nintendo - SNES/Chrono Trigger/Patches/` | `No-Intro/Nintendo - SNES/Chrono Trigger/Patches/` |

The file keeps its name there, `Chrono Trigger (Japan) [T-En].sfc` (a `.zip` archive in ZIP mode). The `_unmatched`
folder of the non-conforming files stays at the root: a patched version never goes there, since its original ROM is
identified.

* **Insert Variable** inserts a variable at the caret of the field: those of the pattern, then **Folder of the original
  ROM** (`{origin_folder}`) and **Folder of the DAT** (`{dat_folder}`, greyed out outside a lot with **A folder per
  DAT**).
* **Presets**: **Next to the original ROM** (empty field), **Subfolder of the original ROM** (`{origin_folder}/Patches`)
  and **Folder at the root** (`Patches/{dat}/{title}`), which leaves the folder of each DAT without unknown files.
* The field and its menus are **greyed out without a folder of the patches**, or with **Apply the patches** unchecked,
  since nothing patched would be written; the field keeps its value, saved in the settings and the profiles.
* When the patches are applied, the [live preview](destination-and-transfers.md#live-preview) shows, in place of its
  third example, where the patched version of the first one would go: *Patched version: …*.

Nothing is written outside the destination. A folder that would leave it, or write into the folders RomSieve keeps for
itself, is **refused**:

* a path that starts with `/` or `\`, a drive (`C:`), a `..` folder;
* a character forbidden in a name (`< > : " | ? *`);
* `_purged` or `.romsieve` as first folder;
* `{origin_folder}` or `{dat_folder}` that is not a folder on its own.

The preview says why, a line says so under the **Output** step (*Patched folder refused*), and both the simulation and
the sort are refused before anything is written. An unknown variable, a brace without its pair or an `_unmatched` folder
are only a warning of the preview, as for the pattern.

Changing the folder of the patched versions makes the last simulation out of date; the next one marks the patched
versions alone *Changed*. **Undo Last Sort** deletes them, and the folders it empties.

## Transfer modes

| Mode | Patched version |
|---|---|
| **Copy** | A file, written next to the original ROM or in its [folder](#a-folder-for-the-patched-versions) |
| **Move** | A file, written **before** the original ROM leaves the source. With *Write the patched versions only*, the ROM it replaces stays in the source. |
| **Hard link**, **Symlink** | A **copy**: a link cannot hold modified data. The log says so. |
| **ZIP** | An archive of its own, in the TorrentZip format, like that of any other game, in the same folder; for a game in several files, a single archive with the descriptor and all the tracks |

An original ROM stored in an archive is extracted next to the target while the patch is applied, then deleted. The
archive is never modified.

The writing follows the same safety rules as any other (see [Safety, purge and undo](safety-and-undo.md)): the file only
appears under its name once complete, and a stopped or failed sort leaves no truncated file. The CRC32 of the original
ROM is checked while the patch is applied: a ROM modified since it was identified is refused, even for an IPS. For a UPS
or a BPS, the CRC32 of the result is checked too: a wrong result puts the patched version in **Error**, leaving nothing
in the destination. For an xdelta, the Adler-32 of each part of the result is checked as it is written. An xdelta
applied to a ROM other than its own puts the patched version in **Error**, leaving nothing in the destination. Its
reason says so: *The result does not match the patch from byte …: the original ROM is probably not the one of the
patch*. For a PPF, the extract it holds and the original bytes it replaces, when it records them, are compared with the
ROM before anything is written. With **Verify copied files**, the patched version is read again once written.

## Patches not applied

A patch that gives no patched version has its line in the log, with its reason:

| Reason | What to do |
|---|---|
| The original ROM, *name*, is missing from the source (or: a readme designates the original ROM, *name*, …) | The DAT knows this ROM, but the source does not have it: add it to the source. In a lot, the DAT of the ROM follows its name |
| A readme names the original ROM, *name*, which is missing from the source | The readme gives no known CRC32, but names a ROM of the DAT: add it to the source, or check the revision the readme expects |
| No ROM of the DAT has this CRC32: the patch was made for another dump or for a hack | Look for the ROM the readme of the patch asks for; for an IPS, an xdelta or a PPF, choose a ROM for it in the **Patches** window |
| No ROM of the DAT has this CRC32: … or for another form of the ROM than the one the DAT describes (with another copier header, or without) | For the NES, the Lynx or the Super Nintendo, the patch may have been made for the ROM with a header (or another header) when the DAT describes it without, or the reverse: a DAT of the other form will name it. For an IPS, an xdelta or a PPF, choose its ROM and its **Form** in the **Patches** window |
| The patch does not name its ROM itself, and neither its name nor a text that comes with it gives the CRC32 of the original ROM | An IPS, an xdelta or a PPF without extract: choose its ROM in the **Patches** window (see [Choosing the ROM of a patch](#choosing-the-rom-of-a-patch)) |
| The patch seems made for *name*: confirm this ROM in the Patches window | A PPF without extract, tried on your ROMs, is consistent with this one and no other: open the **Patches** window and click **Apply to this ROM** (see [A PPF without extract](#a-ppf-without-extract)) |
| Unreadable patch | The file is truncated, damaged, or is not a patch |
| Unsupported patch format: *format* | RomSieve cannot apply this format (APS, RUP…): apply the patch with another tool, or set it aside to stop seeing it |
| The name of the patch gives the CRC32 of several ROMs of the source | Choose the right ROM in the **Patches** window |
| A readme gives the CRC32 of several ROMs of the source | Choose the right ROM in the **Patches** window |
| A readme gives the CRC32 of a ROM with and without its copier header | Choose in the **Patches** window the form it was made for |
| The ROM you chose for this patch is not identified in the source | It left the source, or the DAT no longer identifies it: choose another one, or go back to the automatic choice |
| The patch writes after the end of the track *name*, which others follow | An IPS or a PPF made for an image of the whole disc in a single file: apply it to that image with another tool, or set it aside (see [Games in several files](#games-in-several-files)) |
| The patch changes the size of *name*, and *descriptor* gives the positions of the tracks | The next tracks would no longer be in their place: this patch needs a `.cue` with a file for each track, like those of Redump |
| The ROM does not have the size the patch expects | It is not the ROM the patch was made for |
| The ROM with the CRC32 *crc* is smaller than the file the patch was made for | An xdelta reads its original file up to a given size: this ROM is not its origin |
| The patch was made from a descriptor, *name*, not from a track: no ROM is its origin | An xdelta made from the `.cue` of a disc image: apply it with another tool, to the whole image, or set it aside |
| No ROM identified in the source has the extract the patch holds of its ROM | A PPF made for another game, another disc or another version: look for the ROM it was made for, or set it aside |
| Several ROMs of the source have the extract the patch holds of its ROM | Choose the right ROM in the **Patches** window: the readme usually tells the version |
| The ROM you chose for this patch does not have the extract the patch holds of its ROM | It is not the ROM the patch was made for: choose one of those proposed, or go back to the automatic choice |

A patch you set aside is not among them: the log says so apart (*Patch set aside at your request*). To silence a patch
nothing fixes, set it aside (see [Not applying a patch](#not-applying-a-patch)).

Without a DAT, the patches are not read: the log says so.

## The Patches window

The **Patches** window shows every patch of the last simulation, and it is where you tell RomSieve what to do with them.
It opens after a simulation:

* from **Manage patches…**, in the **Patches** card of the **Collection** step;
* from "*n* patches not applied" in the banner of the results, or from **View the patches** when no patch was left out;
* from the context menu of a patched version of the table, which selects its patch.

![The Patches window](../images/patches_window.png)

On the left, the patches are grouped by state:

* **ROM proposed** (●): the IPS, xdelta and PPF that apply to no ROM, but for which the simulation proposes a ROM; each
  names it under its name ("→ *ROM* (proposed)");
* **No ROM proposed** (●): the other IPS, xdelta and PPF that apply to no ROM, and that you can choose one for;
* **Applied** (✓): each followed by its ROM ("→ *ROM*"), with "(readme)" or "(your choice)" when its readme or you
  designate it;
* **Automatic choice** (↺): the patches whose choice you just forgot; the next simulation will tell what they do;
* **Set aside** (–): the patches you set aside;
* **Cannot be fixed** (✗): a UPS or a BPS whose ROM is missing, a PPF whose extract no ROM has, a patch that cannot be
  read, whose format is not supported or that was made from a descriptor, etc. The detail gives the reason.

The **search** above the list keeps the patches whose name or folder holds every word, in any order (`-word` leaves
out): `FF3 extra` only shows the patches of the `Extra & Visual Patches` folder of FF3. The groups, their counts and
**See the suggestions** keep only the patches found. The cross clears the search.

On the right, the detail of the patch selected gives the description of a PPF and says in plain words where it stands.
For a patch applied, it says what designates its ROM and the name of its patched version. It then gives its actions:
**Apply to this ROM** and **Do not apply this patch**. Once you made a choice for the patch, its state line ends with a
link that forgets it (see [Not applying a patch](#not-applying-a-patch)). Under it, a line says your last change ("ROM
chosen: …", "Patch set aside", "File renamed to …") and offers **Undo** (see [Your choices](#your-choices)).

The footer counts the patches modified. **Run the simulation again** runs the simulation again, which follows your
choices: the window stays open and shows its results, on the same patch. If you close the window with choices the
simulation has not seen yet, it runs again: the table always shows what your choices give.

## Choosing the ROM of a patch

A UPS, a BPS or a PPF whose extract a single ROM has designates its own ROM and checks it: no other one is chosen for
it. For an IPS, an xdelta or any other PPF, the detail asks **Which ROM is this patch for?**:

* **ROMs proposed**: the identified ROMs whose name or title starts the name of the patch, or that of its archive, or
  that of its folder when the folder holds it alone (`CT Translation/patch.ips`). Generic names (`patch`, `fix`,
  `v1.1`…) do not count. The whole name comes before the title alone, then the ROM the sort writes. For a patch whose
  name or readme designates several ROMs, those ROMs; for a patch applied, the ROM it is applied to. Under each ROM, its
  folder in the source tells two files of the same name apart. A line says why it is proposed ("The name of its archive
  starts with the title of this ROM", "readme.txt designates this ROM", "readme.txt gives the name of this ROM"…). The
  ROMs the readme names come before those of the name of the patch. On the right, its CRC32 (in the DAT) and its status
  in the simulation (**Valid**, **Excluded**, **Duplicate**, as in the table), with its reason in a tooltip. A ROM 1G1R
  or a filter leaves out is proposed too, since a translation is often made for it. The first one is chosen, but never
  applied without your click.
* A **translation** is not made for a ROM already in its language: when the name of the patch has a translation tag
  (`[tr fr]` in TOSEC, `(T-En)`, `[T+Eng]`), RomSieve takes it into account. The ROMs already in that language (from
  their languages, otherwise their country) come after the others, and say so. A patch `Game (T-En).ips` thus proposes
  `Game (Japan)` before `Game (USA)`.
* For an **xdelta**, the ROM that has the name of the file it was made from comes first ("The patch was made from a file
  of this name"). Then come the ROMs of the size of that file, or a little more, the closest first ("The patch was made
  from a file of this size", "… of about this size"):
  * "a little more" goes up to 1 %, at least 64 KB: the end of a disc image the patch does not read;
  * they are only proposed when there are 5 at most: a size that many ROMs share designates none of them;
  * a ROM smaller than that file is never proposed, nor applied.
* For a **PPF** whose extract several ROMs have, these ROMs only ("This ROM has the extract the patch holds of its
  ROM"), those its name designates first. For a PPF without extract, the ROMs it is consistent with once tried come
  first, before those of the readme and of the names (see [A PPF without extract](#a-ppf-without-extract)). Its
  description counts as a name, after those of the patch, of its archive and of its folder ("The description of the
  patch starts with the title of this ROM").
* For a **game on disc**, a track is proposed: the one the patch names (`Game (USA) (Track 02).xdelta`), otherwise the
  largest track of data, which nearly every patch is made for. The search gives every track, never the descriptor.
* For a **game in several discs**, the disc number given by the name of the patch, of its folder or of its archive
  (`Disc 2`, `CD2`) puts that disc first among those of the same game.
* The **search**, above, looks by name or CRC32 (at least 6 hexadecimal digits, with or without `0x`) among all the ROMs
  identified by the simulation, when no ROM proposed is the right one. It is needed when a translated
  (`Super Mario Frères.ips` for `Super Mario Bros.`) or shortened title proposes none. All the words, in any order. Each
  result (**Other ROMs**) shows its CRC32 and status on the right, with its full path in a tooltip. A ROM found (a
  click, or Enter for the first one) joins the ROMs proposed and becomes the choice. Ctrl+F goes to the search.
* **Form** only shows for a ROM with a copier header (NES, Super Nintendo, Lynx). It gives the CRC32 with or without the
  header and, for a NES ROM with a NES 2.0 header, the CRC32 under an old iNES 1.0 header (see [NES, Lynx and Super
  Nintendo](#nes-lynx-and-super-nintendo)). The whole file comes first. An IPS, an xdelta or a PPF does not tell which
  one it was made for: its readme usually does. NES patches are almost always made for the whole file, header included:
  a NES ROM identified without its header is proposed in its whole form. A ROM of a set without headers has only one
  form: an IPS made for the whole file would apply to it 16 bytes off, with nothing to tell. Keep a ROM with its header
  for these patches.

**Apply to this ROM** saves your choice: the next simulation applies the patch to that ROM, whatever its name and its
readme say. The file of the patch is not changed, and a patch stored in an archive is chosen like any other. While the
current ROM of a patch applied is chosen, the button is greyed out. The Enter key never saves anything.

If a patched version does not work, because the patch was made for another ROM, choose the right one for it the same
way: your choice wins over the CRC32 of its name and over its readme.

**See the suggestions (*n*)…**, on the title of the **ROM proposed** group, applies nothing. It shows for each patch the
ROM chosen, then the folder of the patch and why the ROM is proposed ("The name of the patch starts with the title of
this ROM"…), enough to judge each suggestion. Nothing is checked beforehand. Check those to apply (or **Check all**),
then **Apply (*n*)**; **Back** returns to the detail without saving anything.

## Not applying a patch

**Do not apply this patch** sets the patch selected aside, whatever its format: the next simulation does not apply it,
nor counts it among the patches not applied. It is also the way to silence a patch that applies to nothing and that you
want to keep in the folder. The context menu of a patched version of the table offers the same action, which runs the
simulation again at once.

To set aside at once the patches that will never apply (those that apply to a ROM already patched, for example), search
for them, then click **Do not apply the patches shown (*n*)…**, under the search. The button is greyed out without a
search, which would show every patch. It shows the list of the patches found, all checked, with their folder: uncheck
those to keep, then **Do not apply (*n*)**; **Back** saves nothing. Each patch set aside can then be taken back.

**Back to the automatic choice**, at the end of the state line of a patch you chose a ROM for, forgets your choice: the
next simulation applies it again from what it records, its name or its readme. For a patch set aside, the link reads
**Take this patch back** and does the same; **Do not apply this patch** is then no longer shown.

The patched version a sort already wrote in a destination stays in place: **Undo Last Sort** deletes it, if that sort is
the last one.

## Your choices

* RomSieve keeps your choices in the `patch_links.json` file, next to its settings (see [Where RomSieve stores its
  files](installation.md#where-romsieve-stores-its-files)). They apply to every profile.
* A patch is known there by its content, not by its name: your choice follows it if it is renamed, moved, or stored in
  an archive.
* **Several patches with the same content** are also known by their name. A hack that comes with the same file for each
  disc (`Hack - Disc 1.ppf`, `Hack - Disc 2.ppf`) thus applies to each of the discs, and setting one aside leaves the
  others. Two copies of the same name have the same choice. Such a patch renamed outside RomSieve may lose its choice:
  check it after the next simulation. A choice saved by an earlier version stays with the patch it has the name of;
  choose the ROM of the others.
* No choice changes a file. **Undo**, at the end of the line that says your last change to the patch selected, undoes
  it: the patch gets back its previous choice or name, which is not necessarily the automatic choice. Each change is
  undone in turn (Ctrl+Z, out of a text field), until the next simulation; after it, **Back to the automatic choice**
  forgets a choice. The choices are not recorded in the journal of the sorts, and **Undo Last Sort** does not undo them.
* A `patch_links.json` file that cannot be read is never lost: RomSieve keeps a copy of it next to it
  (`patch_links.unreadable-<date>-<time>.json`), says so in the log, and starts again without choices.
* **For other tools**, the **Patch file** block renames the patch, right away. **Add the CRC32 to the file name**
  renames an IPS applied to a ROM its name does not give yet. The CRC32 of the ROM, in the form the patch applies to
  (the tooltip of the button gives it), is added before the extension (`Game (T-Fr).ips` becomes
  `Game (T-Fr) [47e70e08].ips`), or replaces the one the name gave. RomSieve does not need it, but the tools that apply
  an IPS from its name will apply it too. A patch stored in an archive is never renamed, and nothing is overwritten: a
  name already taken leaves the patch as it was, and the detail says so. **Undo** gives it back its old name. The CRC32
  added does not appear in the name of the patched version (see [Name of the patched
  version](#name-of-the-patched-version)).
* **Remove the CRC32 from the file name** does the reverse, for any IPS on the disk whose name gives a CRC32, written by
  RomSieve or by anyone: `Game (T-Fr) [47e70e08].ips` becomes `Game (T-Fr).ips` again. This is how a name written before
  a new simulation is taken back, when **Undo** no longer can. RomSieve applies the patch as before: a patch only its
  name applied first gets your choice for the same ROM. For it to apply no more, set it aside (see [Not applying a
  patch](#not-applying-a-patch)).

## In the results

* The table marks each patched version with a **Patched** badge. In the grouped view, it follows the kept release of its
  game. The detail panel names the patch, its format and the original ROM; that of an original ROM names its patched
  versions. A patched version cannot be chosen as the 1G1R winner.
* The banner counts the patched versions in the **Patched** chip, which shows them alone, and the patches not applied in
  "*n* patches not applied". The tooltip of this counter lists them with their reasons, and a click opens them in the
  **Patches** window (see [The Patches window](#the-patches-window)). Without patches left out, **View the patches**
  opens the window.
* The context menu of a patched version opens the window on its patch: **Change the ROM of this patch…** for an IPS, an
  xdelta or a PPF, **See this patch…** for a patch that designates its own ROM. It also offers **Do not apply this
  patch**, which sets the patch aside and runs the simulation again (see [Not applying a patch](#not-applying-a-patch)).
  For a game patched by several patches, the entries are **See its patches…** and **Do not apply these patches**, and
  the detail panel gives a line for each patch.
* In a [partial sort](simulation-table.md#sorting-part-of-the-simulation), a patched version follows the checkbox of its
  game.
* The [exports](exports.md) describe it: the report names its patch, and the DAT of your collection writes it with its
  own checksums.

## Undo

Each patched version is recorded in the journal of the sort: **Undo Last Sort** deletes it, unless it was modified since
the sort. Your choices for the patches are not recorded in the journal: **Undo Last Sort** does not undo them (see [Your
choices](#your-choices)).

## On the command line

`--patches <folder>` gives the folder of the patches and applies them, even when **Apply the patches** is unchecked in
the settings; `--no-patches` applies none, without changing the settings; `--patch-only` only writes the patched
versions (see [Command line](command-line.md)). The folder of the patched versions comes from the settings file or the
profile; a folder refused stops `run` as well as `patches`, with code 3. The summary counts the patched versions and the
patches not applied.

`romsieve-cli patches` simulates the sort and lists all its patches: those it does not apply, with the ROMs proposed,
those it applies and what designates their ROM, and those you set aside. The choices of the window are made there too,
saved with `--yes`:

* `--link <patch> --rom <ROM>` applies an IPS, an xdelta or a PPF to a ROM: its name, or the CRC32 of the form the patch
  was made for, required for a ROM with a copier header;
* `--ignore <patch>` sets a patch aside;
* `--auto <patch>` forgets your choice.

`--name-from-notes --yes` writes the CRC32 in the name of the IPS applied thanks to their readme, for other tools.
