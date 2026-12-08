using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RomSieve.App.Abstractions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

/// <summary>A system of the RetroAchievements data of the cache, as the preferences window lists it.</summary>
/// <param name="Id">Number of the system at RetroAchievements.</param>
/// <param name="Name">Name of its platform, that of its first DAT in the frontend table.</param>
/// <param name="DownloadedText">Date it was downloaded.</param>
/// <param name="GamesText">Number of its games that have achievements.</param>
public sealed record RetroAchievementsSystemRow(int Id, string Name, string DownloadedText, string GamesText);

/// <summary>
/// The RetroAchievements data RomSieve compares its files with: section of the preferences window (key of the user, link
/// to the page where it is found, update of the data with its progress and its cancellation, systems of the cache, « All
/// systems » box) and state of the data under the options of the Filters page (<see cref="DataStatusText"/>). Nothing
/// reaches the network but an update the user asks for, with the rules of <see cref="IRetroAchievementsService"/>: the
/// button is greyed, with its reason, while the server asked to wait, and while every system wanted was downloaded less
/// than 24 hours ago. The systems wanted are those of the No-Intro DATs of the sort, or every system RomSieve computes
/// the hashes of with « All systems » (decision 3 of <c>Futur/PlanRetroAchievements.md</c>). The key is shown masked,
/// and kept in its own file (never in <c>config.json</c>) when the window closes or an update starts; it never appears
/// in a message.
/// </summary>
public sealed partial class RetroAchievementsViewModel : ViewModelBase
{
    /// <summary>Key of <see cref="AllSystems"/> in <c>config.json</c>, interface state.</summary>
    public const string AllSystemsKey = "retroachievements_all_systems";

    /// <summary>Page of the account of the user at RetroAchievements, which shows the key of the API.</summary>
    public const string KeyPageUrl = "https://retroachievements.org/settings";

    private const string DateFormat = "yyyy-MM-dd";
    private const string DateTimeFormat = "yyyy-MM-dd HH:mm";

    private readonly IRetroAchievementsService _service;
    private readonly IFrontendPlatformService _platforms;
    private readonly ILocalizationService _localization;
    private readonly IDialogService _dialogService;
    private readonly Func<IReadOnlyList<(string Name, NamingConvention Convention)>> _chosenDats;
    private readonly TimeProvider _clock;

    private RetroAchievementsData _data = RetroAchievementsData.Empty;
    private LocalizedMessage? _cacheWarning;
    private LocalizedMessage? _result;
    private string? _savedKey;

    /// <param name="chosenDats">The DATs of the sort with their convention, read each time the systems wanted are.</param>
    /// <param name="clock">The clock the 24 hours and the wait the server asked for are measured with.</param>
    public RetroAchievementsViewModel(
        IRetroAchievementsService service,
        IFrontendPlatformService platforms,
        ILocalizationService localization,
        IDialogService dialogService,
        UiStringsIndexer i18n,
        Func<IReadOnlyList<(string Name, NamingConvention Convention)>> chosenDats,
        TimeProvider? clock = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _platforms = platforms ?? throw new ArgumentNullException(nameof(platforms));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        I18n = i18n ?? throw new ArgumentNullException(nameof(i18n));
        _chosenDats = chosenDats ?? throw new ArgumentNullException(nameof(chosenDats));
        _clock = clock ?? TimeProvider.System;
    }

    public UiStringsIndexer I18n { get; }

    /// <summary>The reading of the cache and of the key started by <see cref="LoadAsync"/>, for the tests.</summary>
    public Task LoadTask { get; private set; } = Task.CompletedTask;

    /// <summary>The key of the API the user typed, shown masked; kept by <see cref="SaveKey"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate), nameof(UpdateTooltip))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    private string _apiKey = string.Empty;

    /// <summary>Every system whose hashes RomSieve computes, rather than those of the DATs of the sort.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate), nameof(UpdateTooltip), nameof(WantedSystemsText))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    private bool _allSystems;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate), nameof(UpdateTooltip))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    private bool _isUpdating;

    /// <summary>The system being downloaded, during an update.</summary>
    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private double _progressMaximum = 1;

    /// <summary>Whether the last update, or the saving of the key, failed: its sentence is shown as an error.</summary>
    [ObservableProperty]
    private bool _isResultError;

    /// <summary>What the last update did, or why the key could not be kept; empty before.</summary>
    public string ResultText => _localization.Format(_result);

    public bool HasResult => _result is not null;

    /// <summary>The systems of the cache, by name.</summary>
    public ObservableCollection<RetroAchievementsSystemRow> Systems { get; } = [];

    public bool HasSystems => Systems.Count > 0;

    /// <summary>The state of the data, under the title of the section.</summary>
    public string DataStatusText => _localization.Format(DataStatus(forFilters: false));

    /// <summary>The state of the data under the options of the Filters page, which says where to update it.</summary>
    public string FiltersStatusText => _localization.Format(DataStatus(forFilters: true));

