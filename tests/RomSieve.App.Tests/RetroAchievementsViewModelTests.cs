using System.Globalization;
using System.Text.Json;
using RomSieve.App.ViewModels;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.App.Tests;

/// <summary>
/// RetroAchievements section of the preferences: systems wanted (No-Intro DATs of the sort, or all of them), update
/// greyed with its reason, update and its result, cancellation, key kept without ever being shown, data of the cache
/// listed; options of the Filters page; badge and detail line of the table. A fake service answers: no test reaches the
/// network.
/// </summary>
public sealed class RetroAchievementsViewModelTests : IDisposable
{
    private const int GameBoy = 4;
    private const int GameBoyAdvance = 5;
    private const string Key = "test-key-0123456789";

    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectoryFixture _tmp = new();
    private readonly LocalizationService _localization = new("fr");
    private readonly FrontendPlatformService _platforms = new();
    private readonly FakeRetroAchievements _service = new();
    private readonly HeadlessDialogService _dialogs = new();
    private readonly List<(string Name, NamingConvention Convention)> _dats = [];

    public void Dispose() => _tmp.Dispose();

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeRetroAchievements : IRetroAchievementsService
    {
        public RetroAchievementsSnapshot Snapshot { get; set; } = new(RetroAchievementsData.Empty, null);
        public string? StoredKey { get; set; }
        public List<string?> SavedKeys { get; } = [];
        public Exception? SaveError { get; set; }
        public List<(string Key, int[] Systems)> Updates { get; } = [];
        public Func<IProgress<RetroAchievementsUpdateProgress>?, CancellationToken, Task<RetroAchievementsUpdateResult>>? OnUpdate { get; set; }

        public string CachePath => "retroachievements_cache.json";
        public string KeyPath => "retroachievements.json";
        public IReadOnlyList<int> SupportedSystems { get; set; } = [GameBoy, GameBoyAdvance, 7];
        public RetroAchievementsSnapshot Load() => Snapshot;
        public string? LoadApiKey() => StoredKey;

        public void SaveApiKey(string? apiKey)
        {
            if (SaveError is not null)
            {
                throw SaveError;
            }

            SavedKeys.Add(apiKey);
            StoredKey = apiKey;
        }

        public Task<RetroAchievementsUpdateResult> UpdateAsync(
            string apiKey,
            IReadOnlyCollection<int> systemIds,
            IProgress<RetroAchievementsUpdateProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Updates.Add((apiKey, [.. systemIds]));
            return OnUpdate?.Invoke(progress, cancellationToken)
                ?? Task.FromResult(new RetroAchievementsUpdateResult(Snapshot.Data, [], RetroAchievementsUpdateStop.None));
        }
    }

    private RetroAchievementsViewModel Create() =>
        new(_service, _platforms, _localization, _dialogs, new UiStringsIndexer(_localization), () => _dats, new FixedClock(Now));

    private static RetroAchievementsData Data(DateTimeOffset downloadedAt, params (int System, int Games)[] systems) =>
        Data(downloadedAt, null, systems);

    private static RetroAchievementsData Data(DateTimeOffset downloadedAt, DateTimeOffset? retryAfter, params (int System, int Games)[] systems) =>
        new(
            systems.ToDictionary(
                s => s.System,
                s => new RetroAchievementsSystemData(
                    s.System,
                    downloadedAt,
                    [.. Enumerable.Range(1, s.Games).Select(i => new RetroAchievementsGame(i, $"Game {i}", 10, 50, ["00112233445566778899aabbccddeeff"]))])),
            retryAfter);

