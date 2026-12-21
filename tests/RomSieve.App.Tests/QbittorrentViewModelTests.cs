using System.Net;
using RomSieve.App.ViewModels;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.FakeQbittorrent;

namespace RomSieve.App.Tests;

/// <summary>
/// The window that gives qBittorrent the files chosen in a torrent: when it connects, where the key goes, what it shows
/// before and after the sending, and what closing it loses. No test reaches the network (<see cref="FakeQbittorrent"/>).
/// </summary>
public sealed class QbittorrentViewModelTests : IDisposable
{
    private const string Key = "qbt_TestKey0123456789abcdefghijk";
    private const string Nas = "http://192.168.1.5:8080/";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly LocalizationService _i18n = new("fr");
    private readonly HeadlessDialogService _dialogs = new();
    private readonly List<LogMessage> _logs = [];

    public void Dispose() => _tmp.Dispose();

    /// <summary>A torrent of three files: the first one chosen, the second excluded, the third unknown to the DAT.</summary>
    internal static TorrentSelectionResult WriteSelection(string path)
    {
        string[] names = ["Space Quest (France).zip", "Space Quest (USA).zip", "Readme.txt"];
        TorrentFileStatus[] statuses = [TorrentFileStatus.Chosen, TorrentFileStatus.Excluded, TorrentFileStatus.Unknown];
        File.WriteAllBytes(path, TorrentTestEncoder.Encode(
            TorrentTestEncoder.Torrent("Set", [.. names.Select((name, i) => TorrentTestEncoder.File(name, 1024 * (i + 1)))])));
        var torrent = new TorrentReader().Read(path);
        return new TorrentSelectionResult(torrent, [.. torrent.Files.Select((f, i) => new TorrentFileChoice(f, statuses[i]))], [], []);
    }

    /// <summary>The torrent of <paramref name="selection"/> as qBittorrent has it, with these priorities (1 = downloaded).</summary>
    internal static TorrentState InQbittorrent(TorrentSelectionResult selection, params int[] priorities) => new(
        selection.Torrent.InfoHashV1,
        "Set",
        [.. selection.Torrent.Files.Select((f, i) => new FileState("Set/" + f.FullPath, f.Size, priorities[i]))]);

    private string TorrentPath => _tmp.GetFilePath("set.torrent");

    private string SettingsPath => _tmp.GetFilePath(QbittorrentService.SettingsFileName);

    private QbittorrentService CreateService(FakeQbittorrent fake) =>
        new(SettingsPath, new HttpClient(fake, disposeHandler: false), new TorrentReader());

    private QbittorrentViewModel Create(FakeQbittorrent fake, TorrentSelectionResult? selection = null, string destination = "", int changedBoxes = 0) => new(
        CreateService(fake),
        _dialogs,
        _i18n,
        new QbittorrentSendRequest(TorrentPath, selection ?? WriteSelection(TorrentPath), OneGameOneRomState.Active, destination, changedBoxes),
        (level, message) => _logs.Add(new LogMessage(level, message)));

    // =========================================================================
    // Connection
    // =========================================================================

    [Fact]
    public async Task Opening_WithoutAConnectionKept_ShouldReachNothingAndSayWhyItCannotSend()
    {
        var fake = new FakeQbittorrent();
        var vm = Create(fake);

        await vm.OpenAsync();

        fake.Requests.Should().BeEmpty();
        vm.Address.Should().Be(QbittorrentConnection.DefaultAddress);
        vm.ConnectionText.Should().BeEmpty();
        vm.SendCommand.CanExecute(null).Should().BeFalse();
        vm.SendTooltip.Should().Be("Testez d'abord la connexion.");
        vm.CanEditSavePath.Should().BeFalse();
        vm.SummaryText.Should().StartWith("Fichiers à télécharger : 1 sur 3");
    }

