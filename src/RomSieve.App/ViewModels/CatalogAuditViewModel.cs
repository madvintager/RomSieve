using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RomSieve.App.Abstractions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

/// <summary>
/// The audit of the catalog in the interface (window <c>CatalogAuditWindow</c>): the audit the command <c>audit</c>
/// writes, made with the options of the moment on the DAT alone (<see cref="ISortProcessorService.AuditCatalogAsync(SortConfig, IProgress{SortProgress}?, IProgress{LogMessage}?, CancellationToken)"/>),
/// kept in memory and shown read only: a summary, the list of the DATs, the games of the DAT chosen, filtered by what
/// to show and by a search, and the detail of the game selected. Nothing is written but the report the user exports.
/// The games are never the items of the simulation table, which stand for files.
/// </summary>
public sealed partial class CatalogAuditViewModel : ViewModelBase
{
    private readonly ISortProcessorService _processorService;
    private readonly ILocalizationService _localization;
    private readonly IDialogService _dialogService;
    private readonly Func<SortConfig> _buildConfig;
    private readonly Action<LogLevel, LocalizedMessage>? _log;
    private CancellationTokenSource? _auditCancellation;
    private LocalizedMessage? _progressStep;
    private LocalizedMessage? _outcome;
    private int _filterVersion;

    /// <param name="buildConfig">The options of the moment, without the manual 1G1R choices of the table.</param>
    /// <param name="log">The log of the interface, which receives what the audit tells (anomalies, end).</param>
    public CatalogAuditViewModel(
        ISortProcessorService processorService,
        ILocalizationService localization,
        IDialogService dialogService,
        Func<SortConfig> buildConfig,
        Action<LogLevel, LocalizedMessage>? log = null)
    {
        _processorService = processorService;
        _localization = localization;
        _dialogService = dialogService;
        _buildConfig = buildConfig;
        _log = log;
        I18n = new UiStringsIndexer(localization);
        ShownOptions = new LocalizedOptionList<CatalogAuditShown>(
            localization,
            (CatalogAuditShown.All, "audit.shown_all"),
            (CatalogAuditShown.Kept, "audit.shown_kept"),
            (CatalogAuditShown.Excluded, "audit.shown_excluded"),
            (CatalogAuditShown.Duplicate, "audit.shown_duplicate"),
            (CatalogAuditShown.SharedWithOtherDats, "audit.shown_shared"),
            (CatalogAuditShown.SortedElsewhere, "audit.shown_elsewhere"),
            (CatalogAuditShown.Anomalies, "audit.shown_anomalies"));
    }

    /// <summary>The translations of the window, which has no other context.</summary>
    public UiStringsIndexer I18n { get; }

    public LocalizedOptionList<CatalogAuditShown> ShownOptions { get; }

    /// <summary>« Every DAT », then each DAT of the audit, in the order of the lot.</summary>
    public BulkObservableCollection<CatalogAuditDatViewModel> Dats { get; } = [];

    /// <summary>The games of the DAT chosen that the choice of what to show and the search keep.</summary>
    public BulkObservableCollection<CatalogAuditGameViewModel> Games { get; } = [];

