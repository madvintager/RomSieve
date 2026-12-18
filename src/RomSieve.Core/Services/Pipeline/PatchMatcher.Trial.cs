using System.IO;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// The patches left without ROM tried on those of the source (<see cref="PatchSourceTrial"/>), to propose first the one each
/// was made for. A ROM is never applied for that alone: two revisions of a disc may share what a patch changes.
/// </summary>
public sealed partial class PatchMatcher
{
    /// <summary>The ROMs of the source as trying a patch on them leaves them to be proposed.</summary>
    /// <param name="ByName">Those that may be proposed for their name or their size: not contradicted.</param>
    /// <param name="Consistent">Those the patch is consistent with.</param>
    /// <param name="Refused">Those that would refuse the patch when it is applied: never proposed, even named by the readme.</param>
    private sealed record TriedOrigins(
        List<NamedForm> ByName,
        List<(NamedForm Origin, PatchTrial Trial)> Consistent,
        HashSet<ProcessItem> Refused);

    /// <summary>Whether only its names may tell the ROM of a patch: nothing designates one, or the one the user chose is missing.</summary>
    private static bool IsLeftToItsNames(UnappliedPatch unapplied) =>
        unapplied.Reason.Key is "reason.patch_no_crc" or "reason.patch_link_origin_missing";

    /// <summary>
    /// Tries the PPF patches left to their names on the ROMs of the source; <see langword="null"/> when there is none, or when
    /// they hold nothing to recognize their ROM: no file of the source is then read. Each patch is read again, its content not
    /// kept.
    /// </summary>
    private async Task<PatchSourceTrial?> TryOnSourceAsync(List<Candidate> candidates, IProgress<SortProgress>? progress, CancellationToken cancellationToken)
    {
        var evidence = new Dictionary<PatchKey, PatchEvidence>();
        var tried = new List<PatchFile>();
        foreach (var unapplied in _unapplied)
        {
            if (!IsLeftToItsNames(unapplied)
                || unapplied.Key is not { } key
                || _headers.GetValueOrDefault(unapplied.File) is not { Format: PatchFormat.Ppf, DesignatesItsRomByContent: false } header)
            {
                continue;
            }

            if (!evidence.TryGetValue(key, out var known))
            {
                if (await ReadEvidenceAsync(unapplied.File, key, header, cancellationToken).ConfigureAwait(false) is not { } read)
                {
                    continue;
                }

                evidence[key] = known = read;
            }

            if (!known.IsEmpty)
            {
                tried.Add(unapplied.File);
            }
        }

        var forms = candidates.Where(c => !c.IsDescriptor).ToList();
        if (tried.Count == 0 || forms.Count == 0)
        {
            return null;
        }

        // The ROMs in archives are tried under a limit: those the patches or their readmes name come first
        var named = new HashSet<ProcessItem>(ReferenceEqualityComparer.Instance);
        if (forms.Exists(c => !string.IsNullOrEmpty(c.Item.ArchivePath)))
        {
            var origins = Named(forms);
            foreach (var patch in tried)
            {
                named.UnionWith((await SuggestOriginsAsync(patch, origins, cancellationToken).ConfigureAwait(false)).Select(s => s.Origin));
                if (_noteTexts.ContainsKey(patch))
                {
                    named.UnionWith((await SuggestFromNotesAsync(patch, origins, cancellationToken).ConfigureAwait(false)).Named.Select(s => s.Origin));
                }
            }
        }

        var roms = forms
            .OrderByDescending(c => named.Contains(c.Item))
            .ThenByDescending(c => SelectionFilter.IsReleaseWritten(c.Set))
            .ThenBy(c => c.Item.SourcePath, StringComparer.Ordinal)
            .ThenBy(c => c.Item.ArchiveMember, StringComparer.Ordinal)
            .Select(c => new PatchSourceTrial.Rom(c.Item, c.Offset, c.Size, c.Crc32, c.IsInSet))
            .ToList();
        var trial = new PatchSourceTrial(_checksumService);
        await trial.RunAsync(
            [.. evidence.Values.Where(e => !e.IsEmpty)],
            roms,
            (current, total) => progress?.Report(new SortProgress(
                0, 0, 0, 0, 0.0, LocalizedMessage.Create("progress.trying_patches", ("current", current), ("total", total)))),
            cancellationToken).ConfigureAwait(false);
        if (trial.SkippedRoms > 0)
        {
            _log(LogLevel.Info, LocalizedMessage.Count("log.patch_trial_limited", trial.SkippedRoms));
        }

        return trial;
    }

