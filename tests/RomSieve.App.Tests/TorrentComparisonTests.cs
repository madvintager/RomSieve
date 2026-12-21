using System.IO.Hashing;
using System.Text;
using RomSieve.App.ViewModels;
using RomSieve.Core.Models;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.App.Tests;

/// <summary>
/// The torrent open compared with the collection of the user: what is read and when, what the table and the download say
/// of the games already there, and what a reading stopped leaves. The options never keep anything of it.
/// </summary>
public sealed class TorrentComparisonTests : IDisposable
{
    private const string Usa = "Space Quest (USA)";
    private const string France = "Space Quest (France)";
    private const string Puzzle = "Puzzle Time (Japan)";
    private const string Disk1 = "Long Saga (France) (Disc 1)";
    private const string Disk2 = "Long Saga (France) (Disc 2)";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new("fr");
    private readonly HeadlessDialogService _dialogs = new();

    public void Dispose() => _tmp.Dispose();

    [Fact]
    public async Task Comparison_ShouldOnlyDownloadWhatTheSourcesLack_AndLeaveThemUntouched()
    {
        var vm = await CreateAsync(owned: [France]);
        vm.TorrentCollection.CanCompare.Should().BeFalse("no torrent is open");
        await OpenAsync(vm, France, Usa, Puzzle);
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 2 fichiers (200 o)");
        vm.TorrentCollection.IsCompared.Should().BeFalse();
        var before = Directory.GetFiles(Source, "*", SearchOption.AllDirectories);

        await vm.TorrentCollection.CompareWithSourcesAsync();

        _dialogs.ShownMessages.Should().BeEmpty();
        vm.TorrentCollection.SummaryText.Should().Be($"Comparé à votre collection. Jeux du DAT entiers : 1, incomplets : 0. Dossiers : {Source}");
        vm.TorrentCollection.SummaryTooltip.Should().StartWith(Source).And.Contain("Fichiers : 1, dont inconnus du DAT : 0");
        var row = Row(vm, France);
        row.Status.Should().Be(FileStatus.Duplicate);
        row.StatusReasonText.Should().Be("Déjà dans votre collection");
        row.CanBeSortChecked.Should().BeFalse();
        row.DetailOwnedText.Should().Be(FileOf(Source, France));
        row.TooltipText.Should().Contain($"Votre collection : {FileOf(Source, France)}");
        row.TargetPathDisplay.Should().Be($"{France}.zip", "its place in the torrent");
        Row(vm, Puzzle).DetailOwnedText.Should().BeEmpty();
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 1 fichier (100 o)");
        vm.StatsBanner.VolumeText.Should().Be("Volume : 300 o → 100 o");
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
        vm.PreviewTable.HasComparison.Should().BeTrue("the rows tell what changed");
        vm.Log.Entries.Should().Contain(e => e.FormattedLine.Contains("Collection lue"), "the simulation keeps what the reading said");
        Directory.GetFiles(Source, "*", SearchOption.AllDirectories).Should().Equal(before);

        // Without a new reading, the choice of the torrent alone is back
        await vm.TorrentCollection.StopAsync();
        vm.TorrentCollection.IsCompared.Should().BeFalse();
        vm.TorrentCollection.SummaryText.Should().BeEmpty();
        Row(vm, France).Status.Should().Be(FileStatus.Valid);
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 2 fichiers (200 o)");

        await vm.TorrentCollection.CompareWithSourcesAsync();
        Row(vm, France).Status.Should().Be(FileStatus.Duplicate);
        vm.Log.Entries.Should().NotContain(e => e.FormattedLine.Contains("Collection lue"), "it is still in memory");
    }

