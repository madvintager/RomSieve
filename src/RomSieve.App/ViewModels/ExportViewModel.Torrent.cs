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
    private readonly Func<bool> _isMameCatalog;

    private bool _isSelectingTorrentFiles;

    /// <summary>
    /// The files of a torrent are chosen with a DAT, as the filtered DAT of the catalog, but not with a MAME DAT or
    /// software lists: a set may hold the games of other sets, which the torrent does not say.
    /// </summary>
    public bool CanSelectTorrentFiles => CanExportCatalogDat && _torrentReader is not null && !_isMameCatalog();

    /// <summary>
    /// Chooses the files of a torrent to download, those of the versions the current options keep among the ones it holds
    /// (<see cref="ISortProcessorService.SelectTorrentFilesAsync"/>), and writes their list, with a report when asked.
    /// Nothing is downloaded, and neither the source nor the last run is read.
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

        if (await PickTorrentOutputAsync(torrentPath) is not { } output)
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
        Task<IReadOnlyList<TorrentUnknownRelease>> ChooseUnknownAsync(TorrentSelectionResult found) => useUiDispatcher
            ? Dispatcher.UIThread.InvokeAsync(() => ShowUnknownFilesAsync(found, cancellation))
            : ShowUnknownFilesAsync(found, cancellation);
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
            await TellTorrentSelectionAsync(result, output, ReleaseSelector.Is1G1RActive(config.Filters));
        }
        catch (OperationCanceledException)
        {
            _log(LogLevel.Warn, LocalizedMessage.Create("log.torrent_cancelled"));
        }
        catch (Exception ex)
        {
            EndExport();
            await _dialogService.ShowErrorAsync(
                _localization.Tr("dialog.export_error_title"),
                _localization.Tr("dialog.export_error_msg", ("path", output.ListPath), ("error", ex.Message)));
        }
        finally
        {
            EndExport();
        }
    }

    /// <summary>
    /// The list to write, in the form chosen (both are <c>.txt</c> files, so the name does not tell it), and the report
    /// next to it when asked; null when cancelled.
    /// </summary>
    private async Task<TorrentSelectionOutput?> PickTorrentOutputAsync(string torrentPath)
    {
        var form = await _dialogService.ShowChoiceAsync(
            _localization.Tr("dialog.torrent_list_title"),
            _localization.Tr("dialog.torrent_list_choice"),
            [_localization.Tr("dialog.torrent_choice_aria2"), _localization.Tr("dialog.torrent_choice_paths")]);
        if (form is null)
        {
            return null;
        }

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
                form == 1 ? TorrentListFormat.Paths : TorrentListFormat.Aria2,
                report == 0 ? reportPath : null);
    }

    /// <summary>
    /// The releases that no game of the DAT is named as to choose too, checked in their window: shown once the others are
    /// chosen, and only when the options would keep some from their name. Cancel stops the whole choice.
    /// </summary>
    private async Task<IReadOnlyList<TorrentUnknownRelease>> ShowUnknownFilesAsync(TorrentSelectionResult found, CancellationTokenSource cancellation)
    {
        var unknown = new TorrentUnknownViewModel(found, _localization);
        if (!await _dialogService.ShowTorrentUnknownAsync(unknown))
        {
            await cancellation.CancelAsync();
        }

        return unknown.CheckedReleases;
    }

    // The numbers of the selection, then the files written and what to do with the list, or why there is none
    private Task TellTorrentSelectionAsync(TorrentSelectionResult result, TorrentSelectionOutput output, bool is1G1RActive)
    {
        var lines = result.DescribeSummary(is1G1RActive).Select(_localization.Format).ToList();
        List<string> paragraphs = [string.Join("\n• ", lines)];
        if (result.ChosenCount == 0)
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
