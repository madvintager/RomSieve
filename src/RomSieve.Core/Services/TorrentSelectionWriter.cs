using System.Globalization;
using System.Text;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Writes the files of a torrent chosen (<see cref="TorrentSelectionResult"/>): the list for aria2 or the list of paths,
/// and the CSV report. Each file is written under a temporary name, then they take their names: an output stopped or in
/// error leaves none of them.
/// </summary>
internal static class TorrentSelectionWriter
{
    internal static readonly string[] ReportHeaders =
    [
        "number", "path", "size_bytes", "status", "match", "game", "dat", "other_dats", "reason", "reason_key",
        "better_version", "sort_issue", "owned_version"
    ];

    // Status of the games the torrent lacks, which are not files of it
    private const string MissingGameStatus = "missing";

    private const string ListSeparator = " | ";
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Writes the list, and the report when one is asked.</summary>
    public static Task WriteAsync(TorrentSelectionResult result, TorrentSelectionOutput output, ILocalizationService i18n, CancellationToken cancellationToken)
    {
        var contents = new List<(string Target, Func<StreamWriter, Task> Write, Encoding Encoding)>
        {
            (output.ListPath, writer => output.Format == TorrentListFormat.Aria2 ? WriteAria2Async(writer, result, output.TorrentPath) : WritePathsAsync(writer, result, cancellationToken), Utf8WithoutBom)
        };
        if (output.ReportPath is { } reportPath)
        {
            contents.Add(ReportOf(result, reportPath, i18n, cancellationToken));
        }

        return WriteAsync(contents, cancellationToken);
    }

    /// <summary>Writes the report alone.</summary>
    public static Task WriteReportAsync(TorrentSelectionResult result, string reportPath, ILocalizationService i18n, CancellationToken cancellationToken) =>
        WriteAsync([ReportOf(result, reportPath, i18n, cancellationToken)], cancellationToken);

    private static (string Target, Func<StreamWriter, Task> Write, Encoding Encoding) ReportOf(
        TorrentSelectionResult result, string reportPath, ILocalizationService i18n, CancellationToken cancellationToken) =>
        (reportPath, writer => WriteReportAsync(writer, result, i18n, cancellationToken), Encoding.UTF8);

    private static async Task WriteAsync(
        IReadOnlyList<(string Target, Func<StreamWriter, Task> Write, Encoding Encoding)> contents, CancellationToken cancellationToken)
    {
        var written = new List<(string Temporary, string Target)>();
        try
        {
            foreach (var (target, write, encoding) in contents)
            {
                var temporary = AtomicFile.CreateTempPath(target);
                written.Add((temporary, target));
                var writer = new StreamWriter(temporary, append: false, encoding);
                await using (writer.ConfigureAwait(false))
                {
                    await write(writer).ConfigureAwait(false);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            foreach (var (temporary, target) in written)
            {
                File.Move(temporary, target, overwrite: true);
            }
        }
        finally
        {
            foreach (var (temporary, _) in written)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The error that stopped the output is the one reported
                }
            }
        }
    }

    /// <summary>
    /// The numbers of the files chosen as <c>--select-file</c> reads them, consecutive ones as a range (<c>1,4,7-9</c>).
    /// A padding file is never listed: the range stops before it.
    /// </summary>
    internal static string FormatNumbers(IEnumerable<int> numbers)
    {
        var text = new StringBuilder();
        int? first = null;
        var last = 0;
        void Close()
        {
            if (first is { } start)
            {
                text.Append(text.Length > 0 ? "," : string.Empty).Append(CultureInfo.InvariantCulture, $"{start}");
                if (last > start)
                {
                    text.Append(CultureInfo.InvariantCulture, $"-{last}");
                }
            }
        }

        foreach (var number in numbers.Order())
        {
            if (first is not null && number == last + 1)
            {
                last = number;
                continue;
            }

            Close();
            first = last = number;
        }

        Close();
        return text.ToString();
    }