    /// <summary>The systems an update downloads: those of the DATs of the sort, or all of them.</summary>
    public string WantedSystemsText
    {
        get
        {
            if (AllSystems)
            {
                return _localization.Format(LocalizedMessage.Count("prefs.ra_wanted_all", _service.SupportedSystems.Count));
            }

            var wanted = WantedSystems();
            return wanted.Count == 0
                ? _localization.Tr("prefs.ra_wanted_none")
                : _localization.Tr("prefs.ra_wanted_dats", ("systems", string.Join(", ", wanted.Select(SystemName))));
        }
    }

    /// <summary>Why an update cannot start, or <c>null</c> when it can (also during an update, whose button is replaced).</summary>
    private LocalizedMessage? UpdateBlock()
    {
        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            return LocalizedMessage.Create("prefs.ra_blocked_no_key");
        }

        var now = _clock.GetUtcNow();
        if (_data.RetryAfter is { } retryAfter && retryAfter > now)
        {
            return LocalizedMessage.Create("prefs.ra_blocked_retry_after", ("date", LocalTime(retryAfter, DateTimeFormat)));
        }

        var wanted = WantedSystems();
        if (wanted.Count == 0)
        {
            return LocalizedMessage.Create("prefs.ra_blocked_no_system");
        }

        var downloaded = wanted.Select(id => _data.Systems.GetValueOrDefault(id)?.DownloadedAt).ToList();
        if (downloaded.All(at => at is { } time && now - time < RetroAchievementsService.MinimumInterval))
        {
            var next = downloaded.Min(at => at!.Value) + RetroAchievementsService.MinimumInterval;
            return LocalizedMessage.Create("prefs.ra_blocked_up_to_date", ("date", LocalTime(next, DateTimeFormat)));
        }

