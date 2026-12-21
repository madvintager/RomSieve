using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RomSieve.App.Abstractions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

// The files of a torrent to download, as the table shows them
public sealed partial class ExportViewModel
{
    // Null: the files chosen can only be written into a list
    private readonly IQbittorrentService? _qbittorrent;

    // Null: the versions forced in the table are not kept for the sort of the files received
    private readonly ITorrentChoiceService? _torrentChoices;

    /// <summary>What becomes of the files chosen, in the order of the buttons of the question.</summary>
    private enum TorrentUse
    {
        Aria2List,
        PathsList,
        Qbittorrent
    }

    /// <summary>
    /// Gives the files chosen in the table (<paramref name="chosen"/>) to a program that downloads them: writes their list,
    /// with a report when asked, or shows the window that sends them to qBittorrent. The files unknown to the DAT that the
    /// options would keep are shown first, to check. Nothing is downloaded, and cancelling a question changes nothing. The
    /// versions forced are then kept, to be proposed again once the files received are simulated.
    /// </summary>
    public async Task DownloadTorrentFilesAsync(TorrentSelectionResult chosen)
    {
        if (_torrentSession is not { IsOpen: true } session || _buildConfig is null)
        {
            return;
        }

        // Those of the choice, whatever is changed while the questions are asked
        var torrentPath = session.FilePath;
        var catalog = _getDatCatalog();
        var config = _buildConfig();
        var oneGameOneRom = ReleaseSelector.Get1G1RState(config.Filters);

        // Said before anything is asked, unless files unknown to the DAT are left to propose
        if (chosen.ChosenCount == 0 && chosen.ProposedReleases.Count == 0)
        {
            await TellNothingToDownloadAsync(chosen, oneGameOneRom);
            return;
        }

        if (await AskTorrentUseAsync() is not { } use)
        {
            return;
        }

        // Null for qBittorrent: nothing is written
        var output = use == TorrentUse.Qbittorrent ? null : await PickTorrentOutputAsync(torrentPath, use);
        if (output is null && use != TorrentUse.Qbittorrent)
        {
            return;
        }

        var changedBoxes = 0;
        if (chosen.ProposedReleases.Count > 0)
        {
            var unknown = new TorrentUnknownViewModel(chosen, _localization, writesList: output is not null);
            if (!await _dialogService.ShowTorrentUnknownAsync(unknown))
            {
                _log(LogLevel.Warn, LocalizedMessage.Create(output is null ? "log.torrent_cancelled_send" : "log.torrent_cancelled"));
                return;
            }

            changedBoxes = unknown.ChangedCount;
            chosen = chosen.WithUnknownFiles(unknown.CheckedReleases);
        }

        if (chosen.ChosenCount == 0)
        {
            await TellNothingToDownloadAsync(chosen, oneGameOneRom);
        }
        else if (output is null)
        {
            var window = new QbittorrentViewModel(
                _qbittorrent!, // offered only with it
                _dialogService,
                _localization,
                new QbittorrentSendRequest(torrentPath, chosen, oneGameOneRom, config.DestinationDir, changedBoxes),
                _log);
            await _dialogService.ShowQbittorrentAsync(window);
            if (window.HasChoiceThere)
            {
                await KeepForcedVersionsAsync(chosen, config);
            }
        }
        else if (await WriteTorrentListAsync(chosen, output, catalog, oneGameOneRom))
        {
            await KeepForcedVersionsAsync(chosen, config);
        }
    }

    /// <summary>Keeps the versions forced, and says why they will not be proposed again when they cannot be kept.</summary>
    private async Task KeepForcedVersionsAsync(TorrentSelectionResult chosen, SortConfig config)
    {
        LocalizedMessage? problem = null;
        void Log(LogLevel level, LocalizedMessage message)
        {
            _log(level, message);
            problem = message;
        }

        if (_torrentChoices?.Save(chosen, config, Log) == false && chosen.ForcedVersions.Count > 0)
        {
            await _dialogService.ShowWarningAsync(
                _localization.Tr("dialog.torrent_choices_title"),
                _localization.Tr("dialog.torrent_choices_not_kept") + "\n\n" + (problem is null ? string.Empty : _localization.Format(problem)));
        }
    }

