using System.IO.Hashing;
using System.Text;
using RomSieve.App.ViewModels;
using RomSieve.Core.Models;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.App.Tests;

/// <summary>
/// A lot of DATs in the interface: a folder of No-Intro, Redump or TOSEC DATs is read from the headers of its DATs, shown
/// in a window of its own as a list to check (with a search, OK and Cancel) bound to <c>excluded_dats</c>, opened when the
/// user browses to a new folder, its summary counting its DATs by convention; the
/// subfolders on demand; the convention of most DATs checked rules the settings steps; the output step offers a folder
/// per DAT and the mirror, the pattern its <c>{dat}</c> and a preview in the folder of a DAT; the table names the DAT
/// of each file (column, filter, search, grouped view, detail panel), the banner the completion of each DAT.
/// </summary>
public sealed class DatLotViewModelTests : IDisposable
{
    private const string GameBoy = "Nintendo - Game Boy";
    private const string GameBoyColor = "Nintendo - Game Boy Color";
    private const string Amiga = "Commodore Amiga - Games - [ADF]";

    private static readonly byte[] TetrisGb = Encoding.ASCII.GetBytes("TETRIS GB");
    private static readonly byte[] TetrisGbc = Encoding.ASCII.GetBytes("TETRIS GBC");
    private static readonly byte[] Lemmings = Encoding.ASCII.GetBytes("LEMMINGS DISK");

    private readonly TempDirectoryFixture _tmp = new();
    private readonly string _dats;

    public DatLotViewModelTests()
    {
        _dats = _tmp.CreateSubdirectory("dats");
        WriteDat("Nintendo - Game Boy (20230414).dat", GameBoy, "No-Intro", ("Tetris (World)", "Tetris (World).gb", TetrisGb));
        WriteDat("Nintendo - Game Boy Color (20230501).dat", GameBoyColor, "No-Intro", ("Tetris (World)", "Tetris (World).gbc", TetrisGbc));
        WriteDat(Path.Combine("TOSEC", "Commodore Amiga - Games - [ADF] (TOSEC-v2025).dat"), Amiga, "TOSEC",
            ("Lemmings (1991)(Psygnosis)", "Lemmings (1991)(Psygnosis).adf", Lemmings));
    }

    public void Dispose() => _tmp.Dispose();

    private static string Crc(byte[] data) => Crc32.HashToUInt32(data).ToString("x8");

