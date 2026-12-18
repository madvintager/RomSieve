# Readme extracts

Lines copied from the readme of real patches, reduced to what names their ROM: no credits, no long texts, no patch
and no ROM. `PatchReadmeNameTests` puts each one next to a synthetic IPS, against synthetic ROMs that carry the names
of the DAT entries they cite; `PatchDesignationTests` reads the CRC32 of those that give some.

| File | Source | What it shows |
|---|---|---|
| `ff3-maeson.txt` | Final Fantasy III Maeson 2.11 | A No-Intro name with its extension on its own line, then two CRC32 (an old iNES 1.0 header, in no current DAT) |
| `super-doki-bros.txt` | Super Doki Bros (SMB2 Hack) | A No-Intro name with its extension, in quotes, inside a sentence; no CRC32 |
| `zelda2-redux.txt` | Zelda 2 Redux | A No-Intro name with its extension after a parenthesis, followed by an MD5 (not read) |
| `beatles-pepperland.txt` | The Beatles Adventures In Pepperland | A GoodTools name, which names no entry of a No-Intro DAT |
| `smim.txt` | Super Mario Impossible Mode (a BPS, whose readme is never read) | A name close to a No-Intro one (`Bros` without its dot), which names none |
| `rmex-romhacking.txt` | The *ROM / ISO Information* block of the page of Rockman Exile on romhacking.net | The current format of the site: the name and extension, then CRC32, MD5, SHA-1 and SHA-256 (only the CRC32 is read) |
| `eternal-eyes-es.txt` | Eternal Eyes, Spanish translation (an xdelta) | The ROM named with its extension, then `CRC32 6FE7E707` without a colon |
| `mmx4-touhou-metal.txt` | Mega Man X4 Touhou Metal JP OP (an xdelta) | `CRC32:` followed by several spaces, under the file name and size |
| `twilight-syndrome-es.txt` | Twilight Syndrome Kyuumei-Hen, Spanish translation (an xdelta; lines cut before ` \| MD5`) | Each CRC32 quoted first in a tuple of its hashes, a line each for the original, the base, the result and the patches; a title line with the word and no CRC32 |
| `mana-khemia-fr.txt` | Mana Khemia, French translation (an xdelta) | A heading `CRC32 de l'ISO :`, an empty line, then one line per release with no word `CRC` on it |
