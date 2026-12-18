using System.IO;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>What trying a patch on a ROM says (<see cref="PatchSourceTrial"/>); nothing is kept for a trial that proves nothing.</summary>
internal enum PatchTrialOutcome
{
    /// <summary>Every sector judged is consistent, or the ROM has the original bytes the patch records: to propose first.</summary>
    Consistent,

    /// <summary>A sector judged is not: only a ROM the readme names is still proposed, its author knowing better.</summary>
    Contradicted,

    /// <summary>The ROM has not the original bytes the patch records: applying it would be refused, it is never proposed.</summary>
    Refused
}

/// <param name="Outcome">What the trial says of the ROM.</param>
/// <param name="Sectors">The sectors found consistent; 0 for a ROM known by the original bytes the patch records.</param>
internal readonly record struct PatchTrial(PatchTrialOutcome Outcome, int Sectors = 0);

/// <summary>
/// What a patch that does not designate its ROM holds to recognize it: the sectors it changes with their EDC
/// (<see cref="DiscSectorCheck"/>), and the original bytes it replaces when it records them. Both are read for
/// <see cref="MaxSectors"/> sectors at most, spread over the patch, so that many patches may be kept together.
/// </summary>
internal sealed class PatchEvidence
{
    /// <summary>The most sectors a patch is tried on.</summary>
    public const int MaxSectors = 64;

    /// <summary>Reads a PPF, whose content is not kept.</summary>
    public PatchEvidence(PatchKey key, PatchHeader header, ReadOnlySpan<byte> ppf)
    {
        Key = key;
        Header = header;
        Originals = PpfPatch.ReadOriginalSectors(ppf, MaxSectors);

        // The original bytes say more than the sectors, whether the patch updates their EDC or not
        Sectors = HoldsEnough(Originals) ? [] : PpfPatch.ReadSectors(ppf, MaxSectors);
    }

    public PatchKey Key { get; }

    public PatchHeader Header { get; }

    /// <summary>The original bytes the patch records, by sector; a cartridge is cut in the same way.</summary>
    public IReadOnlyList<PatchedSector> Originals { get; }

    /// <summary>The sectors the patch changes; none when its original bytes are enough.</summary>
    public IReadOnlyList<PatchedSector> Sectors { get; }

    public bool IsEmpty => Originals.Count == 0 && Sectors.Count == 0;

    private static bool HoldsEnough(IReadOnlyList<PatchedSector> originals)
    {
        var distinctive = new DistinctiveBytes();
        foreach (var original in originals)
        {
            original.CountIn(ref distinctive);
        }

        return distinctive.AreEnough;
    }
}

/// <summary>
/// Tries the patches that do not designate their ROM on the ROMs of the source, in memory, to tell which one each was made
/// for. Nothing is applied nor written: the outcome only orders the ROMs proposed.
/// <list type="bullet">
/// <item>A ROM is read once for all the patches, forward, and no further than needed: a patch is done with a ROM at the
/// first sector that contradicts it.</item>
/// <item>The sectors are only tried on the raw image of a disc large enough for what the patch writes; the original bytes on
/// any file the patch may expect.</item>
/// <item>A member of an archive is decompressed up to the last place needed: the ROMs in archives are tried in the order
/// given, as long as what they need stays under a limit for the whole run (<see cref="MaxArchiveBytes"/>). Those left out
/// are counted (<see cref="SkippedRoms"/>).</item>
/// <item>A file that cannot be read says nothing.</item>
/// </list>
/// </summary>
internal sealed class PatchSourceTrial(IChecksumService checksumService, long maxArchiveBytes = PatchSourceTrial.MaxArchiveBytes)
{
    /// <summary>The most data decompressed for a run: about a minute, a disc taking from 0.3 to 4.6 s.</summary>
    public const long MaxArchiveBytes = 8L * 1024 * 1024 * 1024;

    private const int SectorSize = DiscSectorCheck.SectorSize;