    private static string Local(DateTimeOffset time, string format) => time.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);

    private void WithGameBoyDat() => _dats.Add(("Nintendo - Game Boy", NamingConvention.NoIntro));

    // =========================================================================
    // Systems wanted
    // =========================================================================

    [Fact]
    public void WantedSystems_ShouldBeThoseOfTheNoIntroDatsOfTheSortOnly()
    {
        _dats.Add(("Nintendo - Game Boy Advance", NamingConvention.NoIntro));
        _dats.Add(("Nintendo - Game Boy (Private)", NamingConvention.NoIntro));
        _dats.Add(("Nintendo - Game Boy", NamingConvention.NoIntro));
        _dats.Add(("Nintendo Game Boy", NamingConvention.Tosec));
        _dats.Add(("Sony - PlayStation", NamingConvention.Redump));
        var vm = Create();

        vm.WantedSystems().Should().Equal(GameBoy, GameBoyAdvance);
        vm.WantedSystemsText.Should().Be("Systèmes des DAT du tri : Nintendo - Game Boy, Nintendo - Game Boy Advance.");
    }

    [Fact]
    public void AllSystems_ShouldWantEverySupportedSystem()
    {
        var vm = Create();
        vm.WantedSystems().Should().BeEmpty();
        vm.WantedSystemsText.Should().Be(_localization.Tr("prefs.ra_wanted_none"));

        vm.AllSystems = true;

        vm.WantedSystems().Should().Equal(GameBoy, GameBoyAdvance, 7);
        vm.WantedSystemsText.Should().Be("La mise à jour demande les 3 systèmes dont RomSieve calcule l'empreinte.");
    }

    [Fact]
    public void SystemName_ShouldBeTheFirstDatOfItsPlatform_OrItsNumber()
    {
        var vm = Create();

        vm.SystemName(GameBoy).Should().Be("Nintendo - Game Boy");
        vm.SystemName(99999).Should().Be("Système 99999");
    }

    // =========================================================================
    // Update greyed with its reason
    // =========================================================================

    [Fact]
    public void Update_WithoutKey_ShouldBeGreyedWithItsReason()
    {
        WithGameBoyDat();
        var vm = Create();

        vm.CanUpdate.Should().BeFalse();
        vm.UpdateCommand.CanExecute(null).Should().BeFalse();
        vm.UpdateTooltip.Should().Be(_localization.Tr("prefs.ra_blocked_no_key"));

        vm.ApiKey = Key;

        vm.CanUpdate.Should().BeTrue();
        vm.UpdateCommand.CanExecute(null).Should().BeTrue();
        vm.UpdateTooltip.Should().Be(_localization.Tr("prefs.ra_tooltip_update"));
    }

    [Fact]
    public async Task Update_WhileTheServerAskedToWait_ShouldBeGreyedUntilItsDate()
    {
        WithGameBoyDat();
        var retryAfter = Now.AddHours(2);
        _service.Snapshot = new(Data(Now.AddDays(-3), retryAfter, (GameBoy, 1)), null);
        _service.StoredKey = Key;
        var vm = Create();
        await vm.LoadAsync();

        vm.CanUpdate.Should().BeFalse();
        vm.UpdateTooltip.Should().Be(_localization.Tr("prefs.ra_blocked_retry_after", ("date", Local(retryAfter, "yyyy-MM-dd HH:mm"))));
    }

    [Fact]
    public void Update_WithoutSystemToDownload_ShouldBeGreyed()
    {
        _dats.Add(("Nintendo Game Boy", NamingConvention.Tosec));
        var vm = Create();
        vm.ApiKey = Key;

        vm.CanUpdate.Should().BeFalse();
        vm.UpdateTooltip.Should().Be(_localization.Tr("prefs.ra_blocked_no_system"));

        vm.AllSystems = true;
        vm.CanUpdate.Should().BeTrue();
    }

    [Fact]
    public async Task Update_WhenEverySystemWantedWasDownloadedLessThan24HoursAgo_ShouldBeGreyed()
    {
        WithGameBoyDat();
        var downloaded = Now.AddHours(-3);
        _service.Snapshot = new(Data(downloaded, (GameBoy, 2)), null);
        _service.StoredKey = Key;
        var vm = Create();
        await vm.LoadAsync();

        vm.CanUpdate.Should().BeFalse();
        vm.UpdateTooltip.Should().Be(_localization.Tr("prefs.ra_blocked_up_to_date", ("date", Local(downloaded.AddHours(24), "yyyy-MM-dd HH:mm"))));

        // Another system wanted, never downloaded, gives the button back
        _dats.Add(("Nintendo - Game Boy Advance", NamingConvention.NoIntro));
        vm.Refresh();
        vm.CanUpdate.Should().BeTrue();
    }

    [Fact]
    public async Task Update_WhenTheSystemWasDownloadedMoreThan24HoursAgo_ShouldBePossible()
    {
        WithGameBoyDat();
        _service.Snapshot = new(Data(Now.AddHours(-25), (GameBoy, 2)), null);
        _service.StoredKey = Key;
        var vm = Create();
        await vm.LoadAsync();

        vm.CanUpdate.Should().BeTrue();
    }

    // =========================================================================
    // Update
    // =========================================================================

    [Fact]
    public async Task Update_ShouldKeepTheKeyAskForTheSystemsWantedAndSayWhatItDid()
    {
        WithGameBoyDat();
        var vm = Create();
        vm.ApiKey = $"  {Key} ";
        _service.OnUpdate = (_, _) => Task.FromResult(new RetroAchievementsUpdateResult(
            Data(Now, (GameBoy, 3)),
            [new RetroAchievementsSystemOutcome(GameBoy, RetroAchievementsSystemStatus.Downloaded, 3)],
            RetroAchievementsUpdateStop.None));

        await vm.UpdateCommand.ExecuteAsync(null);

        _service.SavedKeys.Should().Equal(Key);
        var asked = _service.Updates.Should().ContainSingle().Subject;
        asked.Key.Should().Be(Key);
        asked.Systems.Should().Equal(GameBoy);
        vm.ResultText.Should().Be("Mise à jour terminée : 1 système téléchargé, 0 déjà à jour.");
        vm.IsResultError.Should().BeFalse();
        vm.IsUpdating.Should().BeFalse();
        vm.Systems.Should().ContainSingle().Which.Should().Be(
            new RetroAchievementsSystemRow(GameBoy, "Nintendo - Game Boy", Local(Now, "yyyy-MM-dd"), "3 jeux"));
        vm.DataStatusText.Should().Be($"Données de 1 système, la plus ancienne du {Local(Now, "yyyy-MM-dd")}.");
        vm.FiltersStatusText.Should().Be($"Données de 1 système du {Local(Now, "yyyy-MM-dd")} (Préférences, RetroAchievements).");
        vm.CanUpdate.Should().BeFalse("the system was just downloaded");
        vm.ResultText.Should().NotContain(Key);
    }

    [Theory]
    [InlineData(RetroAchievementsUpdateStop.KeyRefused, "retroachievements.result_key_refused")]
    [InlineData(RetroAchievementsUpdateStop.NetworkError, "retroachievements.result_network_error")]
    public async Task Update_StoppedByARefusal_ShouldSayItAsAnError(RetroAchievementsUpdateStop stop, string key)
    {
        WithGameBoyDat();
        var vm = Create();
        vm.ApiKey = Key;
        _service.OnUpdate = (_, _) => Task.FromResult(new RetroAchievementsUpdateResult(
            RetroAchievementsData.Empty,
            [new RetroAchievementsSystemOutcome(GameBoy, RetroAchievementsSystemStatus.Failed, 0)],
            stop));

        await vm.UpdateCommand.ExecuteAsync(null);

        vm.ResultText.Should().Be(_localization.Tr(key));
        vm.IsResultError.Should().BeTrue();
        vm.HasResult.Should().BeTrue();
    }

    [Fact]
    public async Task Update_StoppedByTheServerThatAsksToWait_ShouldGiveTheDateAndGreyTheButton()
    {
        WithGameBoyDat();
        var vm = Create();
        vm.ApiKey = Key;
        var retryAfter = Now.AddHours(1);
        _service.OnUpdate = (_, _) => Task.FromResult(new RetroAchievementsUpdateResult(
            Data(Now, retryAfter), [], RetroAchievementsUpdateStop.TooManyRequests, 429));

        await vm.UpdateCommand.ExecuteAsync(null);

        var date = Local(retryAfter, "yyyy-MM-dd HH:mm");
        vm.ResultText.Should().Be(_localization.Tr("retroachievements.result_retry_after", ("date", date)));
        vm.CanUpdate.Should().BeFalse();
        vm.UpdateTooltip.Should().Be(_localization.Tr("prefs.ra_blocked_retry_after", ("date", date)));
    }

    [Fact]
    public async Task Update_WithAServerErrorOrASystemThatFailed_ShouldSayIt()
    {
        WithGameBoyDat();
        var vm = Create();
        vm.ApiKey = Key;
        _service.OnUpdate = (_, _) => Task.FromResult(new RetroAchievementsUpdateResult(
            RetroAchievementsData.Empty, [], RetroAchievementsUpdateStop.ServerError, 503));

        await vm.UpdateCommand.ExecuteAsync(null);
        vm.ResultText.Should().Be(_localization.Tr("retroachievements.result_server_error", ("status", 503)));

        _service.OnUpdate = (_, _) => Task.FromResult(new RetroAchievementsUpdateResult(
            RetroAchievementsData.Empty,
            [new RetroAchievementsSystemOutcome(GameBoy, RetroAchievementsSystemStatus.Failed, 0)],
            RetroAchievementsUpdateStop.None));
        await vm.UpdateCommand.ExecuteAsync(null);
        vm.ResultText.Should().Be(_localization.Tr("retroachievements.result_failed", ("systems", "Nintendo - Game Boy")));
        vm.IsResultError.Should().BeTrue();
    }

    [Fact]
    public async Task Update_ShouldShowItsProgress_AndStopWhenCancelled()
    {
        WithGameBoyDat();
        _dats.Add(("Nintendo - Game Boy Advance", NamingConvention.NoIntro));
        var vm = Create();
        vm.ApiKey = Key;
        var reported = new TaskCompletionSource();
        _service.OnUpdate = async (progress, token) =>
        {
            progress!.Report(new RetroAchievementsUpdateProgress(1, 2, GameBoyAdvance));
            reported.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            catch (OperationCanceledException)
            {
            }

            return new RetroAchievementsUpdateResult(RetroAchievementsData.Empty, [], RetroAchievementsUpdateStop.Cancelled);
        };

        var update = vm.UpdateCommand.ExecuteAsync(null);
        await reported.Task.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 0; i < 200 && vm.ProgressText.Length == 0; i++)
        {
            await Task.Delay(25);
        }

        vm.IsUpdating.Should().BeTrue();
        vm.CanUpdate.Should().BeFalse();
        vm.ProgressText.Should().Be("Téléchargement de Nintendo - Game Boy Advance (2 sur 2)...");
        vm.ProgressValue.Should().Be(1);
        vm.ProgressMaximum.Should().Be(2);

        vm.UpdateCancelCommand.Execute(null);
        await update.WaitAsync(TimeSpan.FromSeconds(10));

        vm.IsUpdating.Should().BeFalse();
        vm.ProgressText.Should().BeEmpty();
        vm.ResultText.Should().Be(_localization.Tr("retroachievements.result_cancelled"));
        vm.IsResultError.Should().BeFalse("stopping is the choice of the user");
    }

    // =========================================================================
    // Key and data
    // =========================================================================

    [Fact]
    public async Task Load_ShouldShowTheKeyAndTheSystemsOfTheCache()
    {
        var downloaded = Now.AddDays(-2);
        _service.Snapshot = new(Data(downloaded, (GameBoyAdvance, 1), (GameBoy, 2)), null);
        _service.StoredKey = Key;
        var vm = Create();
        vm.DataStatusText.Should().Be(_localization.Tr("prefs.ra_status_none"));
        vm.FiltersStatusText.Should().Be(_localization.Tr("filters.ra_status_none"));

        await vm.LoadAsync();

        vm.ApiKey.Should().Be(Key);
        vm.HasSystems.Should().BeTrue();
        vm.Systems.Select(s => (s.Name, s.GamesText)).Should().Equal(
            ("Nintendo - Game Boy", "2 jeux"),
            ("Nintendo - Game Boy Advance", "1 jeu"));
        vm.DataStatusText.Should().Be($"Données de 2 systèmes, la plus ancienne du {Local(downloaded, "yyyy-MM-dd")}.");

        // Nothing changed: closing the window writes nothing
        vm.SaveKey();
        _service.SavedKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task Load_OfAnUnreadableCache_ShouldShowItsWarning()
    {
        _service.Snapshot = new(RetroAchievementsData.Empty, LocalizedMessage.Create("prefs.ra_status_none"));
        var vm = Create();

        await vm.LoadAsync();

        vm.DataStatusText.Should().Be(_localization.Tr("prefs.ra_status_none"));
        vm.FiltersStatusText.Should().Be(_localization.Tr("prefs.ra_status_none"), "the warning of the cache comes first");
    }

    [Fact]
    public void SaveKey_ShouldKeepAChangedKey_AndAnEmptyOneRemovesIt()
    {
        var vm = Create();

        vm.ApiKey = $" {Key}";
        vm.SaveKey();
        vm.SaveKey();
        vm.ApiKey = "";
        vm.SaveKey();

        _service.SavedKeys.Should().Equal(Key, "");
    }

    [Fact]
    public void SaveKey_ThatCannotBeWritten_ShouldSayItWithoutTheKey()
    {
        var vm = Create();
        _service.SaveError = new UnauthorizedAccessException("Access denied");

        vm.ApiKey = Key;
        vm.SaveKey();

        vm.ResultText.Should().Be("La clé n'a pas pu être enregistrée : Access denied");
        vm.IsResultError.Should().BeTrue();
        vm.ResultText.Should().NotContain(Key);
    }

    [Fact]
    public async Task KeyPage_ShouldOpenTheSettingsOfTheAccount()
    {
        var vm = Create();

        await vm.OpenKeyPageCommand.ExecuteAsync(null);

        _dialogs.OpenedUrls.Should().Equal(RetroAchievementsViewModel.KeyPageUrl);
    }

    // =========================================================================
    // Through the main view model
    // =========================================================================

    [Fact]
    public async Task Preferences_ClosedDuringAnUpdate_ShouldStopItAndKeepTheKey()
    {
        var dialogs = new HeadlessDialogService();
        var vm = TestMainViewModel.Create(dialogs, _tmp.WriteText("config.json", "{}"), retroAchievementsService: _service);
        await vm.RetroAchievements.LoadTask;
        Task? update = null;
        var cancelled = false;
        _service.OnUpdate = async (_, token) =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }

            return new RetroAchievementsUpdateResult(RetroAchievementsData.Empty, [], RetroAchievementsUpdateStop.Cancelled);
        };
        dialogs.OnShowPreferences = preferences =>
        {
            preferences.RetroAchievements.AllSystems = true;
            preferences.RetroAchievements.ApiKey = Key;
            update = preferences.RetroAchievements.UpdateCommand.ExecuteAsync(null);
            return Task.CompletedTask;
        };

        await vm.Preferences.OpenCommand.ExecuteAsync(null);
        await update!.WaitAsync(TimeSpan.FromSeconds(10));

        cancelled.Should().BeTrue();
        vm.RetroAchievements.IsUpdating.Should().BeFalse();
        _service.StoredKey.Should().Be(Key);
    }

    [Fact]
    public async Task AllSystems_ShouldBeKeptInTheConfiguration_AndTheKeyNever()
    {
        var config = _tmp.WriteText("config.json", "{}");
        var vm = TestMainViewModel.Create(configFilePath: config, retroAchievementsService: _service);
        await vm.RetroAchievements.LoadTask;
        vm.RetroAchievements.AllSystems = true;
        vm.RetroAchievements.ApiKey = Key;

        await vm.SaveConfigurationAsync(config);

        var text = await File.ReadAllTextAsync(config);
        JsonDocument.Parse(text).RootElement.GetProperty(RetroAchievementsViewModel.AllSystemsKey).GetBoolean().Should().BeTrue();
        text.Should().NotContain(Key);
        TestMainViewModel.Create(configFilePath: config, retroAchievementsService: _service).RetroAchievements.AllSystems.Should().BeTrue();
    }

    [Fact]
    public void WantedSystems_ShouldFollowTheDatChosenAtTheCollectionStep()
    {
        var dat = _tmp.WriteText("gba.dat", """
            <?xml version="1.0"?>
            <datafile>
            	<header><name>Nintendo - Game Boy Advance</name><description>Nintendo - Game Boy Advance</description><homepage>No-Intro</homepage></header>
            	<game name="Game (World)"><description>Game (World)</description><rom name="Game (World).gba" size="4" crc="12345678"/></game>
            </datafile>
            """);
        var vm = TestMainViewModel.Create(configFilePath: _tmp.WriteText("config.json", "{}"), retroAchievementsService: _service);

        vm.Directories.DatFilePath = dat;

        vm.RetroAchievements.WantedSystems().Should().Equal(GameBoyAdvance);
    }

    // =========================================================================
    // Filters page and table
    // =========================================================================

    [Fact]
    public void FilterOptions_ShouldBeGreyedWithoutTheDataOrForMame()
    {
        var vm = TestMainViewModel.Create(configFilePath: _tmp.WriteText("config.json", "{}"), retroAchievementsService: _service);
        var filters = vm.Filters;
        vm.Directories.SelectedNamingConvention = NamingConvention.Tosec;

        filters.IsRetroAchievementsApplicable.Should().BeTrue("the frame acts whatever the convention shown");
        filters.IsRetroAchievementsOnlyEnabled.Should().BeFalse();
        filters.RetroAchievementsOnlyTooltip.Should().Be(_localization.Tr("filters.tooltip_retroachievements_only_off"));

        var notified = new List<string?>();
        filters.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        vm.NoIntroFilters.UseRetroAchievements = true;

        notified.Should().Contain(nameof(FiltersViewModel.IsRetroAchievementsOnlyEnabled));
        filters.IsRetroAchievementsOnlyEnabled.Should().BeTrue();
        filters.RetroAchievementsOnlyTooltip.Should().Be(_localization.Tr("filters.tooltip_retroachievements_only"));
        filters.UseRetroAchievementsTooltip.Should().Be(_localization.Tr("filters.tooltip_use_retroachievements"));

        vm.Directories.SelectedNamingConvention = NamingConvention.Mame;

        filters.IsRetroAchievementsApplicable.Should().BeFalse();
        filters.IsRetroAchievementsOnlyEnabled.Should().BeFalse();
        filters.UseRetroAchievementsTooltip.Should().Be(_localization.Tr("filters.tooltip_retroachievements_no_effect"));
        filters.RetroAchievementsOnlyTooltip.Should().Be(_localization.Tr("filters.tooltip_retroachievements_no_effect"));
    }

    [Fact]
    public void DetailLine_ShouldSayWhatRetroAchievementsRecognizes()
    {
        var game = new RetroAchievementsGame(1234, "Tetris", 25, 300, ["00112233445566778899aabbccddeeff"]);

        PreviewItemViewModel.FormatRetroAchievements(new RetroAchievementsRecognition(game, GameBoy), _localization)
            .Should().Be("Reconnue : Tetris (n° 1234), 25 succès, 300 points");
        PreviewItemViewModel.FormatRetroAchievements(new RetroAchievementsRecognition(null, GameBoy), _localization)
            .Should().Be("Non reconnue");
        PreviewItemViewModel.FormatRetroAchievements(null, _localization).Should().BeEmpty();
    }

    [Fact]
    public void Row_RecognizedByRetroAchievements_ShouldShowTheBadgeAndTheDetailLine()
    {
        var services = new CoreTestServices("fr");
        var game = new RetroAchievementsGame(1234, "Tetris", 25, 300, ["00112233445566778899aabbccddeeff"]);
        ProcessItem Item(RetroAchievementsRecognition? recognition) => new()
        {
            SourcePath = Path.Combine(_tmp.Path, "Tetris (World).gb"),
            FileSize = 4,
            Parsed = services.NoIntroParser.ParseRomFilename("Tetris (World).gb") with { RetroAchievements = recognition }
        };

        var recognized = new PreviewItemViewModel(Item(new(game, GameBoy)), services.I18n, services.FilterService, _tmp.Path);
        var notRecognized = new PreviewItemViewModel(Item(new(null, GameBoy)), services.I18n, services.FilterService, _tmp.Path);
        var unknown = new PreviewItemViewModel(Item(null), services.I18n, services.FilterService, _tmp.Path);

        recognized.IsRetroAchievementsRecognized.Should().BeTrue();
        recognized.RetroAchievementsTooltip.Should().Be(recognized.DetailRetroAchievementsText);
        recognized.DetailRetroAchievementsText.Should().StartWith("Reconnue : Tetris");
        notRecognized.IsRetroAchievementsRecognized.Should().BeFalse();
        notRecognized.DetailRetroAchievementsText.Should().Be("Non reconnue");
        unknown.IsRetroAchievementsRecognized.Should().BeFalse();
        unknown.DetailRetroAchievementsText.Should().BeEmpty();
    }
}
