using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.Cli;

// The torrent command: the files of a torrent to download, chosen on the DAT alone or with the games of a collection
public sealed partial class CliApplication
{
    private const string Aria2FormatName = "aria2";
    private const string PathsFormatName = "paths";

    private readonly Option<string> _torrentOption = new("--torrent", "-t") { Required = true };
    private readonly Option<string?> _torrentOutputOption = new("--output", "-o");
    private readonly Option<string?> _torrentFormatOption = new("--format");
    private readonly Option<string?> _torrentReportOption = new("--report");
    private readonly Option<bool> _includeUnknownOption = new("--include-unknown");
    private readonly Option<string[]> _collectionOption = new("--collection") { AllowMultipleArgumentsPerToken = false };
    private readonly Option<bool> _betterVersionsOption = new("--better-versions");

    private Command BuildTorrentCommand()
    {
        _torrentOption.Description = Tr("cli.option_torrent");
        _torrentOption.HelpName = Tr("cli.help_file");
        _torrentOutputOption.Description = Tr("cli.option_output_torrent");
        _torrentOutputOption.HelpName = Tr("cli.help_file");
        _torrentFormatOption.Description = Tr("cli.option_torrent_format");
        _torrentFormatOption.AcceptOnlyFromAmong(Aria2FormatName, PathsFormatName);
        _torrentReportOption.Description = Tr("cli.option_torrent_report");
        _torrentReportOption.HelpName = Tr("cli.help_file");
        _includeUnknownOption.Description = Tr("cli.option_include_unknown");
        _collectionOption.Description = Tr("cli.option_collection");
        _collectionOption.HelpName = Tr("cli.help_directory");
        _betterVersionsOption.Description = Tr("cli.option_better_versions");

        var torrent = new Command("torrent", Tr("cli.command_torrent"))
        {
            _profileOption, _datOption, _datRecursiveOption, _datOnlyOption, _torrentOption, _torrentOutputOption, _torrentFormatOption,
            _torrentReportOption, _includeUnknownOption, _collectionOption, _betterVersionsOption
        };
        AddQbittorrentOptions(torrent);
        torrent.SetAction((parseResult, cancellationToken) => SelectTorrentFilesAsync(parseResult, cancellationToken));
        return torrent;
    }

