RomSieve 1.6.0 reads the data of RetroAchievements: 1G1R can prefer, among the releases of a game, the one whose
achievements trigger, and a filter can keep only those. Your settings, profiles and journals stay as they are, and a
sort made with an earlier version can still be undone.

## New

### RetroAchievements

- **The release that has achievements.** [RetroAchievements](https://retroachievements.org) only triggers the
  achievements of a game with the dumps it recognizes, from their hash. RomSieve compares your files with these hashes,
  and a new 1G1R criterion, **Recognized by RetroAchievements**, prefers the recognized release of a game, after the
  languages, complete sets, good dumps and original releases, before the countries.
- **The RetroAchievements frame** of the **Filters** page: **Use RetroAchievements data** gives its effect to the
  criterion, and **Only versions recognized by RetroAchievements** leaves out the releases RetroAchievements does not
  recognize. Both are unchecked by default, and saved in the profiles.
- **The data, on request only.** The new **RetroAchievements** section of **Preferences** takes the API key of your
  account (**Where do I find my key?** opens the page that shows it) and downloads, system by system, the games that
  have achievements and their hashes, with **Update the data**. RomSieve only reaches RetroAchievements through this
  button: never at startup, nor during a sort, which only reads the downloaded data. To spare the service, it asks for
  one system at a time, never again within 24 hours, and waits when the server asks it to.
- **The No-Intro DATs of cartridge consoles** are compared: Nintendo from the NES to the Game Boy Advance and the
  Nintendo 64, Sega from the SG-1000 to the 32X, PC Engine and SuperGrafx, Atari, Neo Geo Pocket, WonderSwan, MSX and
  more, with the header rules of RetroAchievements. TOSEC and Redump DATs, MAME sets and software lists are not.
- **In the table**, a recognized release has the **RA** badge, and its details name the game, its achievements and
  points. The log counts the files recognized for each DAT, and warns when the data is more than 30 days old.
- **On the command line**: `romsieve-cli retroachievements status` shows the downloaded data, and
  `romsieve-cli retroachievements update` downloads the systems of the No-Intro DATs of your settings (or all of them
  with `--all-systems`). The key comes from the `ROMSIEVE_RA_API_KEY` environment variable, or from the file the
  interface saves; no option takes it, so that it never stays in the history of the shell.
- **The SuperGrafx** is now a known platform: with a frontend, its No-Intro DAT goes into the folder the frontend gives
  it (`supergrafx`, `pcengine` for RetroPie, `TGFX16` for MiSTer) instead of keeping its name.

## Good to know

- The key is kept in plain text in `retroachievements.json`, next to the settings (readable by you alone on Linux),
  never in `config.json` nor in a profile.
- **Only versions recognized by RetroAchievements** keeps only the games that have achievements: a minority of the
  games of a DAT. Japanese games whose achievements were made on a patched translation, Satellaview and 64DD games have
  no recognized No-Intro release, and the filter removes them.