    [Fact]
    public async Task Folders_ShouldBeTheSourcesTheDestinationBothOrOthers()
    {
        var vm = await CreateAsync(owned: [France]);
        vm.Directories.DestinationDir = _tmp.CreateSubdirectory("sorted");
        WriteRom(vm.Directories.DestinationDir, Puzzle);
        await OpenAsync(vm, France, Puzzle);
        vm.TorrentCollection.SourcesText.Should().Be(Source);
        vm.TorrentCollection.DestinationText.Should().Be(vm.Directories.DestinationDir);

        await vm.TorrentCollection.CompareWithDestinationAsync();
        Statuses(vm).Should().Equal((Puzzle, FileStatus.Duplicate), (France, FileStatus.Valid));

        await vm.TorrentCollection.CompareWithBothAsync();
        Statuses(vm).Should().Equal((Puzzle, FileStatus.Duplicate), (France, FileStatus.Duplicate));
        vm.TorrentCollection.Collection!.Folders.Should().Equal(Source, vm.Directories.DestinationDir);

        _dialogs.NextPickedFolders = [Source];
        await vm.TorrentCollection.CompareWithFoldersAsync();
        Statuses(vm).Should().Equal((Puzzle, FileStatus.Valid), (France, FileStatus.Duplicate));

        _dialogs.NextPickedFolders = [];
        await vm.TorrentCollection.CompareWithFoldersAsync();
        vm.TorrentCollection.Collection!.Folders.Should().Equal([Source], "choosing none changes nothing");

        vm.Directories.DestinationDir = "";
        vm.TorrentCollection.CompareWithDestinationCommand.CanExecute(null).Should().BeFalse();
        vm.TorrentCollection.CompareWithBothCommand.CanExecute(null).Should().BeFalse();
        vm.TorrentCollection.CompareWithSourcesCommand.CanExecute(null).Should().BeTrue();
        vm.TorrentCollection.DestinationText.Should().Be("Aucun dossier choisi");
        vm.Execution.IsSimulationCurrent.Should().BeTrue("the destination says nothing of the files to download");
    }

    [Fact]
    public async Task BetterVersion_ShouldOnlyBeDownloadedWithTheBox_OrForcedByHand()
    {
        var vm = await CreateAsync(owned: [Usa]);
        await OpenAsync(vm, France, Puzzle);
        await vm.TorrentCollection.CompareWithSourcesAsync();

        var better = Row(vm, France);
        better.Status.Should().Be(FileStatus.Excluded);
        better.StatusReasonText.Should().StartWith($"Vous avez déjà {Usa}.sfc, moins bien classée");
        var mine = Row(vm, Usa);
        mine.IsOwnedOnly.Should().BeTrue();
        mine.Status.Should().Be(FileStatus.Duplicate);
        mine.StatusReasonText.Should().Be("Dans votre collection ; le torrent n'a pas cette version");
        mine.SourceName.Should().Be(Path.GetFileName(FileOf(Source, Usa)), "its file on the disk");
        mine.DetailOwnedText.Should().Be(FileOf(Source, Usa));
        mine.SourcePathDisplay.Should().Be(Usa, "the game of the DAT, as for the rows of the torrent");
        mine.TargetPathDisplay.Should().BeEmpty();
        mine.Crc32Text.Should().Be("-");
        mine.CanBeSortChecked.Should().BeFalse();
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 1 fichier (100 o)");

        // One game alone, then back
        vm.Force1G1RWinner(better);
        better.Status.Should().Be(FileStatus.Valid);
        better.IsForcedWinner.Should().BeTrue();
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 2 fichiers (200 o)");
        vm.Reset1G1ROverrideForGame(better);
        better.Status.Should().Be(FileStatus.Excluded);
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 1 fichier (100 o)");

        // The box chooses again at once
        vm.TorrentCollection.DownloadsBetterVersions = true;
        await vm.TorrentCollection.ChoosingAgain;
        Row(vm, France).Status.Should().Be(FileStatus.Valid);
        Row(vm, France).StatusReasonText.Should().StartWith($"Mieux classée que votre version : {Usa}.sfc");
        Row(vm, Usa).Status.Should().Be(FileStatus.Excluded);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 2 fichiers (200 o)");
        vm.Log.Entries.Should().NotContain(e => e.FormattedLine.Contains("Collection lue"));

        // The version the user has, forced: it is kept, and nothing is downloaded for the game
        vm.Force1G1RWinner(Row(vm, Usa));
        Row(vm, Usa).IsForcedWinner.Should().BeTrue();
        Row(vm, Usa).StatusReasonText.Should().Be("Version choisie à la main, déjà dans votre collection");
        Row(vm, France).Status.Should().Be(FileStatus.Excluded);
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 1 fichier (100 o)");

        await vm.TorrentCollection.StopAsync();
        vm.TorrentCollection.DownloadsBetterVersions.Should().BeFalse("nothing is left to compare");
    }