    // Whether the list is written
    private async Task<bool> WriteTorrentListAsync(TorrentSelectionResult chosen, TorrentSelectionOutput output, DatCatalog? catalog, OneGameOneRomState oneGameOneRom)
    {
        // Logged here once written, in their order: the writing goes on in the background
        var logs = new List<LogMessage>();
        try
        {
            await Task.Run(() => _processorService.WriteTorrentSelectionAsync(chosen, output, catalog, new ImmediateProgress<LogMessage>(logs.Add)));
        }
        catch (Exception ex)
        {
            await _dialogService.ShowErrorAsync(
                _localization.Tr("dialog.export_error_title"),
                _localization.Tr("dialog.export_error_msg", ("path", output.ListPath), ("error", ex.Message)));
            return false;
        }
        finally
        {
            foreach (var message in logs)
            {
                _log(message.Level, message.Message);
            }
        }

        await TellTorrentListAsync(chosen, output, oneGameOneRom);
        return true;
    }

    // Both lists are .txt files: the picker of their file would not tell one from the other. Null when cancelled
    private async Task<TorrentUse?> AskTorrentUseAsync()
    {
        List<string> choices = [_localization.Tr("dialog.torrent_choice_aria2"), _localization.Tr("dialog.torrent_choice_paths")];
        if (_qbittorrent is not null)
        {
            choices.Add(_localization.Tr("dialog.torrent_choice_qbittorrent"));
        }

        return (TorrentUse?)await _dialogService.ShowChoiceAsync(
            _localization.Tr("dialog.torrent_list_title"),
            _localization.Tr("dialog.torrent_list_choice"),
            choices);
    }

    /// <summary>The list to write, and the report next to it when asked; null when cancelled.</summary>
    private async Task<TorrentSelectionOutput?> PickTorrentOutputAsync(string torrentPath, TorrentUse use)
    {
        var listPath = await _dialogService.PickSaveFileAsync(
            _localization.Tr("dialog.torrent_save_title"),
            Path.GetFileNameWithoutExtension(torrentPath) + DatCatalog.FilteredDatSuffix + ".txt",
            [new(_localization.Tr("dialog.export_txt_filter"), ["txt"])]);
        if (string.IsNullOrWhiteSpace(listPath))
        {
            return null;
        }

        if (!listPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            listPath += ".txt";
        }

        // No picker asks whether to replace the report: the question says it
        var reportPath = Path.ChangeExtension(listPath, ".csv");
        var report = await _dialogService.ShowChoiceAsync(
            _localization.Tr("dialog.torrent_list_title"),
            _localization.Tr(File.Exists(reportPath) ? "dialog.torrent_report_choice_replace" : "dialog.torrent_report_choice", ("path", reportPath)),
            [_localization.Tr("dialog.torrent_choice_with_report"), _localization.Tr("dialog.torrent_choice_without_report")]);
        return report is null
            ? null
            : new TorrentSelectionOutput(
                torrentPath,
                listPath,
                use == TorrentUse.PathsList ? TorrentListFormat.Paths : TorrentListFormat.Aria2,
                report == 0 ? reportPath : null);
    }

    // The numbers of the choice, one per line
    private string DescribeTorrentChoice(TorrentSelectionResult chosen, OneGameOneRomState oneGameOneRom) =>
        string.Join("\n• ", chosen.DescribeSummary(oneGameOneRom).Select(_localization.Format));

    // Why there is nothing to download, then the numbers
    private Task TellNothingToDownloadAsync(TorrentSelectionResult chosen, OneGameOneRomState oneGameOneRom) => _dialogService.ShowWarningAsync(
        _localization.Tr("dialog.torrent_empty_title"),
        _localization.Tr(chosen.RecognizesNothing ? "log.torrent_nothing_recognized"
            : chosen.OwnedCount > 0 ? "log.torrent_nothing_lacking"
            : "log.torrent_nothing_chosen")
            + "\n\n" + DescribeTorrentChoice(chosen, oneGameOneRom));

    // The numbers of the choice, then the files written and what to do with the list
    private Task TellTorrentListAsync(TorrentSelectionResult chosen, TorrentSelectionOutput output, OneGameOneRomState oneGameOneRom)
    {
        List<string> paragraphs = [DescribeTorrentChoice(chosen, oneGameOneRom)];
        if (chosen.HasManyUnknownFiles)
        {
            paragraphs.Add(_localization.Tr("log.torrent_many_unknown", ("unknown", chosen.UnknownCount), ("total", chosen.Files.Count)));
        }

        var written = _localization.Tr("log.torrent_selection_written", ("path", output.ListPath));
        if (output.ReportPath is { } reportPath)
        {
            written += "\n" + _localization.Tr("log.torrent_report_written", ("path", reportPath));
        }

        paragraphs.Add(written);
        if (output.Format == TorrentListFormat.Aria2)
        {
            paragraphs.Add(_localization.Tr("torrent.aria2_hint", ("path", output.ListPath)));
        }

        return _dialogService.ShowInfoAsync(_localization.Tr("dialog.torrent_done_title"), string.Join("\n\n", paragraphs));
    }
}
