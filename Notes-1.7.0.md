RomSieve 1.7.0 applies xdelta and PPF patches, widely used for the translations and hacks of disc games, and patches a
game on disc as a whole, ready to start. It also shows the release notes of a new version without leaving the
application. Your settings, profiles and journals stay as they are, and a sort made with an earlier version can still
be undone.

## New

### xdelta and PPF patches

- **xdelta** (`.xdelta`, `.xdelta3`, `.xd3`, `.vcdiff`, `.delta`), often used for CD and DVD games. Large
  patches are read as they are applied, without being loaded in memory, LZMA compression included.
- **PPF** 1.0, 2.0 and 3.0 (`.ppf`), used for PlayStation and Saturn games.
- **The right ROM.** Many PPF hold an extract of the ROM they were made for: RomSieve looks for it in your identified
  ROMs, and applies the patch to the one that has it. The other PPF, and every xdelta, are matched like an IPS: by your
  choice in the **Patches** window, by the CRC32 in their name, or by the one in their readme.
- **More ROMs proposed.** An xdelta often tells the name of the file it was made from, and at least its size: the
  **Patches** window uses them to propose a ROM, and says why it proposes each one. As before, no ROM proposed is ever
  applied without your choice.
- **The result is checked** when the patch allows it: an xdelta usually records a checksum of each part of its result,
  and a PPF may hold the original bytes it replaces. A patch applied to the wrong ROM then ends in an error, and leaves
  nothing in the destination.

### Games on disc

- **The whole game is patched.** A game made of a `.cue`, `.gdi` or `.ccd` and its tracks can now be patched: RomSieve
  writes the patched track, a copy of the others, and a descriptor with the new names, next to the original game.
- **Several patches, one version.** The patches stored in the same folder or the same archive, for different tracks of
  a game, are applied together.
- **In every transfer mode**: with **ZIP**, the patched game is a single archive. If one of its files cannot be written,
  the whole patched game is reported in error.

### What's new in a new version

- **What's new**, in the banner that announces a new version, opens its release notes in RomSieve, with those of every
  version you skipped. **Check Now** opens them too when it finds a new version.
- **Open the release page** still leads to the downloads on GitHub: RomSieve downloads and installs nothing by itself.

## Changes

- **More patches may be applied than before.** The xdelta and PPF files of your patch folder were ignored, and the
  patches for a game in several files were refused: run a simulation to see what they give now.
- **Unsupported patches are reported.** The files in the APS, EBP, RUP, BSDiff, PMSR and DPS formats are now listed
  among the patches not applied, with their format, and can be set aside.
- **Readmes are read more closely**: the CRC32 listed under a heading such as `CRC32 of the ISO:`, one line for each
  version of the game, are now found.
- **On the command line**, `romsieve-cli patches --link <patch> --rom <ROM>` also takes an xdelta or a PPF.

## Fixed

- When RomSieve rewrites a `.cue` or a `.gdi`, a file name with spaces is now always written between quotes, without
  which it could not be read whole.
- When the patch folder is also a source, its xdelta and PPF files, and those of the unsupported formats, are no longer
  sorted as if they were files of your collection.

## Good to know

- A patched game on disc takes the room of a second copy of the game. Check **Write the patched versions only** if you
  do not want to keep both.
- Each disc of a game is patched on its own, and is not added to the `.m3u` playlist of the game.
- An xdelta compressed with DJW or FGK, or made from a `.cue` instead of a track, cannot be applied: RomSieve says so.
- CHD files, MAME sets and software lists are still never patched.
- The window of the release notes comes with this version: it will show them from the next one on.