    /// <summary>
    /// Says which files of a torrent to download: those of the releases the configuration (or a profile) keeps, chosen on
    /// the DAT alone. With <c>--output</c>, writes their list for aria2 or their paths, and a CSV report with
    /// <c>--report</c>; without it, only the summary, which is written even with <c>--quiet</c>. The files that no game is
    /// named as are only chosen with <c>--include-unknown</c>, which the summary says when there are some to choose.
    /// With <c>--collection</c>, only those of the games the folders lack are chosen, the better versions of the others with
    /// <c>--better-versions</c>. With <c>--qbittorrent</c>, they are then checked in qBittorrent. Nothing is downloaded.
    /// </summary>
    private async Task<int> SelectTorrentFilesAsync(ParseResult parseResult, CancellationToken cancellationToken)
    {
        var quiet = parseResult.GetValue(_quietOption);
        var torrentPath = parseResult.GetValue(_torrentOption)!;
        var outputPath = parseResult.GetValue(_torrentOutputOption);
        var format = parseResult.GetValue(_torrentFormatOption);
        var reportPath = parseResult.GetValue(_torrentReportOption);
        if (outputPath is null && (format is not null || reportPath is not null))
        {
            return Fail(ExitCodes.InvalidArguments, Tr("cli.torrent_needs_output"));
        }

        if (outputPath is not null && !HasExtension(outputPath, ".txt"))
        {
            return Fail(ExitCodes.InvalidArguments, Tr("cli.torrent_output_extension", ("path", outputPath)));
        }

        if (reportPath is not null && !HasExtension(reportPath, ".csv"))
        {
            return Fail(ExitCodes.InvalidArguments, Tr("cli.torrent_report_extension", ("path", reportPath)));
        }

        var collectionFolders = parseResult.GetValue(_collectionOption) ?? [];
        var takesBetterVersions = parseResult.GetValue(_betterVersionsOption);
        if (takesBetterVersions && collectionFolders.Length == 0)
        {
            return Fail(ExitCodes.InvalidArguments, Tr("cli.better_versions_needs_collection"));
        }

        if (CheckQbittorrentOptions(parseResult) is { } optionError)
        {
            return optionError;
        }

        var (prepared, prepareError) = await PrepareCatalogAsync(parseResult, quiet);
        if (prepared is null)
        {
            return prepareError;
        }

        using var services = prepared.Services;
        QbittorrentConnection? connection = null;
        if (parseResult.GetValue(_qbittorrentOption))
        {
            (connection, var connectionError) = ReadQbittorrentConnection(parseResult, services.GetRequiredService<IQbittorrentService>());
            if (connection is null)
            {
                return connectionError;
            }
        }

        var log = new SynchronousProgress<LogMessage>(message =>
        {
            // The summary says the numbers and the files written
            if (message.Level is LogLevel.Warn or LogLevel.Error || (!quiet && !message.Message.Key.StartsWith("log.torrent_", StringComparison.Ordinal)))
            {
                WriteLine($"[{message.Level.ToTag()}] {_localization.Format(message.Message)}");
            }
        });

        prepared.Config.DownloadBetterVersions = takesBetterVersions;
        var processor = services.GetRequiredService<ISortProcessorService>();
        TorrentFileList torrent;
        OwnedCollection? collection = null;
        try
        {
            torrent = services.GetRequiredService<ITorrentReader>().Read(torrentPath, cancellationToken);
            if (collectionFolders.Length > 0)
            {
                collection = await processor.ReadCollectionAsync(prepared.Config, collectionFolders, logProgress: log, cancellationToken: cancellationToken);
            }
        }
        catch (TorrentReadException ex)
        {
            return Fail(ExitCodes.InvalidConfiguration, Tr("cli.torrent_unreadable", ("path", torrentPath), ("error", _localization.Format(ex.Reason))));
        }
        catch (Exception ex) when (ex is TorrentCatalogException or DatLoadException or IOException or UnauthorizedAccessException)
        {
            // The DAT, or a folder of the collection that does not exist
            return Fail(ExitCodes.InvalidConfiguration, ex.Message);
        }

        TorrentSelectionResult result;
        var includesUnknown = parseResult.GetValue(_includeUnknownOption);
        var output = outputPath is null
            ? null
            : new TorrentSelectionOutput(torrentPath, outputPath, format == PathsFormatName ? TorrentListFormat.Paths : TorrentListFormat.Aria2, reportPath);
        try
        {
            result = await processor.SelectTorrentFilesAsync(
                prepared.Config,
                torrent,
                output,
                found => Task.FromResult(includesUnknown ? found.ProposedReleases : []),
                logProgress: log,
                cancellationToken: cancellationToken,
                collection: collection);
        }
        catch (Exception ex) when (outputPath is not null && ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Fail(ExitCodes.CompletedWithErrors, Tr("cli.torrent_write_failed", ("error", ex.Message)));
        }
        catch (Exception ex) when (ex is TorrentCatalogException or DatLoadException)
        {
            return Fail(ExitCodes.InvalidConfiguration, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            // An output that would replace the torrent, the DAT or the other output
            return Fail(ExitCodes.InvalidArguments, ex.Message);
        }

        WriteTorrentSummary(result, prepared.Config);
        if (result.ChosenCount == 0)
        {
            return Fail(
                ExitCodes.CompletedWithErrors,
                Tr(result.OwnedCount > 0 ? "cli.torrent_nothing_lacking" : "cli.torrent_nothing_chosen"));
        }

        if (output is not null)
        {
            WriteLine(Tr("cli.torrent_written", ("path", output.ListPath)));
            if (reportPath is not null)
            {
                WriteLine(Tr("cli.torrent_report_written", ("path", reportPath)));
            }

            if (output.Format == TorrentListFormat.Aria2)
            {
                WriteLine(Tr("torrent.aria2_hint", ("path", output.ListPath)));
            }
        }

        return connection is null
            ? ExitCodes.Success
            : await SendToQbittorrentAsync(
                parseResult, services.GetRequiredService<IQbittorrentService>(), connection, result, prepared.Config.DestinationDir, cancellationToken);
    }

    private void WriteTorrentSummary(TorrentSelectionResult result, SortConfig config)
    {
        var lines = result.DescribeSummary(ReleaseSelector.Get1G1RState(config.Filters));
        for (var index = 0; index < lines.Count; index++)
        {
            WriteLine((index == 0 ? string.Empty : "  ") + _localization.Format(lines[index]));
        }

        if (result.Collection is { } collection)
        {
            WriteLine("  " + Tr(
                "cli.torrent_collection",
                ("folders", string.Join(", ", collection.Folders)),
                ("whole", collection.WholeCount),
                ("incomplete", collection.IncompleteCount)));
        }

        if (result.BetterThanOwned.Count > 0)
        {
            WriteLine("  " + Tr("cli.torrent_better_versions_hint"));
        }

        if (result.KeptByName.Count > 0 && result.UnknownChosenCount == 0)
        {
            WriteLine("  " + _localization.Format(LocalizedMessage.Create(
                "cli.torrent_unknown_hint", ("count", result.KeptByName.Count), ("size", SizeFormatting.ToMessage(result.KeptByNameSize)))));
        }
    }
}