    // The input file of aria2: an address or a file on a line, its options indented on the next ones
    private static async Task WriteAria2Async(StreamWriter writer, TorrentSelectionResult result, string torrentPath)
    {
        await writer.WriteLineAsync(Path.GetFullPath(torrentPath)).ConfigureAwait(false);
        await writer.WriteLineAsync("  select-file=" + FormatNumbers(Chosen(result).Select(f => f.Number))).ConfigureAwait(false);
    }

    private static async Task WritePathsAsync(StreamWriter writer, TorrentSelectionResult result, CancellationToken cancellationToken)
    {
        foreach (var file in Chosen(result))
        {
            await writer.WriteLineAsync(file.FullPath.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteReportAsync(StreamWriter writer, TorrentSelectionResult result, ILocalizationService i18n, CancellationToken cancellationToken)
    {
        async Task WriteRowAsync(params string[] values) =>
            await writer.WriteLineAsync(string.Join(";", values.Select(SortProcessorService.EscapeCsv)).AsMemory(), cancellationToken).ConfigureAwait(false);

        await WriteRowAsync(ReportHeaders).ConfigureAwait(false);
        foreach (var choice in result.Files)
        {
            await WriteRowAsync(
                choice.File.Number.ToString(CultureInfo.InvariantCulture),
                choice.File.FullPath,
                choice.File.Size.ToString(CultureInfo.InvariantCulture),
                ValueOf(choice.Status),
                MatchOf(choice),
                choice.Game ?? string.Empty,
                choice.Dat ?? string.Empty,
                string.Join(ListSeparator, choice.OtherDats),
                choice.Reason is null ? string.Empty : i18n.Format(choice.Reason),
                choice.Reason?.Key ?? string.Empty,
                choice.BetterVersion ?? string.Empty,
                ValueOf(choice.Status == TorrentFileStatus.Chosen ? choice.SortIssue : TorrentSortIssue.None),
                choice.OwnedVersion ?? string.Empty).ConfigureAwait(false);
        }

        foreach (var game in result.MissingGames)
        {
            await WriteRowAsync(
                string.Empty,
                string.Empty,
                game.Size.ToString(CultureInfo.InvariantCulture),
                MissingGameStatus,
                string.Empty,
                game.Game,
                game.Dat,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty).ConfigureAwait(false);
        }
    }

    private static IEnumerable<TorrentFile> Chosen(TorrentSelectionResult result) =>
        result.Files.Where(f => f.Status == TorrentFileStatus.Chosen).Select(f => f.File);

    private static string ValueOf(TorrentFileStatus status) => status switch
    {
        TorrentFileStatus.Chosen => "chosen",
        TorrentFileStatus.Excluded => "excluded",
        TorrentFileStatus.SizeDiffers => "size_differs",
        TorrentFileStatus.Owned => "owned",
        _ => "unknown"
    };

    private static string MatchOf(TorrentFileChoice choice) =>
        choice.IsKeptByName ? "kept_by_name"
        : choice is { Game: null, Status: TorrentFileStatus.Chosen } ? "chosen_by_hand"
        : choice.IsFormerName && choice.Rule != TorrentMatchRule.Companion ? "former_name" : ValueOf(choice.Rule);

    private static string ValueOf(TorrentMatchRule rule) => rule switch
    {
        TorrentMatchRule.RomName => "rom_name",
        TorrentMatchRule.GameName => "game_name",
        TorrentMatchRule.Folder => "folder",
        TorrentMatchRule.Companion => "companion",
        _ => string.Empty
    };

    private static string ValueOf(TorrentSortIssue issue) => issue switch
    {
        TorrentSortIssue.ChdByNameOff => "chd_by_name_off",
        TorrentSortIssue.RvzNotRead => "rvz_not_read",
        TorrentSortIssue.Companion => "companion",
        _ => string.Empty
    };
}
