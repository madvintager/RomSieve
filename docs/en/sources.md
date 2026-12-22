# Sources

The source is the folder of your unsorted files: ROMs, disk images, ZIP / 7z / RAR archives... It is chosen in the
**Source** frame of the **Collection** step, with **Browse...**. Several folders can be sorted together, as a single
collection.

## Reading the source

* Keep *Scan subdirectories recursively* checked to include the subfolders of the source.
* The files of ZIP, 7z and RAR archives are identified without extracting anything: see
  [Archives](naming-conventions-and-dats.md#archives).
* The **Advanced options** button, to the right of *Scan subdirectories recursively*, sets how files are identified:
  see [Advanced options](settings-and-profiles.md#advanced-options).

## Files RomSieve does not read

* The folders and files of the system (recycle bins, `System Volume Information`, `Thumbs.db`...) are skipped.
* The folders that cannot be read and the links to a folder are passed over, and the log reports them: see
  [Troubleshooting](troubleshooting.md#unreadable-folders-skipped-or-links-to-a-folder-not-followed).
* The [files still being downloaded](torrents.md#sorting-what-was-downloaded) are left out of the analysis.

## Several sources

A collection spread over several folders (several disks, a NAS, a folder of recent downloads, an older collection to
merge) is sorted in one go: click **Add a source…**, in the **Source** frame, and choose one or more folders, or drop
them on the frame from your file manager. **Browse...** takes several folders too: chosen together, they take the place
of the source, at its rank and in their order.

From two sources on, the field becomes a numbered list, which shows five whole lines and scrolls beyond, a line at a
time: the page does not grow. **Browse...** stays in place and changes the folder of the selected line. The buttons
under it also act on the selected line: ▲ and ▼ change its rank, ✕ removes it (also **Ctrl+↑**, **Ctrl+↓** and
**Delete**). A double click, **F2**, **Enter** or **Edit the path** in the context menu turns the line into a field, to
type or paste a path: **Enter** keeps it, as a click elsewhere does, and **Escape** gives it up. **Ctrl+V** in the list
adds the folders copied in your file manager, or the paths of a copied text, one per line. A ⚠ marks a source the sort
would refuse (not found, or inside another one), with the reason in its tooltip.

![The Source frame with three sources](../images/collection_sources.png)

All the sources are sorted together, as if they were the subfolders of one folder, in their order:

* 1G1R chooses the best release of each game among all the sources, and a file found in two sources is written once;
* a multi-disc set is completed from one source to another, and a MAME set found in two sources is taken from the most
  complete one;
* the Miss List, the fixdat, the DAT of your collection and the statistics cover them all.

The order of the sources never comes before a 1G1R criterion: it only decides between copies of the same file, the
first one found being kept. The options of the sort (recursive scan, DAT, convention, filters) apply to every source.

RomSieve does not sort while a source cannot be found (an unplugged disk, a share out of reach): 1G1R would otherwise
choose among an incomplete collection, without saying so. It also refuses the same source twice, and a source inside
another one with a recursive scan, since its files would be analyzed twice.

## A torrent instead of the source

Files you have not downloaded yet? With a DAT, **Open a torrent…**, in the **Source** frame, first shows the games of a
torrent, to only download those you will keep: see [Torrents](torrents.md).