    /// <summary>What a patch holds to recognize its ROM; <see langword="null"/> when it cannot be read again.</summary>
    private async Task<PatchEvidence?> ReadEvidenceAsync(PatchFile patch, PatchKey key, PatchHeader header, CancellationToken cancellationToken)
    {
        try
        {
            await using Stream stream = patch.ArchiveMember is { } member
                ? _checksumService.OpenArchiveMember(patch.SourcePath, member)
                : new FileStream(patch.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            return new PatchEvidence(key, header, await _patchService.ReadPatchAsync(stream, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// What the trial said of the ROMs a patch may be proposed. A game in several files whose data track is contradicted is
    /// left out whole: another of its tracks would be proposed in its place. Original bytes that differ prove nothing for a
    /// ROM of a system with a copier header, which the patch may expect in its other form.
    /// </summary>
    private static TriedOrigins OutcomesOf(PatchSourceTrial? trial, UnappliedPatch patch, List<NamedForm> origins)
    {
        var consistent = new List<(NamedForm Origin, PatchTrial Trial)>();
        var contradicted = new HashSet<ProcessItem>(ReferenceEqualityComparer.Instance);
        var refused = new HashSet<ProcessItem>(ReferenceEqualityComparer.Instance);
        if (trial is null || patch.Key is not { } key || !IsLeftToItsNames(patch))
        {
            return new TriedOrigins(origins, consistent, refused);
        }

        foreach (var origin in origins)
        {
            switch (trial.OutcomeOf(key, origin.Form.Crc32))
            {
                case { Outcome: PatchTrialOutcome.Consistent } outcome:
                    consistent.Add((origin, outcome));
                    break;
                case { Outcome: PatchTrialOutcome.Contradicted }:
                    contradicted.Add(origin.Form.Set);
                    break;
                case { Outcome: PatchTrialOutcome.Refused } when !MayHaveAnotherForm(origin.Form.Item):
                    contradicted.Add(origin.Form.Set);
                    refused.Add(origin.Form.Item);
                    break;
            }
        }

        return new TriedOrigins(origins.FindAll(o => !contradicted.Contains(o.Form.Set)), consistent, refused);

        static bool MayHaveAnotherForm(ProcessItem item) =>
            item.CopierHeaderSize > 0 || PatchOriginForms.IsCopierHeaderPlatformRom(OriginName(item));
    }

    /// <summary>
    /// The ROMs a patch is consistent with, to propose: one file for each CRC32, those its readme or its names designate
    /// first (<paramref name="byName"/>, then <see cref="SuggestOriginsAsync"/> among them), then the one the sort writes,
    /// then the first by path.
    /// </summary>
    private async Task<List<PatchOriginSuggestion>> SuggestConsistentAsync(
        PatchFile patch,
        List<(NamedForm Origin, PatchTrial Trial)> consistent,
        List<PatchOriginSuggestion> byName,
        CancellationToken cancellationToken)
    {
        var named = byName.Select(s => s.Origin).ToList();
        named.AddRange((await SuggestOriginsAsync(patch, [.. consistent.Select(c => c.Origin)], cancellationToken).ConfigureAwait(false)).Select(s => s.Origin));
        return [.. consistent
            .OrderBy(c => named.IndexOf(c.Origin.Form.Item) is >= 0 and var rank ? rank : int.MaxValue)
            .ThenByDescending(c => SelectionFilter.IsReleaseWritten(c.Origin.Form.Set))
            .ThenBy(c => c.Origin.Form.Item.SourcePath, StringComparer.Ordinal)
            .ThenBy(c => c.Origin.Form.Item.ArchiveMember, StringComparer.Ordinal)
            .DistinctBy(c => c.Origin.Form.Crc32)
            .Select(c => new PatchOriginSuggestion(c.Origin.Form.Item, c.Origin.Form.Crc32, c.Origin.Form.Offset)
            {
                // The data after a copier header, as they were tried: never replaced by the whole file
                WithCopierHeader = c.Origin.Form.Offset > 0 ? false : null,
                Reason = c.Trial.Sectors > 0
                    ? LocalizedMessage.Count("patches.why_sectors", c.Trial.Sectors)
                    : LocalizedMessage.Create("patches.why_original_bytes")
            })];
    }
}
