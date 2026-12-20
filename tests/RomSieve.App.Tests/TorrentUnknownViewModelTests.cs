using RomSieve.App.ViewModels;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.Tests;

/// <summary>The files of a torrent unknown to the DAT, to check: what is shown, what is checked, and the total that follows.</summary>
public sealed class TorrentUnknownViewModelTests
{
    private const long Megabyte = 1024 * 1024;

    /// <summary>
    /// A game recognised, of 10 MB; unknown to the DAT, two releases proposed (one a disc of two files) and two others,
    /// each file of 1 MB.
    /// </summary>
    internal static TorrentSelectionResult Found()
    {
        TorrentFile File(int number, string path, long size = Megabyte) => new(number, path.Split('/'), size, false, true);
        var files = new[]
        {
            File(1, "NHL 2000 (USA).7z", 10 * Megabyte),
            File(2, "Winter Cup (France).7z"), File(3, "Discs/Alpha (France).cue"), File(4, "Discs/Alpha (France).bin"),
            File(5, "NHL 2000 (France) (Demo).7z"), File(6, "Readme.txt")
        };
        return new TorrentSelectionResult(
            new TorrentFileList("Set", false, files, files.Sum(f => f.Size), string.Empty),
            [
                new TorrentFileChoice(files[0], TorrentFileStatus.Chosen, TorrentMatchRule.GameName, "NHL 2000 (USA)"),
                .. files[1..4].Select(f => new TorrentFileChoice(f, TorrentFileStatus.Unknown, IsKeptByName: true)),
                .. files[4..].Select(f => new TorrentFileChoice(f, TorrentFileStatus.Unknown))
            ],
            [],
            [
                new TorrentUnknownRelease("Winter Cup (France).7z", [files[1]], true),
                new TorrentUnknownRelease("Alpha (France)", [files[2], files[3]], true),
                new TorrentUnknownRelease("NHL 2000 (France) (Demo).7z", [files[4]], false, LocalizedMessage.Verbatim("Demo"), [files[0]]),
                new TorrentUnknownRelease("Readme.txt", [files[5]], false, LocalizedMessage.Create("torrent.unknown_no_tags"))
            ]);
    }

    private static TorrentUnknownViewModel Create() => new(Found(), new LocalizationService("fr"));

    [Fact]
    public void Opening_ShouldShowTheProposedReleasesChecked_ByName()
    {
        var vm = Create();

        vm.Rows.Select(r => (r.Name, r.IsChecked)).Should().Equal(("Alpha (France) (2 fichiers)", true), ("Winter Cup (France).7z", true));
        vm.Rows[0].PathsText.Should().Be("Discs/Alpha (France).cue\nDiscs/Alpha (France).bin");
        vm.ShownCountText.Should().Be("Lignes affichées : 2 sur 4");
        vm.TotalText.Should().Be("À télécharger : 4 fichiers (13.00 Mo)");
        vm.CheckedText.Should().Be("dont inconnus du DAT : 3 (3.00 Mo)");
    }

    [Fact]
    public void Texts_ShouldNotSpeakOfAListWhenQbittorrentReceivesTheFiles()
    {
        var list = Create();
        var send = new TorrentUnknownViewModel(Found(), new LocalizationService("fr"), writesList: false);

        list.GoOnText.Should().Be("Écrire la liste");
        list.CancelTooltip.Should().Contain("écrit");
        send.GoOnText.Should().Be("Continuer");
        new[] { send.GoOnTooltip, send.CancelTooltip }.Should().OnlyContain(t => t.Contains("qBittorrent") && !t.Contains("liste"));
    }

    [Fact]
    public void ChangedCount_ShouldCountTheBoxesThatAreNotAsProposed()
    {
        var vm = Create();
        vm.ChangedCount.Should().Be(0);

        vm.Rows[0].IsChecked = false;
        vm.Shown = TorrentUnknownShown.Others;
        vm.Rows[1].IsChecked = true;

        vm.ChangedCount.Should().Be(2);
    }

    [Fact]
    public void OtherReleases_ShouldTellTheirReasonAndTheFilesOfTheSameTitle()
    {
        var vm = Create();

        vm.Shown = TorrentUnknownShown.Others;

        vm.Rows.Select(r => (r.Name, r.IsChecked, r.SameTitleText, r.SameTitleTooltip)).Should().Equal(
            ("NHL 2000 (France) (Demo).7z", false, "NHL 2000 (USA).7z", "NHL 2000 (USA).7z"),
            ("Readme.txt", false, "", null));
        vm.Rows[0].ReasonText.Should().Be("Demo");
        vm.Rows[1].ReasonText.Should().StartWith("Nom sans mention");
    }

    [Fact]
    public void Boxes_ShouldChangeTheTotalAndTheReleasesChecked_AndKeepTheirLines()
    {
        var vm = Create();

        vm.Rows[0].IsChecked = false;
        vm.TotalText.Should().Be("À télécharger : 2 fichiers (11.00 Mo)");
        vm.CheckedReleases.Select(r => r.Name).Should().Equal("Winter Cup (France).7z");

        vm.Shown = TorrentUnknownShown.Checked;
        vm.Rows.Should().ContainSingle();
        vm.Rows[0].IsChecked = false;
        vm.Rows.Should().ContainSingle("the line stays, to be checked again");
        vm.CheckedReleases.Should().BeEmpty();
        vm.CheckedText.Should().StartWith("dont inconnus du DAT : 0 (");
    }

    [Fact]
    public void CheckAndUncheckAll_ShouldOnlyActOnTheLinesShown()
    {
        var vm = Create();
        vm.Shown = TorrentUnknownShown.All;
        vm.SearchText = "nhl -usa";
        vm.Rows.Should().BeEmpty("the files of the same title are searched too");
        vm.SearchText = "nhl";

        vm.CheckShown();
        vm.ClearSearch();

        vm.Rows.Should().HaveCount(4);
        vm.CheckedReleases.Should().HaveCount(3);
        vm.UncheckShown();
        vm.CheckedReleases.Should().BeEmpty();
        vm.TotalText.Should().Be("À télécharger : 1 fichiers (10.00 Mo)");
    }

    [Fact]
    public void FileOfTwoReleases_ShouldCountOnce()
    {
        var found = Found();
        var vm = new TorrentUnknownViewModel(
            found with { UnknownReleases = [.. found.UnknownReleases, found.UnknownReleases[0] with { Name = "Winter Cup" }] }, new LocalizationService("fr"));

        vm.TotalText.Should().StartWith("À télécharger : 4 fichiers");
    }

    [Fact]
    public void ManyFilesOfTheSameTitle_ShouldBeCountedAfterTheFirstOnes()
    {
        var release = Found().UnknownReleases[0];
        TorrentFile Disc(int number) => new(number, [$"Winter Cup (USA) (Disc {number}).7z"], 1, false, true);

        var row = new TorrentUnknownRowViewModel(release with { ChosenOfTitle = [Disc(4), Disc(2), Disc(1), Disc(3)] }, new LocalizationService("fr"), () => { });

        row.SameTitleText.Should().Be("Winter Cup (USA) (Disc 1).7z, Winter Cup (USA) (Disc 2).7z et 2 de plus");
        row.SameTitleTooltip!.Split('\n').Should().HaveCount(4);
    }
}
