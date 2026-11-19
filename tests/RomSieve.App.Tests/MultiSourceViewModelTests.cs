using RomSieve.App.ViewModels;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.App.Tests;

/// <summary>
/// Several sources in the interface: the list of the Collection step (shown from the configuration, the selected line
/// moved, removed, given another folder; sources added several at once; lines marked when the sort would refuse them),
/// the state lines of the navigation, a simulation and its checks, the differential simulation with the same sources in
/// another order, and the examples of the pattern preview.
/// </summary>
public sealed class MultiSourceViewModelTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly HeadlessDialogService _dialogs = new();
    private readonly string _a;
    private readonly string _b;
    private readonly string _c;

    public MultiSourceViewModelTests()
    {
        _a = _temp.CreateSubdirectory("a");
        _b = _temp.CreateSubdirectory("b");
        _c = _temp.CreateSubdirectory("c");
        _temp.WriteText(Path.Combine("a", "Game A (1990)(Ocean).adf"), "AAAA");
        _temp.WriteText(Path.Combine("b", "Game B (1991)(Ocean).adf"), "BBBBBB");
        _temp.WriteText(Path.Combine("c", "Game C (1992)(Ocean).adf"), "CCCCCCCC");
    }

    public void Dispose() => _temp.Dispose();

    private MainViewModel Create(string json = "{}") =>
        TestMainViewModel.Create(_dialogs, _temp.WriteText(Path.Combine("config", "config.json"), json));

    private MainViewModel CreateWithThreeSources()
    {
        var vm = Create();
        vm.Directories.SourceDir = _a;
        vm.Directories.ExtraSourceDirs = [_b, _c];
        vm.Directories.DestinationDir = _temp.GetFilePath("dst");
        return vm;
    }

    private static void Select(MainViewModel vm, int index) => vm.Directories.SelectedSourceRow = vm.Directories.SourceRows[index];

    // =========================================================================
    // The list of the Collection step
    // =========================================================================

    [Fact]
    public void OneSource_ShouldShowNoList()
    {
        var vm = Create();
        vm.Directories.SourceDir = _a;

        vm.Directories.HasSeveralSources.Should().BeFalse();
        vm.Directories.SourceRows.Should().BeEmpty();
        vm.Directories.Sources.Should().Equal(_a);
    }

    [Fact]
    public void TheSourcesOfTheConfiguration_ShouldBeListedWithTheirRank()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["source_dir"] = _a,
            ["extra_source_dirs"] = new[] { _b, _c }
        });
        var vm = Create(json);

        vm.Directories.HasSeveralSources.Should().BeTrue();
        vm.Directories.SourceRows.Select(r => (r.Rank, r.Path, r.HasProblem)).Should().Equal(("1", _a, false), ("2", _b, false), ("3", _c, false));
        vm.Directories.SelectedSourceRow!.Path.Should().Be(_a, "a line is always selected, the one the field shows");
        vm.Directories.SourceField.Should().Be(_a);
        vm.Directories.MoveSelectedSourceUpCommand.CanExecute(null).Should().BeFalse("the first line cannot go up");
        vm.Directories.RemoveSelectedSourceCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public void TheSourceOfTheField_ShouldBeTheSelectedLine_WhichBrowseChanges()
    {
        var vm = CreateWithThreeSources();
        var changes = 0;
        vm.Directories.SourceDirChangedByUser += (_, _) => changes++;
        var d = _temp.CreateSubdirectory("d");

        Select(vm, 1);
        vm.Directories.SourceField.Should().Be(_b);

        // Typing: an emptied line stays in the list, then takes the folder typed
        vm.Directories.SourceField = string.Empty;
        vm.Directories.HasSeveralSources.Should().BeTrue();
        vm.Directories.SourceRows[1].HasProblem.Should().BeTrue();
        vm.Directories.SourceField = d;
        vm.Directories.Sources.Should().Equal(_a, d, _c);
        vm.Directories.SelectedSourceRow!.Path.Should().Be(d, "the line stays selected");
        changes.Should().Be(2);

        // The first line is the first source
        Select(vm, 0);
        vm.Directories.SourceField = _b;
        vm.Directories.SourceDir.Should().Be(_b);
        vm.Directories.Sources.Should().Equal(_b, d, _c);
    }

    [Fact]
    public void ALineEditedInPlace_ShouldTakeThePathTyped_OrKeepItsOwn()
    {
        var vm = CreateWithThreeSources();
        var changes = 0;
        vm.Directories.SourceDirChangedByUser += (_, _) => changes++;
        var started = new List<SourceRowViewModel>();
        vm.Directories.SourceEditStarted += (_, row) => started.Add(row);
        var d = _temp.CreateSubdirectory("d");

        Select(vm, 1);
        vm.Directories.BeginEditSelectedSourceCommand.Execute(null);
        var row = vm.Directories.SelectedSourceRow!;
        row.IsEditing.Should().BeTrue();
        row.EditText.Should().Be(_b);
        started.Should().Equal(row);

        // Started again, the edit keeps what was typed
        row.EditText = "typed";
        vm.Directories.BeginEditSelectedSourceCommand.Execute(null);
        row.EditText.Should().Be("typed");
        started.Should().HaveCount(1);

        vm.Directories.CancelSourceEdit(row);
        row.IsEditing.Should().BeFalse();
        vm.Directories.Sources.Should().Equal(_a, _b, _c);

        // An empty path changes nothing; a path copied with its quotes and spaces is the folder
        vm.Directories.BeginEditSelectedSourceCommand.Execute(null);
        vm.Directories.SelectedSourceRow!.EditText = "  ";
        vm.Directories.CommitSourceEdit(vm.Directories.SelectedSourceRow);
        vm.Directories.Sources.Should().Equal(_a, _b, _c);
        changes.Should().Be(0);

        vm.Directories.BeginEditSelectedSourceCommand.Execute(null);
        row = vm.Directories.SelectedSourceRow!;
        row.EditText = $" \"{d}\" ";
        vm.Directories.CommitSourceEdit(row);
        vm.Directories.Sources.Should().Equal(_a, d, _c);
        vm.Directories.SelectedSourceRow!.Path.Should().Be(d);
        changes.Should().Be(1);

        // A line committed twice (Enter, then the focus gone) changes the sources once
        vm.Directories.CommitSourceEdit(row);
        changes.Should().Be(1);
    }

    [Fact]
    public void AnEditInPlace_ShouldEnd_WhenAnotherLineIsSelected_OrTheFocusLeavesTheList()
    {
        var vm = CreateWithThreeSources();

        Select(vm, 1);
        vm.Directories.BeginEditSelectedSourceCommand.Execute(null);
        var row = vm.Directories.SelectedSourceRow!;
        Select(vm, 2);
        row.IsEditing.Should().BeFalse("another line selected ends the edit");
        vm.Directories.Sources.Should().Equal(_a, _b, _c);

        vm.Directories.BeginEditSelectedSourceCommand.Execute(null);
        row = vm.Directories.SelectedSourceRow!;
        vm.Directories.CommitPendingSourceEdit();
        row.IsEditing.Should().BeFalse("the focus gone from the list ends the edit");
        vm.Directories.SourceRows.Should().OnlyContain(r => !r.IsEditing);

        vm.Directories.CommitPendingSourceEdit();
        vm.Directories.Sources.Should().Equal([_a, _b, _c], "without an edit, nothing changes");
    }

    [Fact]
    public void PastedText_ShouldAddItsPaths_OnePerLine()
    {
        var vm = CreateWithThreeSources();
        var d = _temp.CreateSubdirectory("d");
        var e = _temp.CreateSubdirectory("e");

        DirectoriesViewModel.PathsFromText($"\"{d}\"\r\n\r\n  {e}  \nnot a path\n{_a}").Should().Equal(d, e, _a);
        DirectoriesViewModel.PathsFromText(null).Should().BeEmpty();

        vm.Directories.AddSources(DirectoriesViewModel.PathsFromText($"{d}\n{_a}\n{e}"));
        vm.Directories.Sources.Should().Equal([_a, _b, _c, d, e], "a source already given is left out");
    }

    [Fact]
    public async Task BrowseAndTheCrossOfTheField_ShouldActOnTheSelectedLine()
    {
        var vm = CreateWithThreeSources();
        var d = _temp.CreateSubdirectory("d");

        Select(vm, 2);
        _dialogs.NextPickedFolder = d;
        await vm.Directories.BrowseSourceCommand.ExecuteAsync(null);
        vm.Directories.Sources.Should().Equal(_a, _b, d);
        vm.Directories.SourceField.Should().Be(d);

        Select(vm, 1);
        vm.Directories.ClearSourceCommand.Execute(null);
        vm.Directories.Sources.Should().Equal(_a, d);
        vm.Directories.SourceField.Should().Be(d, "the next line is selected");

        vm.Directories.ClearSourceCommand.Execute(null);
        vm.Directories.HasSeveralSources.Should().BeFalse();
        vm.Directories.SourceField.Should().Be(_a, "one source left is the source of the field");
    }

    [Fact]
    public async Task BrowsingSeveralFolders_ForASortOfOneSource_ShouldMakeThemTheSources()
    {
        var vm = Create();
        var changes = 0;
        vm.Directories.SourceDirChangedByUser += (_, _) => changes++;
        vm.Directories.SourceDir = _temp.CreateSubdirectory("old");
        changes = 0;

        _dialogs.NextPickedFolders = [_a, _b, _a + Path.DirectorySeparatorChar, _c];
        await vm.Directories.BrowseSourceCommand.ExecuteAsync(null);

        vm.Directories.Sources.Should().Equal([_a, _b, _c], "the folders chosen replace the source, the repeated one left out");
        vm.Directories.SourceField.Should().Be(_a, "the first folder chosen is selected");
        changes.Should().Be(1);
    }

    [Fact]
    public async Task BrowsingSeveralFolders_ForALineOfTheList_ShouldPutThemAtItsRank_WithoutTheSourcesAlreadyGiven()
    {
        var vm = CreateWithThreeSources();
        var d = _temp.CreateSubdirectory("d");
        var e = _temp.CreateSubdirectory("e");

        Select(vm, 1);
        _dialogs.NextPickedFolders = [d, _c, e];
        await vm.Directories.BrowseSourceCommand.ExecuteAsync(null);

        vm.Directories.Sources.Should().Equal(_a, d, e, _c);
        vm.Directories.SelectedSourceRow!.Path.Should().Be(d);

        // Folders that are all sources already change nothing
        _dialogs.NextPickedFolders = [_a, _c];
        await vm.Directories.BrowseSourceCommand.ExecuteAsync(null);
        vm.Directories.Sources.Should().Equal(_a, d, e, _c);
    }

    [Fact]
    public void MovingTheSelectedSource_ShouldChangeTheOrder_KeepItSelected_AndNotChangeTheSources()
    {
        var vm = CreateWithThreeSources();
        var changes = 0;
        vm.Directories.SourceDirChangedByUser += (_, _) => changes++;

        Select(vm, 1);
        vm.Directories.MoveSelectedSourceUpCommand.Execute(null);
        vm.Directories.Sources.Should().Equal(_b, _a, _c);
        vm.Directories.SourceDir.Should().Be(_b, "the first line is the first source");
        vm.Directories.SelectedSourceRow!.Path.Should().Be(_b);
        vm.Directories.MoveSelectedSourceUpCommand.CanExecute(null).Should().BeFalse("the first line cannot go up");

        vm.Directories.MoveSelectedSourceDownCommand.Execute(null);
        vm.Directories.MoveSelectedSourceDownCommand.Execute(null);
        vm.Directories.Sources.Should().Equal(_a, _c, _b);
        vm.Directories.MoveSelectedSourceDownCommand.CanExecute(null).Should().BeFalse("the last line cannot go down");

        changes.Should().Be(0, "the same sources in another order are no other collection");
    }

    [Fact]
    public void RemovingTheSelectedSource_ShouldBeAChangeOfSource_AndLeaveTheFieldForTheLastOne()
    {
        var vm = CreateWithThreeSources();
        var changes = 0;
        vm.Directories.SourceDirChangedByUser += (_, _) => changes++;

        Select(vm, 1);
        vm.Directories.RemoveSelectedSourceCommand.Execute(null);
        vm.Directories.Sources.Should().Equal(_a, _c);
        vm.Directories.SelectedSourceRow!.Path.Should().Be(_c, "the next line is selected");
        changes.Should().Be(1);

        vm.Directories.RemoveSelectedSourceCommand.Execute(null);
        vm.Directories.HasSeveralSources.Should().BeFalse();
        vm.Directories.SourceDir.Should().Be(_a);
        vm.Directories.SourceRows.Should().BeEmpty();
    }

    [Fact]
    public async Task EditingTheSelectedSource_ShouldGiveItAnotherFolder()
    {
        var vm = CreateWithThreeSources();
        var changes = 0;
        vm.Directories.SourceDirChangedByUser += (_, _) => changes++;
        var d = _temp.CreateSubdirectory("d");

        Select(vm, 2);
        _dialogs.NextPickedFolder = null;
        await vm.Directories.EditSelectedSourceCommand.ExecuteAsync(null);
        vm.Directories.Sources.Should().Equal(_a, _b, _c);

        _dialogs.NextPickedFolder = d;
        await vm.Directories.EditSelectedSourceCommand.ExecuteAsync(null);
        vm.Directories.Sources.Should().Equal(_a, _b, d);
        vm.Directories.SelectedSourceRow!.Path.Should().Be(d);
        changes.Should().Be(1);
    }

    [Fact]
    public async Task AddingSources_ShouldTakeSeveralAtOnce_WithoutThoseAlreadyGiven()
    {
        var vm = Create();
        _dialogs.NextPickedFolders = [_a];
        await vm.Directories.AddSourceCommand.ExecuteAsync(null);
        vm.Directories.SourceDir.Should().Be(_a);
        vm.Directories.HasSeveralSources.Should().BeFalse();

        _dialogs.NextPickedFolders = [_b, _a + Path.DirectorySeparatorChar, _c];
        await vm.Directories.AddSourceCommand.ExecuteAsync(null);

        vm.Directories.Sources.Should().Equal(_a, _b, _c);
        vm.Directories.SelectedSourceRow!.Path.Should().Be(_c, "the last source added is selected");
        vm.BuildConfigUnchecked().SourceDirs.Should().Equal(_a, _b, _c);
    }

    [Fact]
    public void ASourceTheSortWouldRefuse_ShouldBeMarkedInTheList()
    {
        var vm = CreateWithThreeSources();
        var unplugged = _temp.GetFilePath("unplugged");
        var inner = _temp.CreateSubdirectory(Path.Combine("a", "inner"));

        vm.Directories.ExtraSourceDirs = [unplugged, inner];

        var rows = vm.Directories.SourceRows;
        rows[1].HasProblem.Should().BeTrue();
        rows[1].Problem.Should().Contain(unplugged);
        rows[2].Problem.Should().Contain(inner).And.Contain(_a);
        rows[2].Tooltip.Should().StartWith(inner);

        vm.Directories.IsRecursive = false;
        vm.Directories.SourceRows[2].HasProblem.Should().BeFalse("a top-level scan reads each source alone");

        vm.UiLocale = "en";
        vm.Directories.SourceRows[1].Problem.Should().Be($"Source directory not found: {unplugged}");
    }

    // =========================================================================
    // Navigation
    // =========================================================================

    [Fact]
    public void AMissingLaterSource_ShouldBeNamedByTheStateLineOfTheCollection()
    {
        var vm = CreateWithThreeSources();
        var unplugged = _temp.GetFilePath("unplugged");

        vm.Directories.ExtraSourceDirs = [_b, unplugged];

        vm.Navigation.CollectionEntry.IndicatorText.Should().Be("Source introuvable");
        vm.Navigation.CollectionEntry.IndicatorTooltip.Should().Contain(unplugged);
    }

    [Fact]
    public void ASourceInsideAnother_ShouldBeReportedByTheStateLineOfTheCollection()
    {
        var vm = CreateWithThreeSources();
        var inner = _temp.CreateSubdirectory(Path.Combine("a", "inner"));

        vm.Directories.ExtraSourceDirs = [inner];

        vm.Navigation.CollectionEntry.IndicatorText.Should().Be("Sources qui se chevauchent");
        vm.Navigation.CollectionEntry.IndicatorTooltip.Should().Contain(inner);

        vm.Directories.IsRecursive = false;
        vm.Navigation.CollectionEntry.HasIndicator.Should().BeFalse("a top-level scan reads each source alone");
    }

    [Fact]
    public void ADestinationInsideALaterSource_ShouldBeReportedByTheStateLineOfTheOutput()
    {
        var vm = CreateWithThreeSources();

        vm.Directories.DestinationDir = Path.Combine(_c, "sorted");

        vm.Navigation.OutputEntry.IndicatorText.Should().Be("Chevauche la source");
        vm.Navigation.OutputEntry.IndicatorTooltip.Should().Contain(_c);
    }

    // =========================================================================
    // Runs
    // =========================================================================

    [Fact]
    public async Task ASimulation_ShouldSortEverySource()
    {
        var vm = CreateWithThreeSources();

        await vm.Execution.SimulateAsync();

        vm.Execution.LastItems.Select(it => Path.GetFileName(it.SourcePath)).Should().BeEquivalentTo(
            "Game A (1990)(Ocean).adf", "Game B (1991)(Ocean).adf", "Game C (1992)(Ocean).adf");
    }

    [Fact]
    public async Task ASimulationWithAMissingSource_ShouldBeRefused_NamingIt()
    {
        var vm = CreateWithThreeSources();
        var unplugged = _temp.GetFilePath("unplugged");
        vm.Directories.ExtraSourceDirs = [_b, unplugged];

        await vm.Execution.SimulateAsync();

        _dialogs.ShownMessages.Should().ContainSingle(m => m.Message.Contains(unplugged));
        vm.Execution.LastItems.Should().BeEmpty();
    }

    [Fact]
    public async Task TheSameSourcesInAnotherOrder_ShouldStaleTheSimulation_ButStillBeComparedWithIt()
    {
        var vm = CreateWithThreeSources();
        await vm.Execution.SimulateAsync();
        vm.Execution.IsSimulationCurrent.Should().BeTrue();

        Select(vm, 2);
        vm.Directories.MoveSelectedSourceUpCommand.Execute(null);

        vm.Execution.IsSimulationCurrent.Should().BeFalse("the order decides the ties");
        vm.PreviewTable.CanCompareWithPreviousSimulation([_c, _a, _b]).Should().BeTrue();
        vm.PreviewTable.CanCompareWithPreviousSimulation([_a, _b]).Should().BeFalse();
    }

    // =========================================================================
    // Pattern preview
    // =========================================================================

    [Fact]
    public async Task ThePreview_ShouldTakeItsExamplesFromTheFirstSourceThatHasSome_ThenTheNextOnes()
    {
        var vm = Create();
        var empty = _temp.CreateSubdirectory("empty");
        vm.Directories.SourceDir = empty;
        vm.Directories.ExtraSourceDirs = [_b, _a];

        await vm.Directories.Preview.WhenIdleAsync();

        vm.Directories.Preview.IsBuiltIn.Should().BeFalse();
        vm.Directories.Preview.Examples.Select(e => e.SourceName).Should().StartWith(["Game B (1991)(Ocean).adf", "Game A (1990)(Ocean).adf"]);
    }
}