    /// <summary>The audit runs (the options are read when it starts).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(StartLabel))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(ExportCommand))]
    private bool _isAuditing;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(ExportCommand))]
    private bool _isExporting;

    /// <summary>The audit shown, the last one finished; <c>null</c> before or during an audit.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport), nameof(SummaryText), nameof(IsLot), nameof(SharedText), nameof(OneGameOneRomText), nameof(IsOneGameOneRomWarning), nameof(StartLabel))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private CatalogAuditReport? _report;

    [ObservableProperty]
    private CatalogAuditDatViewModel? _selectedDat;

    [ObservableProperty]
    private CatalogAuditShown _shown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedGame))]
    private CatalogAuditGameViewModel? _selectedGame;

    /// <summary>Progress of the audit of a lot, from 0 to 100, DAT by DAT.</summary>
    [ObservableProperty]
    private int _progressPercentage;

    /// <summary>The step of the audit has no count (the DAT is read, a single DAT is selected).</summary>
    [ObservableProperty]
    private bool _isProgressIndeterminate = true;

    [ObservableProperty]
    private string _progressText = string.Empty;

    /// <summary>How many games the table shows, out of those of the DAT chosen.</summary>
    [ObservableProperty]
    private string _shownCountText = string.Empty;

    /// <summary>What happened to the last action (audit stopped or failed, report exported or not).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutcome))]
    private string _outcomeText = string.Empty;

    /// <summary>Whether the last outcome is a failure.</summary>
    [ObservableProperty]
    private bool _isOutcomeError;

    public bool IsIdle => !IsAuditing;

    public bool HasReport => Report is not null;

    public bool HasSearchText => SearchText.Length > 0;

    public bool HasSelectedGame => SelectedGame is not null;

    public bool HasOutcome => OutcomeText.Length > 0;

    /// <summary>The catalog is a lot of DATs, whose DATs may share ROMs.</summary>
    public bool IsLot => Report?.IsLot == true;

    /// <summary>« Audit » before the first audit, « Audit again » after it, with the options of the moment.</summary>
    public string StartLabel => _localization.Tr(HasReport ? "audit.start_again" : "audit.start");

    /// <summary>The task of the last audit started (tests).</summary>
    public Task AuditTask { get; private set; } = Task.CompletedTask;

    /// <summary>The task of the last filtering of the table (tests).</summary>
    public Task FilterTask { get; private set; } = Task.CompletedTask;

    public string SummaryText => Report?.Result is not { } result ? string.Empty : _localization.Tr(
        "audit.summary",
        ("dats", result.DatCount),
        ("games", result.GameCount),
        ("kept", result.KeptCount),
        ("excluded", result.ExcludedCount),
        ("duplicates", result.DuplicateCount));

    /// <summary>What the DATs of a lot share; empty for a catalog that is not a lot.</summary>
    public string SharedText => Report is { IsLot: true, Result: var result } ? _localization.Tr(
        "audit.summary_shared",
        ("shared", result.SharedRomCount),
        ("elsewhere", result.GamesSortedElsewhere),
        ("split", result.GamesSplit)) : string.Empty;

    /// <summary>What the audit says of the 1G1R choices: their anomalies, none, or a 1G1R that does not act.</summary>
    public string OneGameOneRomText => Report switch
    {
        null => string.Empty,
        { OneGameOneRom: OneGameOneRomState.Off } => _localization.Tr("audit.1g1r_off"),
        { OneGameOneRom: OneGameOneRomState.NoPriority } => _localization.Tr("audit.no_1g1r"),
        { Result.AnomalyCount: > 0 and var count } => _localization.Tr("audit.anomalies", ("count", count)),
        _ => _localization.Tr("audit.no_anomaly")
    };

    /// <summary>The 1G1R line calls for attention: anomalies, or a 1G1R that does not act.</summary>
    public bool IsOneGameOneRomWarning => Report is not null and not { OneGameOneRom: OneGameOneRomState.Active, Result.AnomalyCount: 0 };

    private bool CanStart() => !IsAuditing && !IsExporting;

    /// <summary>
    /// Audits the catalog with the options of the moment, aside from the interface; the audit shown before is dropped.
    /// Stopped, it shows nothing; failed, it says why.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    public Task StartAsync()
    {
        AuditTask = RunAuditAsync();
        return AuditTask;
    }

    private async Task RunAuditAsync()
    {
        using var cancellation = new CancellationTokenSource();
        _auditCancellation = cancellation;
        SetOutcome(null, isError: false);
        Report = null;
        Dats.ReplaceAll([]);
        Games.ReplaceAll([]);
        SelectedGame = null;
        ShownCountText = string.Empty;
        _progressStep = LocalizedMessage.Create("progress.reading_catalog_games");
        IsProgressIndeterminate = true;
        ProgressPercentage = 0;
        UpdateProgressText();
        IsAuditing = true;
        try
        {
            // The options are those of the moment: a change made while the audit runs is for the next one
            var config = _buildConfig();
            var progress = new Progress<SortProgress>(ReportProgress);
            IProgress<LogMessage>? log = _log is null ? null : new Progress<LogMessage>(message => _log(message.Level, message.Message));
            var (report, dats) = await Task.Run(async () =>
            {
                var audit = await _processorService.AuditCatalogAsync(config, progress, log, cancellation.Token).ConfigureAwait(false);
                return (audit, BuildDats(audit));
            }, cancellation.Token);

            Dats.ReplaceAll(dats);
            Report = report;
            SelectedDat = dats[0];
        }
        catch (OperationCanceledException)
        {
            SetOutcome(LocalizedMessage.Create("audit.stopped"), isError: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or DatFolderException)
        {
            SetOutcome(LocalizedMessage.Create("audit.failed", ("error", ex.Message)), isError: true);
        }
        finally
        {
            _auditCancellation = null;
            _progressStep = null;
            ProgressText = string.Empty;
            IsAuditing = false;
        }
    }

    /// <summary>« Every DAT » then each DAT, each game a row, built once for the whole audit.</summary>
    private List<CatalogAuditDatViewModel> BuildDats(CatalogAuditReport report)
    {
        var dats = new List<CatalogAuditDatViewModel>(report.Dats.Count + 1);
        var all = new List<CatalogAuditGameViewModel>(report.Result.GameCount);
        var perDat = new List<CatalogAuditDatViewModel>(report.Dats.Count);
        foreach (var dat in report.Dats)
        {
            var games = dat.Games.Select(game => new CatalogAuditGameViewModel(game, _localization)).ToList();
            all.AddRange(games);
            perDat.Add(new CatalogAuditDatViewModel(dat, games, report.Result, _localization));
        }

        dats.Add(new CatalogAuditDatViewModel(null, all, report.Result, _localization));
        dats.AddRange(perDat);
        return dats;
    }

    [RelayCommand(CanExecute = nameof(IsAuditing))]
    public void Stop() => _auditCancellation?.Cancel();

    private bool CanExport() => HasReport && !IsAuditing && !IsExporting;

    /// <summary>
    /// Writes the audit shown as the command writes its report (JSON or CSV, by the file chosen), without auditing again.
    /// The outcome is said in the window: a message box opened from a modal window could go behind it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExport))]
    public async Task ExportAsync()
    {
        if (Report is not { } report)
        {
            return;
        }

        FileDialogFilter[] filters =
        [
            new(_localization.Tr("dialog.export_csv_filter"), ["csv"]),
            new(_localization.Tr("dialog.export_json_filter"), ["json"])
        ];
        var path = await _dialogService.PickSaveFileAsync(_localization.Tr("audit.export_title"), "romsieve_audit.csv", filters);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            path += ".csv";
        }

        IsExporting = true;
        try
        {
            IProgress<LogMessage>? log = _log is null ? null : new Progress<LogMessage>(message => _log(message.Level, message.Message));
            await Task.Run(() => _processorService.ExportCatalogAuditAsync(report, path, log));
            SetOutcome(LocalizedMessage.Create("audit.exported", ("path", path)), isError: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            SetOutcome(LocalizedMessage.Create("audit.export_failed", ("path", path), ("error", ex.Message)), isError: true);
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    public void ClearSearch() => SearchText = string.Empty;

    partial void OnSelectedDatChanged(CatalogAuditDatViewModel? value) => Refilter();

    partial void OnShownChanged(CatalogAuditShown value) => Refilter();

    partial void OnSearchTextChanged(string value) => Refilter();

    /// <summary>
    /// Filters the games of the DAT chosen aside from the interface (a whole pack holds a million), then replaces the rows
    /// at once; the latest filtering wins. The game selected stays selected when it is still shown.
    /// </summary>
    private void Refilter()
    {
        var version = ++_filterVersion;
        var source = SelectedDat?.Games ?? [];
        var shown = Shown;
        var query = SearchQuery.Parse(SearchText);
        var selected = SelectedGame;
        FilterTask = FilterAsync();

        async Task FilterAsync()
        {
            var rows = shown == CatalogAuditShown.All && query.IsEmpty
                ? source as List<CatalogAuditGameViewModel> ?? [.. source]
                : await Task.Run(() => source.Where(row => row.IsShown(shown) && row.Matches(query)).ToList());
            if (version != _filterVersion)
            {
                return;
            }

            Games.ReplaceAll(rows);
            SelectedGame = selected is not null && rows.Contains(selected) ? selected : null;
            ShownCountText = _localization.Tr("audit.shown_count", ("shown", rows.Count), ("total", source.Count));
        }
    }

    private void ReportProgress(SortProgress progress)
    {
        // A step posted before the end of the audit may arrive after it
        if (!IsAuditing)
        {
            return;
        }

        _progressStep = progress.Message;
        IsProgressIndeterminate = progress.TotalCount <= 0;
        ProgressPercentage = progress.TotalCount <= 0 ? 0 : (int)(100L * progress.ProcessedCount / progress.TotalCount);
        UpdateProgressText();
    }

    private void UpdateProgressText() => ProgressText = _progressStep is null ? string.Empty : _localization.Format(_progressStep);

    private void SetOutcome(LocalizedMessage? outcome, bool isError)
    {
        _outcome = outcome;
        IsOutcomeError = isError;
        OutcomeText = outcome is null ? string.Empty : _localization.Format(outcome);
    }

    /// <summary>Translates the window again after a language switch, its rows when they are next shown.</summary>
    public void RefreshTranslations()
    {
        I18n.NotifyUpdated();
        ShownOptions.RefreshTranslations();
        foreach (var dat in Dats)
        {
            dat.Retranslate();
        }

        if (Dats.FirstOrDefault() is { IsAll: true } all)
        {
            foreach (var game in all.Games)
            {
                game.Retranslate();
            }
        }

        UpdateProgressText();
        SetOutcome(_outcome, IsOutcomeError);
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(SharedText));
        OnPropertyChanged(nameof(OneGameOneRomText));
        OnPropertyChanged(nameof(StartLabel));
        if (SelectedDat is not null)
        {
            ShownCountText = _localization.Tr("audit.shown_count", ("shown", Games.Count), ("total", SelectedDat.Games.Count));
        }
    }
}