    [Fact]
    public async Task Connection_ThatSucceeds_ShouldBeKeptAndTriedAtTheNextOpening()
    {
        var fake = new FakeQbittorrent();

        var vm = Create(fake);
        await vm.ConnectCommand.ExecuteAsync(null);

        vm.ConnectionText.Should().Be("Connecté à qBittorrent v5.1.0");
        vm.IsConnectionError.Should().BeFalse();
        CreateService(fake).LoadConnection()!.ToString().Should().Be("http://127.0.0.1:8080/");
        fake.Changes.Should().BeEmpty("a test changes nothing");

        var next = Create(fake);
        await next.OpenAsync();
        next.SendCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Connection_ThatFails_ShouldSayWhyAndNotBeKept_ThenBeTriedAgain()
    {
        var fake = new FakeQbittorrent { Intercept = (_, _) => Task.FromResult<HttpResponseMessage?>(Text("Forbidden", HttpStatusCode.Forbidden)) };
        var vm = Create(fake);

        await vm.ConnectAsync();

        vm.IsConnectionError.Should().BeTrue();
        vm.ConnectionText.Should().Be(_i18n.Tr("qbittorrent.access_refused_local"));
        vm.SendCommand.CanExecute(null).Should().BeFalse();
        File.Exists(SettingsPath).Should().BeFalse();

        fake.Intercept = null;
        await vm.ConnectCommand.ExecuteAsync(null);
        vm.IsConnectionError.Should().BeFalse();
        vm.SendCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task AddressThatIsNone_ShouldBeRefusedWithoutARequest()
    {
        var fake = new FakeQbittorrent();
        var vm = Create(fake);
        vm.Address = "C:\\qBittorrent";

        await vm.ConnectAsync();

        vm.IsConnectionError.Should().BeTrue();
        fake.Requests.Should().BeEmpty();
        vm.Address = " ";
        vm.ConnectCommand.CanExecute(null).Should().BeFalse();
        vm.ConnectionText.Should().BeEmpty("the error was about another address");
    }

    [Fact]
    public async Task KeyKept_ShouldOnlyGoToItsAddress()
    {
        var fake = new FakeQbittorrent { ApiVersion = "2.16.2", Version = "v5.3.1", ApiKey = Key, LetsIn = false };
        CreateService(fake).SaveConnection(QbittorrentConnection.Create(Nas, Key));
        var vm = Create(fake);
        vm.ApiKey.Should().Be(Key);
        vm.KeyWarningText.Should().Contain("en clair").And.NotContain(Key);

        vm.Address = "http://192.168.1.6:8080";
        vm.ApiKey.Should().BeEmpty();
        vm.KeyWarningText.Should().BeEmpty();
        await vm.ConnectAsync();
        fake.Requests.Should().NotBeEmpty().And.OnlyContain(r => r.Authorization == null);

        vm.Address = "192.168.1.5:8080";
        vm.ApiKey.Should().Be(Key, "it is the address it was kept with");
        await vm.ConnectAsync();
        vm.IsConnectionError.Should().BeFalse();
    }

    [Fact]
    public async Task KeyTyped_ShouldStayWhenTheAddressIsCorrected_AndNeverBeWrittenOut()
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent { ApiVersion = "2.16.2", ApiKey = Key, LetsIn = false, Add = _ => InQbittorrent(selection, 1, 1, 1) };
        var vm = Create(fake, selection);
        vm.ApiKey = Key;
        vm.Address = Nas;
        vm.ApiKey.Should().Be(Key);

        await vm.ConnectAsync();
        await vm.SendAsync();

        CreateService(fake).LoadConnection()!.ApiKey.Should().Be(Key);
        new[] { vm.ConnectionText, vm.KeyWarningText, vm.ChangesText, vm.OutcomeText, vm.ApiKeyTooltip }.Should().NotContain(t => t.Contains(Key));
        var log = _logs.Should().ContainSingle().Subject;
        log.Message.Key.Should().Be("qbittorrent.sent");
        _i18n.Format(log.Message).Should().NotContain(Key);
    }

    [Fact]
    public async Task ConnectionThatCannotBeKept_ShouldStillBeUsed()
    {
        // A folder in place of the file
        Directory.CreateDirectory(SettingsPath);
        var vm = Create(new FakeQbittorrent());

        await vm.ConnectAsync();

        vm.ConnectionText.Should().StartWith("Connecté à qBittorrent v5.1.0").And.Contain("n'a pas pu être gardée");
        vm.IsConnectionError.Should().BeFalse();
        vm.SendCommand.CanExecute(null).Should().BeTrue();
    }

    // =========================================================================
    // Folder
    // =========================================================================

    [Fact]
    public async Task Folder_OfANewTorrent_ShouldBeTheOneOfQbittorrentOrTheOneGiven()
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent { Add = _ => InQbittorrent(selection, 1, 1, 1), DefaultSavePath = _tmp.Path, Folders = [_tmp.Path] };
        var vm = Create(fake, selection);
        await vm.ConnectAsync();
        vm.DefaultSavePath.Should().Be(_tmp.Path);
        vm.CanEditSavePath.Should().BeTrue();
        vm.ChangesText.Should().Be($"Torrent à ajouter, à l'arrêt, dans {_tmp.Path}\nFichiers à cocher : 1 (1.00 Ko)");

        var folder = Path.Combine(_tmp.Path, "Roms");
        _dialogs.NextPickedFolder = folder;
        _dialogs.OnShowQbittorrentFolders = _ => throw new InvalidOperationException("the folders of this computer are those of qBittorrent");
        vm.BrowseTooltip.Should().Be("Choisir un dossier de cet ordinateur.");
        vm.BrowseSavePathCommand.CanExecute(null).Should().BeTrue("qBittorrent is on this computer");
        await vm.BrowseSavePathCommand.ExecuteAsync(null);
        vm.ChangesText.Should().Contain(folder);
        await vm.SendCommand.ExecuteAsync(null);

        vm.IsOutcomeError.Should().BeFalse();
        fake.Torrents.Should().ContainSingle().Which.SavePath.Should().Be(folder);
    }

