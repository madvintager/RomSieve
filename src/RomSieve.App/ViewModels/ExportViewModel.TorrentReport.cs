using System.IO;
using RomSieve.App.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.App.ViewModels;

// The exports of the results while they are those of a torrent
public sealed partial class ExportViewModel
{
    // Null: no torrent is ever shown in the table
    private readonly TorrentSessionViewModel? _torrentSession;
    private readonly Func<TorrentSelectionResult?> _chooseTorrentFiles;

    private bool IsTorrentShown => _torrentSession?.IsOpen == true;

    /// <summary>The report: that of the files of the torrent, in CSV only, while one is open.</summary>
    public string ReportLabel => _localization.Tr(IsTorrentShown ? "panel4.btn_export_torrent_report" : "panel4.btn_export");

    public string ReportTooltip => _localization.Tr(IsTorrentShown ? "panel4.tooltip_export_torrent_report" : "panel4.tooltip_export_report");

    /// <summary>What the export writes, or why a torrent has none: its files are not a collection.</summary>
    public string DatTooltip => _localization.Tr(IsTorrentShown ? "panel4.tooltip_torrent_no_dat" : "panel4.tooltip_export_dat");

    public string MissListTooltip => _localization.Tr(IsTorrentShown ? "panel4.tooltip_torrent_no_miss_list" : "panel4.tooltip_export_miss_list");

    private void NotifyExportTexts()
    {
        OnPropertyChanged(nameof(ReportLabel));
        OnPropertyChanged(nameof(ReportTooltip));
        OnPropertyChanged(nameof(DatTooltip));
        OnPropertyChanged(nameof(MissListTooltip));
    }

    /// <summary>
    /// Writes the CSV report of the files of the torrent, as the table shows them: the versions forced there and the games
    /// unchecked count.
    /// </summary>
    private async Task ExportTorrentReportAsync(string torrentPath)
    {
        // At once, on the thread of the table: a version forced meanwhile would change the items it reads
        if (_chooseTorrentFiles() is not { } result)
        {
            return;
        }

        var catalog = _getDatCatalog();
        var path = await _dialogService.PickSaveFileAsync(
            _localization.Tr("dialog.torrent_report_title"),
            Path.GetFileNameWithoutExtension(torrentPath) + DatCatalog.FilteredDatSuffix + ".csv",
            [new(_localization.Tr("dialog.export_csv_filter"), ["csv"])]);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            path += ".csv";
        }

        try
        {
            await Task.Run(() => _processorService.ExportTorrentReportAsync(result, torrentPath, path, catalog));
            _log(LogLevel.Ok, LocalizedMessage.Create("log.torrent_report_written", ("path", path)));
            await _dialogService.ShowInfoAsync(
                _localization.Tr("dialog.export_success_title"),
                _localization.Tr("dialog.export_success_msg", ("path", path)));
        }
        catch (Exception ex)
        {
            await _dialogService.ShowErrorAsync(
                _localization.Tr("dialog.export_error_title"),
                _localization.Tr("dialog.export_error_msg", ("path", path), ("error", ex.Message)));
        }
    }
}