    /// <summary>The data of a file of the source a patch may apply to, after its copier header if any.</summary>
    /// <param name="Item">The file.</param>
    /// <param name="Offset">Where its data start.</param>
    /// <param name="Size">The size of its data.</param>
    /// <param name="Crc32">The CRC32 of its data, by which its outcome is known.</param>
    /// <param name="IsInSet">Whether it is a track of a game in several files: nothing may be written past its end.</param>
    public sealed record Rom(ProcessItem Item, long Offset, long Size, uint Crc32, bool IsInSet)
    {
        public bool IsInArchive => !string.IsNullOrEmpty(Item.ArchivePath) && !string.IsNullOrEmpty(Item.ArchiveMember);
    }

    private readonly Dictionary<(PatchKey Patch, uint Crc32), PatchTrial> _outcomes = [];

    /// <summary>The ROMs left out to stay under the limit, the copies of one counted once.</summary>
    public int SkippedRoms { get; private set; }

    /// <summary>The data read from archives so far.</summary>
    public long DecompressedBytes { get; private set; }

    /// <summary>What trying a patch on the ROM of a CRC32 said; <see langword="null"/> when nothing was proved.</summary>
    public PatchTrial? OutcomeOf(PatchKey patch, uint crc32) =>
        _outcomes.TryGetValue((patch, crc32), out var outcome) ? outcome : null;

    /// <param name="patches">What each patch holds, one for each content.</param>
    /// <param name="roms">The ROMs to try, those in archives in their order of priority.</param>
    /// <param name="onRom">Called before each ROM is read, with its rank from 1 and the number of ROMs.</param>
    /// <param name="cancellationToken">Checked at every ROM and all along the reading of an archive.</param>
    public async Task RunAsync(
        IReadOnlyList<PatchEvidence> patches,
        IReadOnlyList<Rom> roms,
        Action<int, int>? onRom,
        CancellationToken cancellationToken)
    {
        // Two files of the same CRC32 are one ROM. The one on the disk first: it is read only where needed
        var distinct = roms.GroupBy(r => r.Crc32).Select(g => g.OrderBy(r => r.IsInArchive).ToList()).ToList();
        for (var i = 0; i < distinct.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var skipped = false;
            foreach (var rom in distinct[i])
            {
                var attempts = patches.Select(p => new Attempt(p, rom)).Where(a => a.Places.Count > 0).ToList();
                if (attempts.Count == 0)
                {
                    continue;
                }

                if (rom.IsInArchive && DecompressedBytes + rom.Offset + attempts.Max(a => a.End) > maxArchiveBytes)
                {
                    skipped = true;
                    continue;
                }

                onRom?.Invoke(i + 1, distinct.Count);
                if (await TryAsync(rom, attempts, cancellationToken).ConfigureAwait(false))
                {
                    skipped = false;
                    foreach (var attempt in attempts)
                    {
                        if (attempt.Outcome is { } outcome)
                        {
                            _outcomes[(attempt.Patch.Key, rom.Crc32)] = outcome;
                        }
                    }

                    break;
                }
            }

            SkippedRoms += skipped ? 1 : 0;
        }
    }

    /// <summary>A patch being tried on a ROM: the places of the ROM it needs, and what they said so far.</summary>
    private sealed class Attempt
    {
        private DistinctiveBytes _found;
        private int _consistent;
        private PatchTrialOutcome? _refusal;

        public Attempt(PatchEvidence patch, Rom rom)
        {
            Patch = patch;
            var holdsWrites = rom.Size >= patch.Header.RecordsEnd;
            if (patch.Header.FitsSource(rom.Size))
            {
                if (holdsWrites || !rom.IsInSet)
                {
                    Places.AddRange(patch.Originals.Where(s => s.Index * SectorSize < rom.Size).Select(s => (s, true)));
                }

                if (holdsWrites && rom.Size % SectorSize == 0)
                {
                    Places.AddRange(patch.Sectors.Select(s => (s, false)));
                }
            }

            End = Places.Count == 0 ? 0 : Math.Min(rom.Size, (Places.Max(p => p.Sector.Index) + 1) * SectorSize);
        }

        public PatchEvidence Patch { get; }

        public List<(PatchedSector Sector, bool IsOriginal)> Places { get; } = [];

        /// <summary>The end of the last place needed, in the data of the ROM.</summary>
        public long End { get; }

        /// <summary>Whether nothing more can change its outcome.</summary>
        public bool IsDone => _refusal is not null;

