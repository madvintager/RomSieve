# Command line

`romsieve-cli` runs the same analysis and the same sort as the interface, without a window: on a NAS, on a server
over SSH, or in a scheduled task. It uses the settings of the interface (or a [profile](settings-and-profiles.md)),
and only **simulates** unless you add `--execute`.

## Commands

| Command | Role |
|---|---|
| `romsieve-cli run` | Simulates the sort (default) or runs it (`--execute`) |
| `romsieve-cli undo` | Shows the last real sort; undoes it with `--yes` |
| `romsieve-cli dat` | Writes the filtered DAT of the catalog (`--output`), or the list of the names of its games (`.txt`), without reading the source |
| `romsieve-cli quarantine` | Shows the quarantine of the purges of the destination; empties it with `--empty --yes` |
| `romsieve-cli profiles` | Lists the saved profiles |
| `romsieve-cli patches` | Simulates the sort and lists its [patches](patches.md): not applied, with the ROMs proposed, applied, with their ROM, and set aside; saves your choices (`--link --rom`, `--ignore`, `--auto`, with `--yes`); with `--name-from-notes --yes`, writes the CRC32 in the name of the IPS applied thanks to their readme |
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

`dat` reads neither the source nor the destination: see [Exports](exports.md) for what the filtered DAT holds. When
the settings keep no game, no file is written and the exit code is 4.

## Options of `patches`

`patches` takes the options of `run` that choose what is simulated (`--profile`, `--source`, `--destination`, `--dat`,
`--dat-recursive`, `--dat-only`, `--dir-dat-mirror`, `--chd`, `--patches`, `--categories`, `--ratings`, `--frontend`),
without writing
anything into the destination. It requires a folder of the patches and a DAT (code 3 otherwise), and refuses a MAME
sort. It applies the patches even when **Apply the patches** is unchecked in the settings.