    [Fact]
    public async Task EverythingOwned_ShouldBeSaid_AndAskNothing()
    {
        var vm = await CreateAsync(owned: [France, Puzzle]);
        await OpenAsync(vm, France, Usa, Puzzle);
        await vm.TorrentCollection.CompareWithSourcesAsync();

        vm.PartialSort.FooterSummaryText.Should().Be("Rien à télécharger : votre collection a déjà ces jeux");
        vm.StatsBanner.VolumeText.Should().Be("Volume : 300 o → 0.00 Mo");

        await vm.PartialSort.StartAsync();

        var (level, _, message) = _dialogs.ShownMessages.Should().ContainSingle().Subject;
        level.Should().Be("WARN");
        message.Should().StartWith(_services.I18n.Tr("log.torrent_nothing_lacking")).And.Contain("Déjà dans votre collection, non téléchargés : 2 (200 o)");
    }

    [Fact]
    public async Task Download_ShouldNameWhatCompletesTheCollection_AndSayToSortBothTogether()
    {
        var vm = await CreateAsync(owned: [Usa, Disk1]);
        await OpenAsync(vm, France, Disk1, Disk2);
        await vm.TorrentCollection.CompareWithSourcesAsync();
        vm.TorrentCollection.DownloadsBetterVersions = true;
        await vm.TorrentCollection.ChoosingAgain;
        Statuses(vm).Should().Contain((Disk1, FileStatus.Duplicate)).And.Contain((Disk2, FileStatus.Valid)).And.Contain((France, FileStatus.Valid));

        var list = _tmp.GetFilePath("liste.txt");
        _dialogs.NextPickedSaveFile = list;
        _dialogs.NextChoiceResults.Enqueue(1); // Paths, then a report
        _dialogs.NextChoiceResults.Enqueue(0);
        await vm.PartialSort.StartAsync();

        (await File.ReadAllLinesAsync(list)).Should().Equal($"{France}.zip", $"{Disk2}.zip");
        var report = _dialogs.ShownMessages.Last().Message;
        report.Should().Contain("Déjà dans votre collection, non téléchargés : 1")
            .And.Contain("Versions qui remplacent les vôtres : 1")
            .And.Contain("Disques qui complètent vos jeux : 1")
            .And.Contain("Triez ces téléchargements avec votre collection");
        (await File.ReadAllLinesAsync(Path.ChangeExtension(list, ".csv"))).Should().Contain(l => l.Contains($"{Disk1}.zip;100;owned"));
    }

    [Fact]
    public async Task UnknownVersionOfAnOwnedGame_ShouldNotBeProposed()
    {
        var vm = await CreateAsync(owned: [France]);
        await OpenAsync(vm, "Space Quest (Germany)", "Other Game (France)", Puzzle, Disk1, Disk2);
        await vm.TorrentCollection.CompareWithSourcesAsync();
        _dialogs.NextPickedSaveFile = _tmp.GetFilePath("liste.txt");
        _dialogs.NextChoiceResults.Enqueue(1);
        _dialogs.NextChoiceResults.Enqueue(0);

        await vm.PartialSort.StartAsync();

        var unknown = _dialogs.ShownTorrentUnknowns.Should().ContainSingle().Subject;
        unknown.CheckedReleases.SelectMany(r => r.Files).Select(f => f.FullPath).Should().Equal("Other Game (France).zip");
    }

    [Fact]
    public async Task ReadingStopped_ShouldLeaveTheTableAndTheComparisonAsTheyWere()
    {
        var vm = await CreateAsync(owned: [France]);
        await OpenAsync(vm, France, Usa, Puzzle);
        vm.PartialSort.SetChecked([Row(vm, Puzzle)], false);
        var rows = vm.AllPreviewItems.ToList();
        var footer = vm.PartialSort.FooterSummaryText;

        await StopWhileReadingAsync(vm, () => vm.TorrentCollection.CompareWithSourcesAsync());

        vm.TorrentCollection.IsCompared.Should().BeFalse();
        vm.Execution.IsRunning.Should().BeFalse();
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
        vm.AllPreviewItems.Should().Equal(rows);
        vm.PartialSort.FooterSummaryText.Should().Be(footer);
        Row(vm, France).CanBeSortChecked.Should().BeTrue();
        vm.Log.Entries.Should().Contain(e => e.FormattedLine.Contains("la table reste comme elle était"));
        _dialogs.ShownMessages.Should().BeEmpty();

        // With a comparison already there
        await vm.TorrentCollection.CompareWithSourcesAsync();
        WriteRom(Source, Puzzle);
        await StopWhileReadingAsync(vm, () => vm.TorrentCollection.ReadAgainAsync());

        vm.TorrentCollection.Collection!.WholeCount.Should().Be(1);
        Row(vm, France).Status.Should().Be(FileStatus.Duplicate);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();

        await vm.TorrentCollection.ReadAgainAsync();
        vm.TorrentCollection.Collection!.WholeCount.Should().Be(2, "the file received since");
        Row(vm, Puzzle).Status.Should().Be(FileStatus.Duplicate);
    }