        public PatchTrial? Outcome =>
            _refusal is { } refusal ? new PatchTrial(refusal)
            : _found.AreEnough ? new PatchTrial(PatchTrialOutcome.Consistent)
            : _consistent > 0 ? new PatchTrial(PatchTrialOutcome.Consistent, _consistent)
            : null;

        /// <param name="sector">What the patch tells of the sector.</param>
        /// <param name="isOriginal">Whether these are the original bytes it records, or those it writes.</param>
        /// <param name="content">The sector of the ROM; shorter at the end of a file that is not a raw image.</param>
        public void Judge(PatchedSector sector, bool isOriginal, ReadOnlySpan<byte> content)
        {
            if (isOriginal)
            {
                if (sector.IsFoundIn(content))
                {
                    sector.CountIn(ref _found, content.Length);
                }
                else
                {
                    _refusal = PatchTrialOutcome.Refused;
                }

                return;
            }

            switch (DiscSectorCheck.Check(content, sector))
            {
                case DiscSectorVerdict.Consistent:
                    _consistent++;
                    break;
                case DiscSectorVerdict.Contradicted:
                    _refusal = PatchTrialOutcome.Contradicted;
                    break;
            }
        }
    }

    /// <summary>Reads the places the attempts need, in the order of the file; <see langword="false"/> for a file that cannot be read.</summary>
    private async Task<bool> TryAsync(Rom rom, List<Attempt> attempts, CancellationToken cancellationToken)
    {
        var places = attempts
            .SelectMany(a => a.Places.Select(p => (Attempt: a, p.Sector, p.IsOriginal)))
            .OrderBy(p => p.Sector.Index)
            .ToList();
        try
        {
            await using Stream stream = rom.IsInArchive
                ? checksumService.OpenArchiveMember(rom.Item.ArchivePath!, rom.Item.ArchiveMember!)
                : new FileStream(rom.Item.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            var reader = new SectorReader(stream, rom, canSeek: !rom.IsInArchive);
            try
            {
                // An audio track has no synchronization: its first sector tells it, without going further
                if (places.Exists(p => !p.IsOriginal)
                    && !DiscSectorCheck.IsDataSector((await reader.ReadAsync(0, cancellationToken).ConfigureAwait(false)).Span))
                {
                    places.RemoveAll(p => !p.IsOriginal);
                }

                foreach (var (attempt, sector, isOriginal) in places)
                {
                    if (!attempt.IsDone)
                    {
                        attempt.Judge(sector, isOriginal, (await reader.ReadAsync(sector.Index, cancellationToken).ConfigureAwait(false)).Span);
                    }
                }
            }
            finally
            {
                DecompressedBytes += rom.IsInArchive ? reader.Position : 0;
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Changed, removed or locked since it was identified, or whatever the archive library throws for a member it
            // cannot decompress: a trial never stops a run
            return false;
        }
    }

    /// <summary>Reads sectors of the data of a ROM in their order, the last one again at will.</summary>
    private sealed class SectorReader(Stream stream, Rom rom, bool canSeek)
    {
        private readonly byte[] _sector = new byte[SectorSize];
        private byte[]? _passed;
        private long _index = -1;
        private int _length;

        /// <summary>Where the stream stands: what was decompressed, for a member of an archive.</summary>
        public long Position { get; private set; }

        public async Task<ReadOnlyMemory<byte>> ReadAsync(long index, CancellationToken cancellationToken)
        {
            if (index != _index)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await MoveToAsync(rom.Offset + index * SectorSize, cancellationToken).ConfigureAwait(false);
                _length = (int)Math.Min(SectorSize, rom.Size - index * SectorSize);
                await stream.ReadExactlyAsync(_sector.AsMemory(0, _length), cancellationToken).ConfigureAwait(false);
                Position += _length;
                _index = index;
            }

            return _sector.AsMemory(0, _length);
        }

        private async Task MoveToAsync(long position, CancellationToken cancellationToken)
        {
            if (canSeek)
            {
                stream.Seek(position, SeekOrigin.Begin);
                Position = position;
                return;
            }

            // A compressed member is read from its start: what comes before is passed
            _passed ??= new byte[81920];
            while (Position < position)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var wanted = (int)Math.Min(position - Position, _passed.Length);
                await stream.ReadExactlyAsync(_passed.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
                Position += wanted;
            }
        }
    }
}