    [Fact]
    public async Task Folder_ShouldTellWhereTheFilesWait_AndWarnWhenQbittorrentDoesNotSeeIt()
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent();
        var torrent = InQbittorrent(selection, 1, 0, 0);
        (torrent.SavePath, torrent.DownloadPath) = ("/volumeUSB2/Redump", "/data/torrents/incomplete");
        fake.Torrents.Add(torrent);
        var vm = Create(fake, selection);

        await vm.ConnectAsync();

        vm.ChangesText.Split('\n').Skip(2).Should().Equal(
            "Fichiers dans /data/torrents/incomplete tant que tout n'est pas reçu, puis dans /volumeUSB2/Redump",
            _i18n.Tr("qbittorrent.preview_folder_missing", ("path", "/volumeUSB2/Redump")));
    }

    [Theory]
    [InlineData("/data/torrents", false, true)] // Seen: nothing is asked
    [InlineData("/volumeUSB2/Redump", true, true)]
    [InlineData("/volumeUSB2/Redump", false, false)]
    public async Task FolderTyped_ThatQbittorrentDoesNotSee_ShouldBeAskedAboutBeforeTheSending(string folder, bool answer, bool sends)
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent { Add = _ => InQbittorrent(selection, 1, 1, 1), IncompletePath = "/data/torrents/incomplete" };
        var vm = Create(fake, selection);
        vm.Address = Nas;
        await vm.ConnectAsync();
        vm.SavePath = folder;
        vm.ChangesText.Should().Contain($"Fichiers dans /data/torrents/incomplete tant que tout n'est pas reçu, puis dans {folder}")
            .And.NotContain("ne trouve pas", "it is only known at the sending");
        _dialogs.NextConfirmationResult = answer;

        await vm.SendCommand.ExecuteAsync(null);

        var asked = _dialogs.ShownMessages.Where(m => m.Level == "CONFIRM").ToList();
        asked.Should().HaveCount(folder.StartsWith("/volumeUSB2", StringComparison.Ordinal) ? 1 : 0);
        asked.TrueForAll(m => m.Message.Contains("ne trouve pas /volumeUSB2/Redump") && m.Message.EndsWith("Envoyer le choix quand même ?")).Should().BeTrue();
        fake.Torrents.Should().HaveCount(sends ? 1 : 0);
        vm.IsOutcomeError.Should().BeFalse();
        vm.SendCommand.CanExecute(null).Should().Be(!sends, "a choice not sent can be sent then");
    }

    [Fact]
    public async Task Folder_InTheDestination_ShouldBeRefused()
    {
        var destination = Path.Combine(_tmp.Path, "Sorted");
        var vm = Create(new FakeQbittorrent(), destination: destination);
        await vm.ConnectAsync();

        vm.SavePath = Path.Combine(destination, "Downloads");

        vm.SavePathError.Should().Contain("une purge de la destination");
        vm.SendCommand.CanExecute(null).Should().BeFalse();
        vm.SendTooltip.Should().Be(vm.SavePathError);
        vm.SavePath = string.Empty;
        vm.SendCommand.CanExecute(null).Should().BeTrue();
    }

    [Theory]
    [InlineData(Nas)]
    [InlineData("http://127.0.0.1:8080/")] // In a container of this computer, which has no such folder
    public async Task Folder_OfAnotherComputerOrAContainer_ShouldBeChosenAmongThoseQbittorrentSees(string address)
    {
        var fake = new FakeQbittorrent { DefaultSavePath = "/data/romsieve", Folders = ["/data/romsieve/Amiga/old", "/data/romsieve/MSX", "/data/films"] };
        var vm = Create(fake);
        vm.Address = address;
        await vm.ConnectAsync();
        vm.SavePathHint.Should().Contain("Docker");
        vm.BrowseTooltip.Should().Be("Choisir parmi les dossiers que voit qBittorrent.");
        _dialogs.OnShowQbittorrentFolders = async folders =>
        {
            folders.CanChoose.Should().BeFalse("no folder is open yet");
            await folders.OpenAsync();
            (folders.Path, folders.StatusText, folders.ChosenPath).Should().Be(("/data/romsieve", string.Empty, "/data/romsieve"));
            folders.Folders.Should().Equal("Amiga", "MSX");
            folders.OpenSelectedCommand.CanExecute(null).Should().BeFalse();

            await folders.OpenParentCommand.ExecuteAsync(null);
            folders.Folders.Should().Equal("films", "romsieve");
            folders.SelectedFolder = "romsieve";
            folders.ChosenText.Should().Be("Dossier choisi : /data/romsieve");
            await folders.OpenSelectedCommand.ExecuteAsync(null);
            folders.SelectedFolder.Should().BeNull();
            folders.SelectedFolder = "MSX";
            return folders.CanChoose;
        };

        await vm.BrowseSavePathCommand.ExecuteAsync(null);

        vm.SavePath.Should().Be("/data/romsieve/MSX");
        vm.ChangesText.Should().Contain("dans /data/romsieve/MSX");
        fake.Changes.Should().BeEmpty();

        // Another time, from the folder already there; none chosen leaves it
        _dialogs.OnShowQbittorrentFolders = async folders =>
        {
            await folders.OpenAsync();
            folders.Path.Should().Be("/data/romsieve/MSX");
            folders.StatusText.Should().Be("qBittorrent ne voit aucun dossier dans celui-ci.");
            return false;
        };
        await vm.BrowseSavePathCommand.ExecuteAsync(null);
        vm.SavePath.Should().Be("/data/romsieve/MSX");
    }

    [Fact]
    public async Task Folder_ShouldBeTyped_WhenQbittorrentCannotListItsOwn()
    {
        var vm = Create(new FakeQbittorrent { Folders = null });
        vm.Address = Nas;
        await vm.ConnectAsync();

        vm.CanEditSavePath.Should().BeTrue();
        vm.BrowseSavePathCommand.CanExecute(null).Should().BeFalse();
        vm.BrowseTooltip.Should().StartWith("Cette version de qBittorrent ne liste pas ses dossiers");
        vm.SavePathHint.Should().Contain("Docker");
    }

    [Fact]
    public async Task FoldersOfQbittorrent_ShouldSayWhatTheyCannotShow_AndKeepWhatTheyShow()
    {
        var fake = new FakeQbittorrent();
        var service = CreateService(fake);
        var preview = await service.PrepareAsync(QbittorrentConnection.Create(Nas), WriteSelection(TorrentPath));
        var folders = new QbittorrentFoldersViewModel(service, _i18n, preview, "/downloads/roms");

        await folders.OpenAsync();
        folders.StatusText.Should().Be("qBittorrent ne peut pas ouvrir /downloads/roms. Voici ce qu'il voit dans /downloads.");
        folders.IsError.Should().BeFalse();
        await folders.OpenParentAsync();
        folders.OpenParentCommand.CanExecute(null).Should().BeFalse("it is the root");

        fake.Intercept = (_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError);
        folders.SelectedFolder = "data";
        await folders.OpenSelectedAsync();
        folders.IsError.Should().BeTrue();
        folders.StatusText.Should().Contain(Nas);
        (folders.Path, folders.ChosenPath, folders.CanChoose).Should().Be(("/", "/data", true));

        // Closed while it reads: nothing is left
        fake.Intercept = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return null;
        };
        var reading = folders.OpenSelectedAsync();
        folders.CanChoose.Should().BeFalse();
        folders.Stop();
        await reading;
        (folders.IsBusy, folders.IsError, folders.StatusText).Should().Be((false, false, string.Empty));
    }

    // =========================================================================
    // What will change, and the sending
    // =========================================================================

    [Fact]
    public async Task NewTorrent_ShouldBeSentStoppedWithItsFilesAlone()
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent { Add = _ => InQbittorrent(selection, 1, 1, 1) };
        var vm = Create(fake, selection, changedBoxes: 1);
        await vm.ConnectAsync();
        vm.NeedsChoice.Should().BeFalse();
        vm.NeedsCloseConfirmation.Should().BeTrue();
        vm.HasChoiceThere.Should().BeFalse();

        await vm.SendAsync();

        vm.HasChoiceThere.Should().BeTrue();
        var torrent = fake.Torrents.Should().ContainSingle().Subject;
        torrent.Checked.Should().Equal("Set/Space Quest (France).zip");
        torrent.State.Should().Be("stoppedDL");
        vm.OutcomeText.Should().Be("Choix envoyé à qBittorrent. Fichiers à télécharger : 1 (1.00 Ko)\nLe torrent est à l'arrêt : démarrez-le dans qBittorrent.");
        vm.NeedsCloseConfirmation.Should().BeFalse();
        vm.ShowsChanges.Should().BeFalse("it is done");
        vm.SendCommand.CanExecute(null).Should().BeFalse();
        vm.SendTooltip.Should().StartWith("Choix envoyé.");

        await vm.ConnectAsync();
        vm.SendTooltip.Should().Contain("Rien à changer");
        vm.OutcomeText.Should().BeEmpty();
    }

    [Fact]
    public async Task FilesOfTheCollectionChecked_ShouldBeCounted_AndKeptUnlessToldOtherwise()
    {
        var chosen = WriteSelection(TorrentPath);
        var selection = new TorrentSelectionResult(
            chosen.Torrent,
            [.. chosen.Files.Select(f => f.Status == TorrentFileStatus.Excluded ? f with { Status = TorrentFileStatus.Owned } : f)],
            [],
            []);
        var fake = new FakeQbittorrent();
        fake.Torrents.Add(InQbittorrent(selection, 0, 1, 0));
        var vm = Create(fake, selection);

        await vm.ConnectAsync();

        vm.KeepsChecked.Should().BeTrue("files received from this torrent are still shared");
        vm.OthersText.Should().Be("Cochés, mais hors de votre choix : 1 (2.00 Ko)");
        vm.OwnedOthersText.Should().Be("Dont déjà dans votre collection (les décocher arrête leur partage) : 1 (2.00 Ko)");
        vm.UnknownOthersText.Should().BeEmpty();
        await vm.SendAsync();
        fake.Torrents[0].Checked.Should().Equal("Set/Space Quest (France).zip", "Set/Space Quest (USA).zip");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OtherFilesChecked_ShouldBeKeptOrUncheckedAsChosen(bool keeps)
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent();
        fake.Torrents.Add(InQbittorrent(selection, 0, 0, 1));
        var vm = Create(fake, selection);
        vm.SavePath = "/elsewhere";
        await vm.ConnectAsync();

        vm.NeedsChoice.Should().BeTrue();
        vm.KeepsChecked.Should().BeTrue("files checked there are kept unless told otherwise");
        vm.OthersText.Should().Be("Cochés, mais hors de votre choix : 1 (3.00 Ko)");
        vm.UnknownOthersText.Should().Contain("Dont inconnus du DAT").And.Contain(": 1 ");
        vm.ChangesText.Should().Contain("en cours").And.Contain("il sera arrêté");
        vm.TotalText.Should().Be("Total à télécharger : 2 (4.00 Ko)");
        vm.CanEditSavePath.Should().BeFalse();
        vm.SavePath.Should().BeEmpty();
        vm.SavePathHint.Should().Contain("son dossier ne change pas");
        vm.DefaultSavePath.Should().Be("/downloads");
        if (!keeps)
        {
            vm.ReplacesChecked = true;
            vm.TotalText.Should().Be("Total à télécharger : 1 (1.00 Ko)");
        }

        await vm.SendAsync();

        string[] expected = keeps ? ["Set/Space Quest (France).zip", "Set/Readme.txt"] : ["Set/Space Quest (France).zip"];
        fake.Torrents[0].Checked.Should().Equal(expected);
        vm.OutcomeText.Should().Contain("Le torrent a été arrêté : redémarrez-le dans qBittorrent.");
    }

    [Fact]
    public async Task EveryFileChecked_ShouldOfferTheChoiceOfRomSieveFirst()
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent();
        fake.Torrents.Add(InQbittorrent(selection, 1, 1, 1));
        var vm = Create(fake, selection, changedBoxes: 2);

        await vm.ConnectAsync();

        vm.ReplacesChecked.Should().BeTrue();
        vm.SendCommand.CanExecute(null).Should().BeTrue();
        vm.KeepsChecked = true;
        vm.SendCommand.CanExecute(null).Should().BeFalse("nothing would change");
        vm.ChangesText.Should().Be("Torrent déjà présent, en cours, dans /downloads\nRien à changer : la sélection est déjà la bonne.");
        vm.NeedsCloseConfirmation.Should().BeFalse("qBittorrent already has the choice");
        vm.HasChoiceThere.Should().BeTrue();
    }

    [Theory]
    [InlineData(1, "Fichiers déjà cochés")]
    [InlineData(0, "Fichiers à cocher")]
    public async Task Changes_ShouldLeaveOutTheCountsOfNoFile(int priority, string counted)
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent();
        fake.Torrents.Add(InQbittorrent(selection, priority, 0, 1));
        var vm = Create(fake, selection);

        await vm.ConnectAsync();
        vm.ReplacesChecked = true;

        vm.ChangesText.Should().Be($"Torrent déjà présent, en cours, dans /downloads : il sera arrêté\n{counted} : 1 (1.00 Ko)");
    }

    [Fact]
    public async Task ConnectionHint_ShouldGoOnceConnected_AndComeBackForAnotherAddressOrAFailure()
    {
        var fake = new FakeQbittorrent();
        var vm = Create(fake);
        vm.ShowsConnectionHint.Should().BeTrue("nothing connected yet");

        await vm.ConnectAsync();
        vm.ShowsConnectionHint.Should().BeFalse();
        Create(fake).ShowsConnectionHint.Should().BeFalse("the connection is kept");

        vm.Address = Nas;
        vm.ShowsConnectionHint.Should().BeTrue("this one is not known yet");

        vm.Address = QbittorrentConnection.DefaultAddress;
        vm.ShowsConnectionHint.Should().BeFalse();
        fake.Intercept = (_, _) => Task.FromResult<HttpResponseMessage?>(Text("Forbidden", HttpStatusCode.Forbidden));
        await vm.ConnectAsync();
        vm.ShowsConnectionHint.Should().BeTrue("it says how to let RomSieve in");
    }

    [Fact]
    public async Task FilesRenamedThere_ShouldBeNamedToCheckByHand()
    {
        var one = WriteSelection(TorrentPath);
        var two = new TorrentSelectionResult(
            one.Torrent, [one.Files[0], new TorrentFileChoice(one.Files[1].File, TorrentFileStatus.Chosen), one.Files[2]], [], []);
        var fake = new FakeQbittorrent();
        fake.Torrents.Add(new TorrentState(
            one.Torrent.InfoHashV1,
            "Set",
            new FileState("Set/Space Quest (France).zip", 1024, 0),
            new FileState("Set/Renamed.zip", 2048, 0),
            new FileState("Set/Readme.txt", 3072, 0)));
        var vm = Create(fake, two);

        await vm.ConnectAsync();
        vm.NotFoundPaths.Should().Be("Space Quest (USA).zip");
        await vm.SendAsync();

        vm.IsOutcomeError.Should().BeFalse();
        vm.NotFoundPaths.Should().Be("Space Quest (USA).zip");
        vm.NotFoundText.Should().Contain(": 1\n").And.Contain("Cochez ces fichiers vous-même");
    }

    [Fact]
    public async Task SendingThatFails_ShouldSayWhatIsLeft_AndNeedAnotherReading()
    {
        var selection = WriteSelection(TorrentPath);
        var fake = new FakeQbittorrent { Add = _ => InQbittorrent(selection, 1, 1, 1) };
        var vm = Create(fake, selection, changedBoxes: 1);
        await vm.ConnectAsync();
        fake.Intercept = (request, _) => Task.FromResult<HttpResponseMessage?>(
            request.Path == "torrents/filePrio" ? Text("Oops", HttpStatusCode.InternalServerError) : null);

        await vm.SendAsync();

        vm.IsOutcomeError.Should().BeTrue();
        vm.OutcomeText.Should().Contain("500").And.Contain("\n");
        _logs.Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warn);
        vm.SendTooltip.Should().Be("Testez d'abord la connexion.");
        vm.NeedsCloseConfirmation.Should().BeTrue();
        vm.HasChoiceThere.Should().BeTrue("the torrent was added with its files");

        fake.Intercept = null;
        await vm.ConnectAsync();
        await vm.SendAsync();
        vm.IsOutcomeError.Should().BeFalse();
        fake.Torrents.Should().ContainSingle().Which.Checked.Should().Equal("Set/Space Quest (France).zip");
    }

    [Fact]
    public async Task Stop_ShouldEndTheTest_AndLetItStartAgain()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeQbittorrent
        {
            Intercept = async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return null;
            }
        };
        var vm = Create(fake);

        var test = vm.ConnectAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.IsBusy.Should().BeTrue();
        vm.CloseText.Should().Be("Annuler");
        vm.CanEditConnection.Should().BeFalse();
        vm.ConnectCommand.CanExecute(null).Should().BeFalse();
        vm.Stop();
        await test.WaitAsync(TimeSpan.FromSeconds(10));

        vm.IsBusy.Should().BeFalse();
        vm.CloseText.Should().Be("Fermer");
        vm.ConnectionText.Should().BeEmpty();
        vm.ConnectCommand.CanExecute(null).Should().BeTrue();
    }

    // =========================================================================
    // Closing
    // =========================================================================

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(3, true, true)]
    [InlineData(3, false, false)]
    public async Task Closing_ShouldAskWhenBoxesChangedByHandWouldBeLost(int changed, bool answer, bool closes)
    {
        _dialogs.NextConfirmationResult = answer;

        (await Create(new FakeQbittorrent(), changedBoxes: changed).ConfirmCloseAsync()).Should().Be(closes);

        if (changed == 0)
        {
            _dialogs.ShownMessages.Should().BeEmpty();
        }
        else
        {
            _dialogs.ShownMessages.Should().ContainSingle().Which.Message.Should().Contain("« Fichiers inconnus du DAT » (3)");
        }
    }
}