| Option | Role |
|---|---|
| `--link <patch>` | Applies this IPS to the ROM `--rom` gives, whatever its name and its readme say (see [Choosing the ROM of a patch](patches.md#choosing-the-rom-of-a-patch)). One per command; refused for a UPS or a BPS, which designates its own ROM (code 2) |
| `--rom <ROM>` | The ROM of `--link`: its name, or the CRC32 of the form the patch was made for (8 hexadecimal digits). A ROM with a copier header has two forms: its name is refused (code 2), with its two CRC32 |
| `--ignore <patch>` | Sets this patch aside, whatever its format: the next simulation does not apply it (see [Not applying a patch](patches.md#not-applying-a-patch)). Repeatable |
| `--auto <patch>` | Forgets your choice for this patch: it applies again from what it records, its name or its readme. Repeatable; refused for a patch without a choice (code 2) |
| `--name-from-notes` | Shows the name each IPS applied thanks to its readme would take, with the CRC32 of its ROM (`Hack.ips` becomes `Hack [47e70e08].ips`), for other tools. An IPS stored in an archive is not renamed. Does not go with the choices (code 2) |
| `-y`, `--yes` | Saves the choices, or renames the IPS of `--name-from-notes`. Without it, the command shows what it would do, and the exit code is 6 |

The list gives, for each patch not applied, its reason and the ROMs proposed for an IPS, each with what proposes it; for
each patch applied, its ROM and what designates it (the patch itself, its name, its readme or your choice); then the
patches set aside. A ROM proposed is never taken on its own: choose it with `--link --rom`, or in the **Patches** window
of the interface. A patch is named by its path in the folder of the patches or by its name, case ignored; an unknown
patch, a name several patches have, a patch that cannot be read or named twice are refused (code 2), and nothing is
saved. Your choices go to `patch_links.json`, next to the settings file in use (`--config`): no file of a patch is
changed. A choice that cannot be saved, or a renaming refused (a name already taken, for example), gives the code 4.

## Options of `run`

| Option | Role |
|---|---|
| `--execute` | Actually sorts. Without it, nothing is written. |
| `-p`, `--profile <name>` | Uses a saved profile instead of the settings of the interface |
| `-s`, `--source <folder>` | Source folder. Repeatable: several sources sorted together, in this order, which replace all those of the settings; the summary names them, even with `--quiet` ([Several sources](quick-start.md#several-sources)) |
| `-d`, `--destination <folder>` | Destination folder |
| `--dat <file>` | DAT file, or folder or archive (ZIP, 7z, RAR) of DATs: a lot of No-Intro, Redump or TOSEC DATs, or MAME software lists; an archive of a single DAT is that DAT ([DATs in an archive](naming-conventions-and-dats.md#dats-in-an-archive)). Once only. |
| `--dat-recursive` | Also reads the DATs of the subfolders of the folder of DATs (a lot); an archive of DATs is always read whole |
| `--dat-only <name>` | Only sorts with this DAT of the lot, named by the name of its header, case ignored. Repeatable; replaces the DATs unchecked in the settings. A name the lot does not have is refused (code 2), with the names of the lot |
| `--dir-dat-mirror` | Places the folder of each DAT of the lot under the folders of its path in the folder or the archive of DATs. Refused (code 2) when **A folder per DAT** is unchecked in the settings, or with a frontend (`--frontend`, or that of the settings) |
| `--chd <folder>` | Folder of the CHDs of a MAME collection, when they are not in the source |
| `--patches <folder>` | Folder of the [patches](patches.md) (IPS, UPS, BPS) to apply to the identified ROMs, even when **Apply the patches** is unchecked in the settings |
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
with a game found (*Nintendo - Game Boy: 12 games found, 14/1600 ROMs (0.9 %)*), then the number of the other DATs; with
`--miss-list` or `--fixdat`, a line counts the complete DATs and those without any game found, which have nothing to
export.

When the patches are applied, a line of the summary counts the patched versions and the patches not applied (*Patches:
2 patched versions, 1 patch not applied.*); each patch not applied has its line in the log.

With a [frontend](destination-and-transfers.md#for-a-frontend), the summary ends with *Frontend: MiSTer*, followed by
the notes of the run, even with `--quiet`: the DATs that keep their name for want of a platform, the archives the
frontend does not read, and the folders that gather several DATs.

## Safeguards

* Without `--execute`, nothing is written.
* Each source must exist, the DAT must be found, two sources may not overlap (the same one twice, or one inside the
  other with a recursive scan), and the destination may overlap neither a source, nor the folder of the patches. When the patches are applied, a folder of the patched versions that would leave the destination (absolute
  path, `..`, `_purged` as first folder...) is refused with code 3, for `run` as for `patches`. A folder of DATs the
  sort would refuse (two DATs of the same name, a DAT of MAME machines, software lists mixed with other DATs, every DAT
  unchecked) is refused before anything else, with code 3.
* A real sort into a non-empty destination requires `--append`, or `--purge --yes`; a folder without the `.romsieve`
  marker also requires `--force-foreign-purge` to be purged. **Add to a non-empty destination**, checked in the
  configuration or the profile, does not replace `--append`, just as the interface still asks for a confirmation; and
  `--purge --yes` purges the destination even when this option is checked.
* `undo` only shows the sort to undo until `--yes` is added. After an incomplete undo (a locked file, an occupied
  original place), `undo --yes` resumes the operations left only.
* `patches` saves no choice and renames nothing without `--yes`; `--name-from-notes` only touches the name of the IPS
  of the folder of the patches.
* `quarantine --empty` requires `--yes`, and only touches the quarantine of a destination marked by RomSieve: the
  deleted content can no longer be put back by undoing the sorts that purged it.
* **Ctrl+C** stops the run cleanly: the file being written is removed.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | Unexpected error (a crash report is saved in `crashes/` next to the settings, and its path printed) |
| 2 | Invalid arguments (unknown option, invalid value, incompatible options, `--dat` repeated, `--dat-only` without a lot or of a DAT not in it, `--dir-dat-mirror` without a folder per DAT or with a frontend, `--frontend` of an unknown value, unsupported export format, `dat --names` with an output `.xml` or `.dat`, `dat --output` over the DAT read, `patches --link` without `--rom`, of a UPS or a BPS, or of an unknown, ambiguous or two-form ROM, `patches` of an unknown or ambiguous patch, `--auto` without a saved choice, `--name-from-notes` with a choice, `--no-patches` with `--patches`) |
| 3 | Invalid configuration (settings file or profile missing or unreadable, source, DAT or destination not found, folder or archive of DATs refused, DAT that cannot be read, overlapping folders, pattern that starts with `_purged` or `.romsieve`, folder of the patched versions that would leave the destination) |
| 4 | Finished, but some files are in error (including a sort stopped by a full destination or a journal that cannot be written), an export failed (or `dat` kept no game), some operations could not be undone or some items of the quarantine could not be deleted |
| 5 | Cancelled (Ctrl+C) |
| 6 | Confirmation required (`--yes`, `--append` / `--purge --yes`, `--force-foreign-purge`, `quarantine --empty`, `patches --link`, `--ignore`, `--auto` or `--name-from-notes` without `--yes`) |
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
