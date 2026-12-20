using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using RomSieve.App.Abstractions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

// The files of a torrent to download, chosen on the DAT alone
public sealed partial class ExportViewModel
{
    // Null: the files of a torrent are never offered to choose
    private readonly ITorrentReader? _torrentReader;

    // Null: the files chosen can only be written into a list
    private readonly IQbittorrentService? _qbittorrent;
    private readonly Func<bool> _isMameCatalog;

    private bool _isSelectingTorrentFiles;

    /// <summary>What becomes of the files chosen, in the order of the buttons of the question.</summary>
    private enum TorrentUse
    {
        Aria2List,
        PathsList,
        Qbittorrent
    }

    /// <summary>
    /// The files of a torrent are chosen with a DAT, as the filtered DAT of the catalog, but not with a MAME DAT or
    /// software lists: a set may hold the games of other sets, which the torrent does not say.
    /// </summary>
    public bool CanSelectTorrentFiles => CanExportCatalogDat && _torrentReader is not null && !_isMameCatalog();

    /// <summary>
    /// Chooses the files of a torrent to download, those of the versions the current options keep among the ones it holds
    /// (<see cref="ISortProcessorService.SelectTorrentFilesAsync"/>), and writes their list, with a report when asked, or
    /// shows the window that gives them to qBittorrent. Nothing is downloaded, and neither the source nor the last run is
    /// read.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSelectTorrentFiles))]
    public async Task SelectTorrentFilesAsync()
    {
        if (_buildConfig is null || _torrentReader is null)
        {
            return;
        }

        // The options of the moment: a change made while the files are chosen is for the next time
        var config = _buildConfig();
        var torrentPath = await _dialogService.PickOpenFileAsync(
            _localization.Tr("dialog.torrent_pick_title"),
            [new(_localization.Tr("dialog.torrent_filter"), ["torrent"])]);
        if (string.IsNullOrWhiteSpace(torrentPath))
        {
            return;
        }

        // Read before anything is asked: the questions make no sense for a file that is not a torrent
        TorrentFileList torrent;
        try
        {
            torrent = await Task.Run(() => _torrentReader.Read(torrentPath, CancellationToken.None));
        }
        catch (TorrentReadException ex)
        {
            await _dialogService.ShowErrorAsync(
                _localization.Tr("dialog.torrent_unreadable_title"),
                _localization.Tr("dialog.torrent_unreadable", ("path", torrentPath), ("error", _localization.Format(ex.Reason))));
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

        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        _isSelectingTorrentFiles = true;
        _exportStep = LocalizedMessage.Create("progress.reading_catalog_games");
        IsExportProgressIndeterminate = true;
        ExportProgressPercentage = 0;
        IsExporting = true;
        UpdateExportProgressText();

        // Without an Avalonia application (ViewModel tests), the UI dispatcher is not read at all
        var useUiDispatcher = Application.Current is not null && Dispatcher.UIThread.CheckAccess();
        var changedBoxes = 0;
        async Task<IReadOnlyList<TorrentUnknownRelease>> ChooseUnknownAsync(TorrentSelectionResult found)
        {
            var unknown = await (useUiDispatcher
                ? Dispatcher.UIThread.InvokeAsync(() => ShowUnknownFilesAsync(found, output is not null, cancellation))
                : ShowUnknownFilesAsync(found, output is not null, cancellation));
            changedBoxes = unknown.ChangedCount;
            return unknown.CheckedReleases;
        }

        try
        {
            // Created on the UI thread, the progress and the logs are reported there; the selection runs aside
            var progress = new Progress<SortProgress>(ReportCatalogProgress);
            var log = new Progress<LogMessage>(message => _log(message.Level, message.Message));
            var result = await Task.Run(() => _processorService.SelectTorrentFilesAsync(
                config,
                torrent,
                output,
                ChooseUnknownAsync,
                progress,
                log,
                cancellation.Token));

            EndExport();
            var oneGameOneRom = ReleaseSelector.Get1G1RState(config.Filters);
            if (output is null && result.ChosenCount > 0)
            {
                await _dialogService.ShowQbittorrentAsync(new QbittorrentViewModel(
                    _qbittorrent!, // offered only with it
                    _dialogService,
                    _localization,
                    new QbittorrentSendRequest(torrentPath, result, oneGameOneRom, config.DestinationDir, changedBoxes),
                    _log));
            }
            else
            {
                await TellTorrentSelectionAsync(result, output, oneGameOneRom);
            }
        }
        catch (OperationCanceledException)
        {
            _log(LogLevel.Warn, LocalizedMessage.Create(output is null ? "log.torrent_cancelled_send" : "log.torrent_cancelled"));
        }
        catch (Exception ex)
        {
            EndExport();
            await _dialogService.ShowErrorAsync(
                _localization.Tr("dialog.export_error_title"),
                _localization.Tr("dialog.export_error_msg", ("path", output?.ListPath ?? torrentPath), ("error", ex.Message)));
        }
        finally
        {
            EndExport();
        }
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

    /// <summary>
    /// The releases that no game of the DAT is named as to choose too, checked in their window: shown once the others are
    /// chosen, and only when the options would keep some from their name. Cancel stops the whole choice.
    /// </summary>
    private async Task<TorrentUnknownViewModel> ShowUnknownFilesAsync(TorrentSelectionResult found, bool writesList, CancellationTokenSource cancellation)
    {
        var unknown = new TorrentUnknownViewModel(found, _localization, writesList);
        if (!await _dialogService.ShowTorrentUnknownAsync(unknown))
        {
            await cancellation.CancelAsync();
        }

        return unknown;
    }

    // The numbers of the selection, then the files written and what to do with the list, or why there is none (without a
    // file chosen, or an output)
    private Task TellTorrentSelectionAsync(TorrentSelectionResult result, TorrentSelectionOutput? output, OneGameOneRomState oneGameOneRom)
    {
        var lines = result.DescribeSummary(oneGameOneRom).Select(_localization.Format).ToList();
        List<string> paragraphs = [string.Join("\n• ", lines)];
        if (output is null || result.ChosenCount == 0)
        {
            paragraphs.Insert(0, _localization.Tr(result.RecognizesNothing ? "log.torrent_nothing_recognized" : "log.torrent_nothing_chosen"));
            return _dialogService.ShowWarningAsync(_localization.Tr("dialog.torrent_empty_title"), string.Join("\n\n", paragraphs));
        }

        if (result.HasManyUnknownFiles)
        {
            paragraphs.Add(_localization.Tr("log.torrent_many_unknown", ("unknown", result.UnknownCount), ("total", result.Files.Count)));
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