    [Fact]
    public async Task MissingFolder_ShouldBeSaid_AndChangeNothing()
    {
        var vm = await CreateAsync(owned: [France]);
        await OpenAsync(vm, France);
        _dialogs.NextPickedFolders = [Source, _tmp.GetFilePath("gone")];

        await vm.TorrentCollection.CompareWithFoldersAsync();

        var (level, title, message) = _dialogs.ShownMessages.Should().ContainSingle().Subject;
        (level, title).Should().Be(("ERROR", "Lecture de la collection impossible"));
        message.Should().Contain("gone");
        vm.TorrentCollection.IsCompared.Should().BeFalse();
        Row(vm, France).Status.Should().Be(FileStatus.Valid);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
        vm.Execution.CanStartOperation.Should().BeTrue();
    }

    [Fact]
    public async Task ChangedOptions_ShouldOnlyReadTheCollectionAgainWhenTheyIdentifyOtherwise()
    {
        var vm = await CreateAsync(owned: [France]);
        await OpenAsync(vm, France, Usa, Puzzle);
        await vm.TorrentCollection.CompareWithSourcesAsync();
        var collection = vm.TorrentCollection.Collection;

        vm.NoIntroFilters.ExcludeDemos = !vm.NoIntroFilters.ExcludeDemos;
        vm.Execution.IsSimulationCurrent.Should().BeFalse();
        await vm.Execution.SimulateAsync();
        vm.TorrentCollection.Collection.Should().BeSameAs(collection);

        vm.Directories.VerifySha1 = !vm.Directories.VerifySha1;
        await vm.Execution.SimulateAsync();
        vm.TorrentCollection.Collection.Should().NotBeSameAs(collection);
        Row(vm, France).Status.Should().Be(FileStatus.Duplicate);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();

        // Stopped then: the simulation does not start either
        vm.Directories.VerifySha1 = !vm.Directories.VerifySha1;
        await StopWhileReadingAsync(vm, () => vm.Execution.SimulateAsync());
        vm.AllPreviewItems.Should().HaveCount(3);
        vm.Execution.IsSimulationCurrent.Should().BeFalse("the options are not those of the table");
    }

    [Fact]
    public async Task AnotherTorrent_ShouldBeComparedToo_UnlessThatWouldReadTheCollectionAgain()
    {
        var vm = await CreateAsync(owned: [France]);
        await OpenAsync(vm, Puzzle);
        await vm.TorrentCollection.CompareWithSourcesAsync();
        var collection = vm.TorrentCollection.Collection;

        await OpenAsync(vm, France, Puzzle);
        vm.TorrentCollection.Collection.Should().BeSameAs(collection);
        Row(vm, France).Status.Should().Be(FileStatus.Duplicate);

        vm.Torrent.Close();
        vm.TorrentCollection.CompareWithSourcesCommand.CanExecute(null).Should().BeFalse();
        vm.TorrentCollection.CanChange.Should().BeFalse();
        vm.Directories.VerifySha1 = !vm.Directories.VerifySha1;
        await OpenAsync(vm, France, Puzzle);

        vm.TorrentCollection.IsCompared.Should().BeFalse("opening a torrent never reads a collection");
        Row(vm, France).Status.Should().Be(FileStatus.Valid);
    }

    [Fact]
    public async Task RealSort_ShouldMakeTheNextComparisonReadTheFoldersAgain()
    {
        var vm = await CreateAsync(owned: [France]);
        vm.Directories.DestinationDir = _tmp.CreateSubdirectory("sorted");
        await OpenAsync(vm, France);
        await vm.TorrentCollection.CompareWithDestinationAsync();
        Row(vm, France).Status.Should().Be(FileStatus.Valid, "the destination is empty");
        vm.Torrent.Close();

        await vm.Execution.SimulateAsync();
        await vm.Execution.StartSortAsync();
        await OpenAsync(vm, France);
        vm.TorrentCollection.IsCompared.Should().BeFalse("the sort changed the folder compared");

        await vm.TorrentCollection.CompareWithDestinationAsync();
        Row(vm, France).Status.Should().Be(FileStatus.Duplicate);
    }

