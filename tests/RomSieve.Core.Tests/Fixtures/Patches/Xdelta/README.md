# xdelta patches written by xdelta3

Patches written by xdelta3 3.3.0 (Windows x86-64 release, `xdelta3 -V`: "Xdelta version 3.3.0"), so that the decoder
of RomSieve is tested on what the tool itself writes, and not only on the patches of `VcdiffTestEncoder`. They were made
from two synthetic files, never from a game: `generate.py` computes them (xorshift32 data, then a repeated text; the
target changes, inserts and deletes some bytes, then adds new data of 16 values that the secondary compressors
compress), and `XdeltaFixtures` computes the same bytes in the tests, so that only the patches are kept here.

| File | Options of `xdelta3 -e -f … -s "Game (Japan).bin" "Game (Japan) (T-En).bin"` | What it shows |
|---|---|---|
| `lzma.xdelta` | `-9 -W 16384` | The defaults of xdelta3: LZMA secondary compression over 13 windows (one xz stream per kind of section across them), Adler-32, application header with the BLAKE3 armor of xdelta3 3.3 (`name#<hash>`) |
| `none.xdelta` | `-S none -W 16384` | The same without secondary compression |
| `bare.xdelta` | `-S none -n -A -a` | A single window, without Adler-32, application header nor armor |
| `djw.xdelta` | `-S djw -W 16384` | DJW secondary compression, used by two windows: refused |

Source: 200,000 bytes, CRC32 `0a1af860`. Target: 203,900 bytes, CRC32 `8fbe16f4`.

To write them again (the output is the same byte for byte):

```sh
python generate.py <path of xdelta3> [work folder]
```

The files are marked `binary` in `.gitattributes`: a conversion of the line endings would change them.