    private void WriteDat(string relativePath, string name, string homepage, params (string Game, string Rom, byte[] Data)[] games) =>
        _tmp.WriteText(Path.Combine("dats", relativePath), $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description><homepage>{homepage}</homepage></header>
            {string.Concat(games.Select(g => $"""<game name="{g.Game}"><description>{g.Game}</description><rom name="{g.Rom}" size="{g.Data.Length}" crc="{Crc(g.Data)}"/></game>"""))}
            </datafile>
            """);

    private async Task<MainViewModel> CreateWithLotAsync(bool recursive = false, string config = "{}", HeadlessDialogService? dialogs = null)
    {
        var vm = TestMainViewModel.Create(dialogs ?? new HeadlessDialogService(), _tmp.WriteText("config.json", config));
        vm.Directories.DatRecursive = recursive;
        vm.Directories.DatFilePath = _dats;
        await vm.Directories.DatLoadTask;
        return vm;
    }

    // =========================================================================
    // Collection step
    // =========================================================================

    [Fact]
    public async Task FolderOfDats_ShouldBeShownAsALotToCheck()
    {
        var vm = await CreateWithLotAsync();
        var lot = vm.Directories.DatLot;

        lot.IsLot.Should().BeTrue();
        vm.Directories.IsDatFolder.Should().BeTrue();
        lot.Entries.Select(e => (e.Name, e.ConventionLabel, e.IsIncluded)).Should().Equal(
            (GameBoy, "No-Intro", true), (GameBoyColor, "No-Intro", true));
        vm.Directories.DatInfoText.Should().Be("Lot de 2 DAT (2 No-Intro), 2 cochés");
        lot.CountText.Should().Be("2 DAT cochés sur 2");
        vm.Directories.EffectiveConvention.Should().Be(NamingConvention.NoIntro);
        vm.Directories.DatHeaderName.Should().Be("dats", "a folder is named after itself");
    }

    [Fact]
    public async Task BrowsedFolder_ShouldOpenItsDatsToCheck_OnceRead_ButNotTheSameFolderAgain()
    {
        var dialogs = new HeadlessDialogService();
        var vm = TestMainViewModel.Create(dialogs, _tmp.WriteText("config.json", "{}"));
        var shownCount = 0;
        var checkedAtOpening = -1;
        dialogs.OnShowDatLot = lot =>
        {
            shownCount = lot.FilteredEntries.Count;
            checkedAtOpening = lot.IncludedCount;
            lot.Entries.Single(e => e.Name == GameBoyColor).IsIncluded = true;
            return Task.FromResult(true);
        };
        dialogs.NextPickedFolder = _dats;

        await vm.Directories.BrowseDatFolderAsync();

        dialogs.ShownDatLots.Should().ContainSingle().Which.Should().BeSameAs(vm.Directories.DatLot);
        shownCount.Should().Be(2, "the window opens once the lot is read");
        checkedAtOpening.Should().Be(0, "a new lot opens with none of its DATs checked");
        vm.Directories.ExcludedDats.Should().Equal(GameBoy);
        vm.Directories.DatLot.IncludedCount.Should().Be(1);
        vm.Directories.DatInfoTone.Should().Be("Ok");

        await vm.Directories.BrowseDatFolderAsync();
        vm.Directories.DatRecursive = true;
        await vm.Directories.DatLoadTask;
        dialogs.ShownDatLots.Should().ContainSingle("the same folder, or the subfolders read again, keep the boxes as they are");
    }

    [Fact]
    public async Task ADroppedDat_ShouldBeTakenAsIfBrowsedTo_AndAnythingElseLeftOut()
    {
        var dialogs = new HeadlessDialogService();
        var vm = TestMainViewModel.Create(dialogs, _tmp.WriteText("config.json", "{}"));
        var checkedAtOpening = -1;
        dialogs.OnShowDatLot = lot =>
        {
            checkedAtOpening = lot.IncludedCount;
            return Task.FromResult(true);
        };

        await vm.Directories.DropDatAsync(_dats);

        vm.Directories.DatFilePath.Should().Be(_dats);
        dialogs.ShownDatLots.Should().ContainSingle("a new lot opens its DATs to check, as when browsed to");
        checkedAtOpening.Should().Be(0);

        var notADat = _tmp.WriteText("notes.txt", "not a DAT");
        DirectoriesViewModel.CanBeDat(notADat).Should().BeFalse();
        await vm.Directories.DropDatAsync(notADat);
        await vm.Directories.DropDatAsync(_tmp.GetFilePath("missing.dat"));
        vm.Directories.DatFilePath.Should().Be(_dats, "a file that cannot be a DAT is left out");

        var dat = Path.Combine(_dats, "Nintendo - Game Boy (20230414).dat");
        DirectoriesViewModel.CanBeDat(_tmp.WriteText("Upper.DAT", "")).Should().BeTrue("the extension is read whatever its case");
        await vm.Directories.DropDatAsync(dat);
        await vm.Directories.DatLoadTask;
        vm.Directories.DatFilePath.Should().Be(dat);
        vm.Directories.DatLot.IsLot.Should().BeFalse();
        dialogs.ShownDatLots.Should().ContainSingle("a single DAT has no DATs to check");
    }

    [Fact]
    public async Task TheSummaryOfALot_ShouldNameItsCheckedDats_OnlyWhenAFewOfThemAre()
    {
        WriteDat(Path.Combine("More", "Sega - Mega Drive (20230601).dat"), "Sega - Mega Drive", "No-Intro", ("Sonic (World)", "Sonic (World).md", TetrisGb));
        WriteDat(Path.Combine("More", "Sega - Master System (20230601).dat"), "Sega - Master System", "No-Intro", ("Alex Kidd (World)", "Alex Kidd (World).sms", TetrisGbc));
        var vm = await CreateWithLotAsync(recursive: true);
        var entries = vm.Directories.DatLot.Entries;
        entries.Should().HaveCount(5);

        vm.Directories.DatInfoText.Should().EndWith("5 cochés", "every DAT is checked: the count says it all");

        entries[0].IsIncluded = false;
        vm.Directories.DatInfoText.Should().EndWith("4 cochés", $"beyond {DatLotViewModel.MaxNamedDats} DATs, the names would not fit");

        entries[1].IsIncluded = false;
        vm.Directories.DatInfoText.Should().EndWith($"3 cochés : {string.Join(", ", entries.Skip(2).Select(e => e.Name))}");

        foreach (var entry in entries)
        {
            entry.IsIncluded = false;
        }

        vm.Directories.DatInfoText.Should().EndWith("0 cochés");

        entries[3].IsIncluded = true;
        vm.UiLocale = "en";
        vm.Directories.DatInfoText.Should().EndWith($"1 checked: {entries[3].Name}");
    }

    [Fact]
    public async Task BrowsedFolder_Cancelled_ShouldLeaveItsDatsUnchecked_AndTheChooserKeepTheBoxes()
    {
        var dialogs = new HeadlessDialogService { NextPickedFolder = _dats };
        var vm = TestMainViewModel.Create(dialogs, _tmp.WriteText("config.json", "{}"));
        dialogs.OnShowDatLot = lot =>
        {
            lot.Entries[0].IsIncluded = true;
            return Task.FromResult(false);
        };

        await vm.Directories.BrowseDatFolderAsync();

        vm.Directories.DatLot.IncludedCount.Should().Be(0, "Cancel puts back the boxes of the opening: none checked");
        vm.Directories.ExcludedDats.Should().Equal(GameBoy, GameBoyColor);
        vm.Directories.DatInfoTone.Should().Be("Error", "a lot without a DAT checked cannot be sorted");

        // Opened again by its button, the lot keeps the boxes the user chose
        vm.Directories.DatLot.Entries[1].IsIncluded = true;
        var checkedAtOpening = -1;
        dialogs.OnShowDatLot = lot =>
        {
            checkedAtOpening = lot.IncludedCount;
            return Task.FromResult(true);
        };
        await vm.Directories.ChooseLotDatsAsync();
        checkedAtOpening.Should().Be(1);
    }

    [Fact]
    public async Task LotOfAConfiguration_ShouldNotOpenItsDats_AndADatFileHasNoneToChoose()
    {
        var dialogs = new HeadlessDialogService();
        var vm = await CreateWithLotAsync(dialogs: dialogs);

        dialogs.ShownDatLots.Should().BeEmpty("a lot of the configuration with DATs checked can be sorted as it is");

        vm.Directories.DatFilePath = Path.Combine(_dats, "Nintendo - Game Boy (20230414).dat");
        await vm.Directories.DatLoadTask;
        await vm.Directories.ChooseLotDatsAsync();
        dialogs.ShownDatLots.Should().BeEmpty();
    }

    [Fact]
    public async Task LotOfAConfigurationWithoutADatChecked_ShouldOpenItsDatsOnceRead()
    {
        var dialogs = new HeadlessDialogService();
        var checkedAtOpening = -1;
        dialogs.OnShowDatLot = lot =>
        {
            checkedAtOpening = lot.IncludedCount;
            lot.Entries.Single(e => e.Name == GameBoy).IsIncluded = true;
            return Task.FromResult(true);
        };

        var vm = await CreateWithLotAsync(
            config: $$"""{"excluded_dats": ["{{GameBoy}}", "{{GameBoyColor}}"]}""",
            dialogs: dialogs);

        dialogs.ShownDatLots.Should().ContainSingle("a lot without a DAT checked cannot be sorted: its DATs open to be chosen");
        checkedAtOpening.Should().Be(0, "the boxes of the configuration are kept");
        vm.Directories.ExcludedDats.Should().Equal(GameBoyColor);
        vm.Directories.DatInfoTone.Should().Be("Ok");

        // Read again, the lot has a DAT checked: nothing opens
        vm.Directories.DatRecursive = true;
        await vm.Directories.DatLoadTask;
        dialogs.ShownDatLots.Should().ContainSingle();
    }

    [Fact]
    public async Task ChosenDats_ShouldBeKeptByOk_AndPutBackByCancel()
    {
        var dialogs = new HeadlessDialogService();
        var vm = await CreateWithLotAsync(config: """{"excluded_dats": ["Somewhere else"]}""", dialogs: dialogs);
        var lot = vm.Directories.DatLot;
        lot.SearchText = "color";
        lot.Shown = DatLotShown.Unchecked;
        dialogs.OnShowDatLot = shown =>
        {
            shown.SearchText.Should().BeEmpty("the window opens on every DAT");
            shown.Shown.Should().Be(DatLotShown.All);
            shown.SearchText = "color";
            shown.ExcludeShownCommand.Execute(null);
            return Task.FromResult(false);
        };

        await vm.Directories.ChooseLotDatsAsync();

        vm.Directories.ExcludedDats.Should().Equal("Somewhere else");
        lot.Entries.Should().OnlyContain(e => e.IsIncluded);
        vm.Directories.DatInfoText.Should().Be("Lot de 2 DAT (2 No-Intro), 2 cochés");

        dialogs.OnShowDatLot = shown =>
        {
            shown.Entries.Single(e => e.Name == GameBoy).IsIncluded = false;
            return Task.FromResult(true);
        };
        await vm.Directories.ChooseLotDatsAsync();

        vm.Directories.ExcludedDats.Should().Equal(GameBoy);
        vm.Directories.DatInfoText.Should().Be($"Lot de 2 DAT (2 No-Intro), 1 cochés : {GameBoyColor}", "a few checked DATs are named");
    }

    [Fact]
    public async Task Shown_ShouldListTheDatsCheckedOrUnchecked_AndKeepAChangedLineUntilTheNextChoice()
    {
        var vm = await CreateWithLotAsync(recursive: true);
        var lot = vm.Directories.DatLot;
        lot.Entries.Single(e => e.Name == GameBoyColor).IsIncluded = false;

        lot.Shown = DatLotShown.Checked;
        lot.FilteredEntries.Select(e => e.Name).Should().Equal(GameBoy, Amiga);
        (lot.CheckShownLabel, lot.UncheckShownLabel).Should().Be(("Cocher les affichés", "Décocher les affichés"));
        lot.SearchText = "amiga";
        lot.FilteredEntries.Select(e => e.Name).Should().Equal(Amiga);

        lot.SearchText = string.Empty;
        lot.Entries.Single(e => e.Name == GameBoy).IsIncluded = false;
        lot.FilteredEntries.Select(e => e.Name).Should().Equal([GameBoy, Amiga], "an unchecked line stays, to be checked again");

        lot.Shown = DatLotShown.Unchecked;
        lot.FilteredEntries.Select(e => e.Name).Should().Equal(GameBoy, GameBoyColor);
        lot.IncludeShownCommand.Execute(null);
        vm.Directories.ExcludedDats.Should().BeEmpty();
        lot.FilteredEntries.Should().HaveCount(2, "the lines checked stay until the next choice");

        lot.Shown = DatLotShown.All;
        lot.FilteredEntries.Should().HaveCount(3);
        lot.CheckShownLabel.Should().Be("Tout cocher");
        lot.ShownOptions.Select(o => o.Label).Should().Equal("Tous les DAT", "DAT cochés", "DAT décochés");
    }

    [Fact]
    public async Task CheckButtons_ShouldNameEveryDat_UnlessASearchHidesSome()
    {
        var vm = await CreateWithLotAsync();
        var lot = vm.Directories.DatLot;

        (lot.CheckShownLabel, lot.UncheckShownLabel).Should().Be(("Tout cocher", "Tout décocher"));
        lot.SearchText = "color";
        (lot.CheckShownLabel, lot.UncheckShownLabel).Should().Be(("Cocher les affichés", "Décocher les affichés"));
        lot.SearchText = "  ";
        lot.CheckShownLabel.Should().Be("Tout cocher", "blanks search nothing");
    }

    [Fact]
    public async Task Subfolders_ShouldAddTheirDatsToTheLot()
    {
        var vm = await CreateWithLotAsync();

        vm.Directories.DatRecursive = true;
        await vm.Directories.DatLoadTask;

        vm.Directories.DatLot.Entries.Select(e => e.Name).Should().Equal(GameBoy, GameBoyColor, Amiga);
        vm.Directories.DatLot.Entries[2].RelativePath.Should().Be("TOSEC/Commodore Amiga - Games - [ADF] (TOSEC-v2025).dat");
        vm.Directories.DatLot.Entries.Select(e => e.Folder).Should().Equal("", "", "TOSEC");
        vm.Directories.DatLot.Entries.Select(e => e.FolderLabel).Should().Equal(
            ["", "", "TOSEC/"], "a folder named after a convention must not read as the convention shown twice");
        vm.Directories.DatInfoText.Should().Be("Lot de 3 DAT (2 No-Intro, 1 TOSEC), 3 cochés");
        vm.BuildConfigUnchecked().DatRecursive.Should().BeTrue();
    }

    [Fact]
    public async Task UncheckedDat_ShouldBeLeftOutOfTheSort_AndSaved()
    {
        var vm = await CreateWithLotAsync(recursive: true);

        vm.Directories.DatLot.Entries.Single(e => e.Name == GameBoyColor).IsIncluded = false;

        vm.Directories.ExcludedDats.Should().Equal(GameBoyColor);
        vm.BuildConfigUnchecked().ExcludedDats.Should().Equal(GameBoyColor);
        vm.Directories.DatInfoText.Should().EndWith($"2 cochés : {GameBoy}, {Amiga}", "a few checked DATs are named, in the order of the lot");
        await vm.SaveConfigurationAsync();

        var reloaded = TestMainViewModel.Create(new HeadlessDialogService(), _tmp.GetFilePath("config.json"));
        await reloaded.Directories.DatLoadTask;
        reloaded.Directories.DatLot.Entries.Select(e => (e.Name, e.IsIncluded)).Should().Equal(
            (GameBoy, true), (GameBoyColor, false), (Amiga, true));
    }

    [Fact]
    public async Task Search_ShouldOnlyShowTheDatsItNames_AndUncheckThemAlone()
    {
        var vm = await CreateWithLotAsync(recursive: true);
        var lot = vm.Directories.DatLot;

        lot.SearchText = "color";
        lot.FilteredEntries.Select(e => e.Name).Should().Equal(GameBoyColor);
        lot.SearchText = "tosec";
        lot.FilteredEntries.Should().ContainSingle("the path and the convention are searched too").Which.Name.Should().Be(Amiga);

        lot.SearchText = "nintendo";
        lot.ExcludeShownCommand.Execute(null);
        vm.Directories.ExcludedDats.Should().Equal(GameBoy, GameBoyColor);
        vm.Directories.EffectiveConvention.Should().Be(NamingConvention.Tosec, "the convention of the DATs checked");

        lot.IncludeShownCommand.Execute(null);
        vm.Directories.ExcludedDats.Should().BeEmpty();

        lot.SearchText = "game nintendo";
        lot.FilteredEntries.Should().HaveCount(2, "every term, in any order");
        lot.SearchText = "nintendo boy -color";
        lot.FilteredEntries.Select(e => e.Name).Should().Equal(GameBoy);
        lot.SearchText = "amiga adf tosec 2025";
        lot.FilteredEntries.Select(e => e.Name).Should().Equal(Amiga);
    }

    [Fact]
    public async Task MixedLot_ShouldKeepTheTosecVariables_WhenATosecDatIsChecked()
    {
        var vm = await CreateWithLotAsync(recursive: true);

        vm.Directories.EffectiveConvention.Should().Be(NamingConvention.NoIntro, "most of the DATs are No-Intro DATs");
        vm.Directories.AreTosecVariablesApplicable.Should().BeTrue("the Amiga DAT is a TOSEC DAT");
        vm.Directories.PatternVariables.Single(v => v.Tag == "{publisher}").IsApplicable.Should().BeTrue();

        vm.Directories.DatLot.Entries.Single(e => e.Name == Amiga).IsIncluded = false;
        vm.Directories.AreTosecVariablesApplicable.Should().BeFalse();
    }

    [Fact]
    public async Task FiltersPage_ShouldShowTheConventionOfTheLot_AndTheOtherOneOnDemand()
    {
        var vm = await CreateWithLotAsync(recursive: true);

        vm.Filters.IsNoIntroShown.Should().BeTrue("most of the DATs checked are No-Intro DATs");
        vm.Filters.IsTosecShown = true;
        vm.Filters.IsTosecShown.Should().BeTrue("the TOSEC options of the Amiga DAT stay at hand");

        foreach (var entry in vm.Directories.DatLot.Entries.Where(e => e.Name != Amiga))
        {
            entry.IsIncluded = false;
        }

        vm.Directories.EffectiveConvention.Should().Be(NamingConvention.Tosec);
        vm.Filters.IsTosecShown.Should().BeTrue();
    }

    [Fact]
    public async Task DatFile_ShouldBeNoLot_AndGreyOutTheFolderOptions()
    {
        var vm = await CreateWithLotAsync();

        vm.Directories.DatFilePath = Path.Combine(_dats, "Nintendo - Game Boy (20230414).dat");
        await vm.Directories.DatLoadTask;

        vm.Directories.DatLot.IsLot.Should().BeFalse();
        vm.Directories.IsDatFolder.Should().BeFalse();
        vm.Directories.IsDatFolderMirrorEnabled.Should().BeFalse();
        vm.Directories.DatHeaderName.Should().Be(GameBoy);
        vm.Directories.PatternVariables.Single(v => v.Tag == "{dat}").IsApplicable.Should().BeTrue();

        vm.Directories.DatFilePath = string.Empty;
        vm.Directories.PatternVariables.Single(v => v.Tag == "{dat}").IsApplicable.Should().BeFalse();
    }

    // A ZIP archive of the DATs of the folder, with their folders
    private string ZipDats(string name, params string[] relativePaths)
    {
        var path = _tmp.GetFilePath(name);
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var relativePath in relativePaths)
        {
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, Path.Combine(_dats, relativePath), relativePath.Replace('\\', '/'));
        }

        return path;
    }

    [Fact]
    public async Task BrowsedArchiveOfSeveralDats_ShouldBeALotToCheck_WithTheFolderOptions_ButNotTheSubfolders()
    {
        var zip = ZipDats(
            "Pack (2026-11-08).zip",
            "Nintendo - Game Boy (20230414).dat",
            Path.Combine("TOSEC", "Commodore Amiga - Games - [ADF] (TOSEC-v2025).dat"));
        var dialogs = new HeadlessDialogService { NextPickedOpenFile = zip };
        var vm = TestMainViewModel.Create(dialogs, _tmp.WriteText("config.json", "{}"));
        dialogs.OnShowDatLot = _ => Task.FromResult(true);

        await vm.Directories.BrowseDatAsync();

        dialogs.ShownDatLots.Should().ContainSingle("a new archive of several DATs opens its DATs to check, as a folder does");
        var lot = vm.Directories.DatLot;
        lot.IsLot.Should().BeTrue();
        lot.IncludedCount.Should().Be(0, "a new lot opens with none of its DATs checked, an archive as a folder");
        lot.Entries.Select(e => (e.Name, e.RelativePath)).Should().Equal(
            (GameBoy, "Nintendo - Game Boy (20230414).dat"), (Amiga, "TOSEC/Commodore Amiga - Games - [ADF] (TOSEC-v2025).dat"));
        vm.Directories.DatHeaderName.Should().Be("Pack (2026-11-08)", "an archive is named after itself, without its extension");
        vm.Directories.HoldsSeveralDats.Should().BeTrue();
        vm.Directories.IsDatFolderMirrorEnabled.Should().BeTrue();
        vm.Directories.IsDatFolder.Should().BeFalse("every DAT of an archive is read: it has no subfolders option");
    }

    [Fact]
    public async Task ArchiveOfASingleDat_ShouldBeThatDat_WithoutLot()
    {
        var zip = ZipDats("gb.zip", "Nintendo - Game Boy (20230414).dat");
        var dialogs = new HeadlessDialogService { NextPickedOpenFile = zip };
        var vm = TestMainViewModel.Create(dialogs, _tmp.WriteText("config.json", "{}"));

        await vm.Directories.BrowseDatAsync();

        dialogs.ShownDatLots.Should().BeEmpty();
        vm.Directories.DatLot.IsLot.Should().BeFalse();
        vm.Directories.HoldsSeveralDats.Should().BeFalse();
        vm.Directories.IsDatFolderMirrorEnabled.Should().BeFalse();
        vm.Directories.DatHeaderName.Should().Be(GameBoy);
        vm.Directories.DatInfoTone.Should().Be("Ok");
        vm.Directories.EffectiveConvention.Should().Be(NamingConvention.NoIntro);
    }

    [Fact]
    public async Task RefusedFolder_ShouldSayWhy_WithoutALot()
    {
        WriteDat("copy.dat", GameBoy, "No-Intro", ("Tetris (World)", "Tetris (World).gb", TetrisGb));

        var vm = await CreateWithLotAsync();

        vm.Directories.DatLot.IsLot.Should().BeFalse();
        vm.Directories.DatInfoTone.Should().Be("Error");
        vm.Directories.DatInfoText.Should().Contain(GameBoy).And.Contain("copy.dat");
    }

    [Fact]
    public async Task Mirror_ShouldOnlyBeOfferedWithAFolderPerDat()
    {
        var vm = await CreateWithLotAsync();

        vm.Directories.IsDatFolderMirrorEnabled.Should().BeTrue();
        vm.Directories.FolderPerDat = false;
        vm.Directories.IsDatFolderMirrorEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task FolderOptions_ShouldBeGreyedOutWithAFrontend_TheirTooltipSayingWhy()
    {
        var vm = await CreateWithLotAsync();
        var directories = vm.Directories;
        var datFolder = directories.PatchedPatternVariables.Single(v => v.Tag == "{dat_folder}");

        directories.Frontend = FrontendTarget.Batocera;

        directories.IsFolderPerDatEnabled.Should().BeFalse();
        directories.IsDatFolderMirrorEnabled.Should().BeFalse();
        directories.FolderPerDatTooltip.Should().StartWith("Sans effet avec un frontend");
        directories.DatFolderMirrorTooltip.Should().Be(directories.FolderPerDatTooltip);
        datFolder.IsApplicable.Should().BeTrue();

        directories.FolderPerDat = false;
        datFolder.IsApplicable.Should().BeTrue("with a frontend, {dat_folder} is the folder of the platform");

        directories.Frontend = FrontendTarget.None;
        directories.IsFolderPerDatEnabled.Should().BeTrue();
        directories.FolderPerDatTooltip.Should().StartWith("Avec un dossier ou une archive de DAT");
        datFolder.IsApplicable.Should().BeFalse();
    }

    [Fact]
    public async Task LotWindow_ShouldShowTheFolderOfEachDat_WithAFrontend()
    {
        WriteDat("Homebrew - Things.dat", "Homebrew - Things", "Homebrew", ("Alpha (World)", "Alpha (World).gb", Lemmings));
        WriteDat("Nintendo - Nintendo DS (20230101).dat", "Nintendo - Nintendo DS", "No-Intro", ("Tetris DS (USA)", "Tetris DS (USA).nds", TetrisGbc));
        var vm = await CreateWithLotAsync(recursive: true);
        var lot = vm.Directories.DatLot;
        DatLotEntryViewModel Entry(string name) => lot.Entries.Single(e => e.Name == name);

        lot.Entries.Should().OnlyContain(e => e.DestinationText.Length == 0, "without a frontend, the folder of a DAT is its name");

        vm.Directories.Frontend = FrontendTarget.Batocera;
        Entry(GameBoy).DestinationText.Should().Be("→ gb");
        Entry(GameBoy).IsDestinationFallback.Should().BeFalse();
        Entry(GameBoy).DestinationTooltip.Should().Be("Dossier de la plateforme de ce DAT pour Batocera.");
        Entry(Amiga).DestinationText.Should().Be("→ amiga500, amiga1200 (AGA)");
        Entry("Homebrew - Things").DestinationText.Should().Be("→ Homebrew - Things");
        Entry("Homebrew - Things").IsDestinationFallback.Should().BeTrue();
        Entry("Homebrew - Things").DestinationTooltip.Should().StartWith("La table des frontends ne connaît pas ce DAT");

        vm.Directories.Frontend = FrontendTarget.MiSTer;
        Entry(GameBoy).DestinationText.Should().Be("→ GAMEBOY");
        Entry(Amiga).DestinationText.Should().Be("→ Amiga500");
        Entry("Nintendo - Nintendo DS").IsDestinationFallback.Should().BeTrue();
        Entry("Nintendo - Nintendo DS").DestinationTooltip.Should().StartWith("MiSTer n'a pas de dossier pour la plateforme de ce DAT");

        vm.Directories.Frontend = FrontendTarget.None;
        lot.Entries.Should().OnlyContain(e => e.DestinationText.Length == 0 && !e.IsDestinationFallback);
    }

    [Fact]
    public async Task FrontendOfTheConfiguration_ShouldBeShownInTheLotWindow()
    {
        var vm = await CreateWithLotAsync(config: """{ "frontend": "mister" }""");

        vm.Directories.Frontend.Should().Be(FrontendTarget.MiSTer);
        vm.Directories.DatLot.Entries.Single(e => e.Name == GameBoyColor).DestinationText.Should().Be("→ GBC");
    }

    [Fact]
    public async Task PatternPreview_ShouldPutTheExamplesInTheFolderOfADatOfTheLot()
    {
        var vm = await CreateWithLotAsync(recursive: true);
        vm.Directories.Pattern = "{title}";
        vm.Directories.Preview.Refresh();

        vm.Directories.Preview.Examples.Should().NotBeEmpty();
        vm.Directories.Preview.Examples.Should().OnlyContain(e => e.TargetPath.Contains($"{GameBoy}{Path.DirectorySeparatorChar}", StringComparison.Ordinal),
            "the examples follow the convention of the lot, that of its first No-Intro DAT checked");

        vm.Directories.FolderPerDat = false;
        vm.Directories.Pattern = "{dat}";
        vm.Directories.Preview.Refresh();
        vm.Directories.Preview.Examples.Should().OnlyContain(e => e.TargetPath.Contains(GameBoy, StringComparison.Ordinal));
    }

    // =========================================================================
    // Results
    // =========================================================================

    private async Task<MainViewModel> SimulateLotAsync()
    {
        var vm = await CreateWithLotAsync(recursive: true);
        var source = _tmp.CreateSubdirectory("src");
        File.WriteAllBytes(Path.Combine(source, "tetris.gb"), TetrisGb);
        File.WriteAllBytes(Path.Combine(source, "tetris.gbc"), TetrisGbc);
        File.WriteAllBytes(Path.Combine(source, "lemmings.adf"), Lemmings);
        File.WriteAllText(Path.Combine(source, "junk.bin"), "junk");
        vm.Directories.SourceDir = source;
        vm.Directories.DestinationDir = _tmp.GetFilePath("dst");
        await vm.Execution.SimulateAsync();
        return vm;
    }

    private static PreviewItemViewModel Row(MainViewModel vm, string name) => vm.AllPreviewItems.Single(r => r.SourceName == name);

    [Fact]
    public async Task Table_ShouldNameTheDatOfEachFile_InItsColumnAndItsDetail()
    {
        var vm = await SimulateLotAsync();

        Row(vm, "tetris.gb")[PreviewTableViewModel.DatColumnIndex].Should().Be(GameBoy);
        Row(vm, "lemmings.adf").DatDisplay.Should().Be(Amiga);
        Row(vm, "junk.bin").DatDisplay.Should().BeEmpty();
        Row(vm, "tetris.gbc").DetailDatText.Should().Be(GameBoyColor);
        vm.PreviewTable.Columns[PreviewTableViewModel.DatColumnIndex].IsVisible.Should().BeFalse("hidden by default");
        vm.PreviewTable.PreviewColumnHeaders[PreviewTableViewModel.DatColumnIndex].Should().Be("DAT");
    }

    [Fact]
    public async Task Table_ShouldFilterAndSearchTheFilesOfADat()
    {
        var vm = await SimulateLotAsync();
        var table = vm.PreviewTable;

        table.HasDatFilter.Should().BeTrue();
        table.DatFilterOptions.Select(o => o.Label).Should().Equal("Tous les DAT", Amiga, GameBoy, GameBoyColor);
        table.SelectedDatFilter = table.DatFilterOptions.Single(o => o.Name == Amiga);
        vm.FilteredPreviewItems.Select(r => r.SourceName).Should().Equal("lemmings.adf");

        table.SelectedDatFilter = table.DatFilterOptions[0];
        vm.PreviewSearchText = "color";
        vm.FilteredPreviewItems.Should().ContainSingle("the name of its DAT holds the search").Which.SourceName.Should().Be("tetris.gbc");
    }

    [Fact]
    public async Task GroupedView_ShouldOrderTheGamesByDat()
    {
        var vm = await SimulateLotAsync();

        vm.PreviewTable.IsGroupedByGame = true;

        vm.PreviewTable.DisplayedRows.OfType<PreviewItemViewModel>().Select(r => r.DatDisplay)
            .Should().Equal(Amiga, GameBoy, GameBoyColor, string.Empty);
    }

    [Fact]
    public async Task Banner_ShouldDetailTheCompletionOfEachDat()
    {
        var vm = await SimulateLotAsync();

        vm.StatsBanner.DatStatsTooltip.Should().Contain($"{GameBoy} : 100.0 % (1/1), 1 jeux trouvés")
            .And.Contain(Amiga).And.Contain(GameBoyColor);
    }

    [Fact]
    public async Task SingleDat_ShouldNameItselfInTheDatColumn_WithoutOfferingAFilterByDat()
    {
        var vm = TestMainViewModel.Create(new HeadlessDialogService(), _tmp.WriteText("config.json", "{}"));
        var source = _tmp.CreateSubdirectory("src_single");
        File.WriteAllBytes(Path.Combine(source, "tetris.gb"), TetrisGb);
        vm.Directories.DatFilePath = Path.Combine(_dats, "Nintendo - Game Boy (20230414).dat");
        await vm.Directories.DatLoadTask;
        vm.Directories.SourceDir = source;
        vm.Directories.DestinationDir = _tmp.GetFilePath("dst_single");

        await vm.Execution.SimulateAsync();

        vm.PreviewTable.HasDatFilter.Should().BeFalse();
        Row(vm, "tetris.gb").DatDisplay.Should().Be(GameBoy);
        Row(vm, "tetris.gb").DetailDatText.Should().Be(GameBoy);
        vm.StatsBanner.DatStatsTooltip.Should().Be(vm.Localization.Tr("panel4.tooltip_dat_stats"));
    }
}