        return null;
    }

    public bool CanUpdate => !IsUpdating && UpdateBlock() is null;

    public string UpdateTooltip => UpdateBlock() is { } block ? _localization.Format(block) : _localization.Tr("prefs.ra_tooltip_update");

    /// <summary>
    /// Reads the cache and the key off the UI thread (the cache of many systems weighs a few megabytes), then shows them.
    /// </summary>
    public Task LoadAsync()
    {
        LoadTask = LoadCoreAsync();
        return LoadTask;
    }

    private async Task LoadCoreAsync()
    {
        var (snapshot, key) = await Task.Run(() => (_service.Load(), _service.LoadApiKey())).ConfigureAwait(true);
        _savedKey = key;
        ApiKey = key ?? string.Empty;
        _cacheWarning = snapshot.Warning;
        ShowData(snapshot.Data);
    }

    /// <summary>Shows the systems wanted again, before the window opens: the DATs of the sort may have changed.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(WantedSystemsText));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(UpdateTooltip));
        UpdateCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Keeps the key typed when it changed (an empty key removes the file); a key that cannot be written is reported in
    /// the section, without its value.
    /// </summary>
    public void SaveKey()
    {
        var key = ApiKey.Trim();
        if (key == (_savedKey ?? string.Empty))
        {
            return;
        }

        try
        {
            _service.SaveApiKey(key);
            _savedKey = key;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowResult(LocalizedMessage.Create("prefs.ra_key_not_saved", ("error", LocalizedMessage.Verbatim(ex.Message))), isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanUpdate), IncludeCancelCommand = true)]
    private async Task UpdateAsync(CancellationToken cancellationToken)
    {
        _result = null;
        OnPropertyChanged(nameof(ResultText));
        OnPropertyChanged(nameof(HasResult));
        SaveKey();
        var wanted = WantedSystems();
        IsUpdating = true;
        ProgressValue = 0;
        ProgressMaximum = Math.Max(1, wanted.Count);
        ProgressText = string.Empty;
        try
        {
            var progress = new Progress<RetroAchievementsUpdateProgress>(p =>
            {
                ProgressMaximum = Math.Max(1, p.Total);
                ProgressValue = p.Done;
                ProgressText = _localization.Tr(
                    "prefs.ra_progress",
                    ("system", SystemName(p.SystemId)),
                    ("done", p.Done + 1),
                    ("total", p.Total));
            });
            var result = await _service.UpdateAsync(ApiKey.Trim(), wanted, progress, cancellationToken).ConfigureAwait(true);
            _cacheWarning = null;
            ShowData(result.Data);
            ShowResult(Describe(result), isError: !result.Succeeded && result.Stop != RetroAchievementsUpdateStop.Cancelled);
        }
        finally
        {
            IsUpdating = false;
            ProgressText = string.Empty;
        }
    }

    [RelayCommand]
    private Task OpenKeyPageAsync() => _dialogService.OpenUrlAsync(KeyPageUrl);

    /// <summary>The systems an update asks for, in increasing order.</summary>
    internal IReadOnlyList<int> WantedSystems()
    {
        var supported = _service.SupportedSystems;
        if (AllSystems)
        {
            return supported;
        }

        // Only the No-Intro DATs are covered: a TOSEC DAT of a platform RetroAchievements knows asks for nothing (R3)
        return [.. _chosenDats()
            .Where(dat => dat.Convention == NamingConvention.NoIntro)
            .Select(dat => _platforms.FindRetroAchievements(dat.Name, dat.Convention))
            .Where(system => system is { IsSupported: true })
            .SelectMany(system => system!.Ids)
            .Where(supported.Contains)
            .Distinct()
            .Order()];
    }

    public void RefreshTranslations()
    {
        ShowData(_data);
        OnPropertyChanged(nameof(ResultText));
        OnPropertyChanged(nameof(WantedSystemsText));
        OnPropertyChanged(nameof(UpdateTooltip));
    }

    private void ShowData(RetroAchievementsData data)
    {
        _data = data;
        Systems.Clear();
        foreach (var system in data.Systems.Values
                     .Select(s => new RetroAchievementsSystemRow(
                         s.Id,
                         SystemName(s.Id),
                         LocalTime(s.DownloadedAt, DateFormat),
                         _localization.Format(LocalizedMessage.Count("prefs.ra_games", s.Games.Count))))
                     .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Systems.Add(system);
        }

        OnPropertyChanged(nameof(HasSystems));
        OnPropertyChanged(nameof(DataStatusText));
        OnPropertyChanged(nameof(FiltersStatusText));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(UpdateTooltip));
        UpdateCommand.NotifyCanExecuteChanged();
    }

    private void ShowResult(LocalizedMessage message, bool isError)
    {
        _result = message;
        IsResultError = isError;
        OnPropertyChanged(nameof(ResultText));
        OnPropertyChanged(nameof(HasResult));
    }

    private LocalizedMessage DataStatus(bool forFilters)
    {
        if (_cacheWarning is not null)
        {
            return _cacheWarning;
        }

        if (_data.Systems.Count == 0)
        {
            return LocalizedMessage.Create(forFilters ? "filters.ra_status_none" : "prefs.ra_status_none");
        }

        var oldest = _data.Systems.Values.Min(s => s.DownloadedAt);
        return LocalizedMessage.Create(
            forFilters ? "filters.ra_status" : "prefs.ra_status",
            ("systems", LocalizedMessage.Count("prefs.ra_systems", _data.Systems.Count)),
            ("date", LocalTime(oldest, DateFormat)));
    }

    // What an update did: the systems downloaded and up to date, those that failed, or why it stopped
    private LocalizedMessage Describe(RetroAchievementsUpdateResult result)
    {
        var failed = result.Systems.Where(s => s.Status == RetroAchievementsSystemStatus.Failed).Select(s => SystemName(s.SystemId)).ToList();
        return result.Stop switch
        {
            RetroAchievementsUpdateStop.KeyRefused => LocalizedMessage.Create("prefs.ra_result_key_refused"),
            RetroAchievementsUpdateStop.TooManyRequests or RetroAchievementsUpdateStop.RetryLater => LocalizedMessage.Create(
                "prefs.ra_result_retry_after",
                ("date", LocalTime(result.Data.RetryAfter ?? _clock.GetUtcNow(), DateTimeFormat))),
            RetroAchievementsUpdateStop.ServerError => LocalizedMessage.Create("prefs.ra_result_server_error", ("status", result.HttpStatus ?? 0)),
            RetroAchievementsUpdateStop.NetworkError => LocalizedMessage.Create("prefs.ra_result_network_error"),
            RetroAchievementsUpdateStop.CacheNotWritten => LocalizedMessage.Create("prefs.ra_result_cache_not_written", ("path", _service.CachePath)),
            RetroAchievementsUpdateStop.Cancelled => LocalizedMessage.Create("prefs.ra_result_cancelled"),
            _ when failed.Count > 0 => LocalizedMessage.Create("prefs.ra_result_failed", ("systems", string.Join(", ", failed))),
            _ => LocalizedMessage.Create(
                "prefs.ra_result_done",
                ("downloaded", LocalizedMessage.Count("prefs.ra_downloaded", result.Systems.Count(s => s.Status == RetroAchievementsSystemStatus.Downloaded))),
                ("up_to_date", LocalizedMessage.Count("prefs.ra_up_to_date", result.Systems.Count(s => s.Status == RetroAchievementsSystemStatus.UpToDate))))
        };
    }

    /// <summary>The name of a system: that of the first DAT of the first platform of the table that has it.</summary>
    internal string SystemName(int id) =>
        _platforms.Platforms.FirstOrDefault(p => p.RetroAchievements?.Ids.Contains(id) == true && p.DatNames.Count > 0)?.DatNames[0]
        ?? _localization.Tr("prefs.ra_system_unknown", ("id", id));

    private static string LocalTime(DateTimeOffset time, string format) =>
        time.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
}