    [Fact]
    public async Task Comparison_ShouldLeaveNoTraceInTheConfiguration()
    {
        var vm = await CreateAsync(owned: [Usa]);
        _dialogs.NextPickedFolders = [Source];
        await OpenAsync(vm, France);
        var before = vm.ToConfigurationDictionary();

        await vm.TorrentCollection.CompareWithFoldersAsync();
        vm.TorrentCollection.DownloadsBetterVersions = true;
        await vm.TorrentCollection.ChoosingAgain;

        vm.ToConfigurationDictionary().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task LanguageChange_ShouldTranslateWhatIsSaidOfTheCollection()
    {
        var vm = await CreateAsync(owned: [France]);
        await OpenAsync(vm, France);
        await vm.TorrentCollection.CompareWithSourcesAsync();

        vm.UiLocale = "en";

        vm.TorrentCollection.SummaryText.Should().StartWith("Compared with your collection. Whole games of the DAT: 1");
        vm.PartialSort.FooterSummaryText.Should().StartWith("Nothing to download");
        Row(vm, France).TooltipText.Should().Contain("Your collection: ");
    }

    private static async Task StopWhileReadingAsync(MainViewModel vm, Func<Task> action)
    {
        var stopped = false;
        void StopAtTheFirstStep(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (!stopped && e.PropertyName == nameof(ExecutionViewModel.ProgressPercentage) && vm.Execution.ProgressPercentage > 0)
            {
                stopped = true;
                vm.Execution.Stop();
            }
        }

        vm.Execution.PropertyChanged += StopAtTheFirstStep;
        await action();
        vm.Execution.PropertyChanged -= StopAtTheFirstStep;
        stopped.Should().BeTrue();
    }

    private string Source => _tmp.GetFilePath("source");

    // The interface with a DAT, the 1G1R, France first, and these games in the source, under names that say nothing
    private async Task<MainViewModel> CreateAsync(string[] owned)
    {
        _tmp.CreateSubdirectory("source");
        foreach (var game in owned)
        {
            WriteRom(Source, game);
        }

        var vm = TestMainViewModel.Create(_dialogs, _tmp.GetFilePath("config.json"));
        vm.Directories.SourceDir = Source;
        vm.Directories.DatFilePath = _tmp.WriteText("console.xml", $"""
            <?xml version="1.0"?>
            <datafile>
            <header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
            {Game(Usa)}{Game(France, Usa)}{Game(Puzzle)}{Game(Disk1)}{Game(Disk2)}
            </datafile>
            """);
        await vm.Directories.DatLoadTask;
        vm.Priorities.OneGameOneRom = true;
        vm.Priorities.LanguagePriority.SetPriorityCodes(["fr"]);
        vm.Priorities.CountryPriority.SetPriorityCodes(["FR"]);
        return vm;
    }

    private static string Game(string name, string? cloneOf = null) => $"""
        <game name="{name}"{(cloneOf is null ? "" : $" cloneof=\"{cloneOf}\"")}><description>{name}</description><rom name="{name}.sfc" size="{name.Length}" crc="{CrcOf(name)}"/></game>
        """;

    private static string CrcOf(string game) => Crc32.HashToUInt32(Encoding.ASCII.GetBytes(game)).ToString("x8");

    private static string FileOf(string folder, string game) => Path.Combine(folder, CrcOf(game) + ".sfc");

    private static void WriteRom(string folder, string game) => File.WriteAllText(FileOf(folder, game), game);

    private Task OpenAsync(MainViewModel vm, params string[] games)
    {
        var path = _tmp.GetFilePath("romset.torrent");
        File.WriteAllBytes(path, TorrentTestEncoder.Encode(TorrentTestEncoder.Torrent("Roms", [.. games.Select(g => TorrentTestEncoder.File(g + ".zip", 100))])));
        _dialogs.NextPickedOpenFile = path;
        return vm.Torrent.OpenAsync();
    }

    private static PreviewItemViewModel Row(MainViewModel vm, string game) => vm.AllPreviewItems.Single(r => r.Item.DatGameName == game);

    private static IEnumerable<(string? Game, FileStatus Status)> Statuses(MainViewModel vm) =>
        vm.AllPreviewItems.Select(r => (r.Item.DatGameName, r.Status)).OrderBy(r => r.DatGameName, StringComparer.Ordinal);
}
