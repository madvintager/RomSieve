using System;
using System.IO;
using System.IO.Hashing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RomSieve.App.ViewModels;
using RomSieve.Core.Models;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.App.Tests;

/// <summary>
/// The audit of the catalog in the interface (<see cref="CatalogAuditViewModel"/>): an audit of the DAT alone with the
/// options of the moment, kept in memory, shown DAT by DAT, filtered by what to show and by a search, with the detail of
/// a game; exported without auditing again; stopped or failed without showing anything; translated again.
/// </summary>
public sealed class CatalogAuditViewModelTests : IDisposable
{
    private const string AtariSt = "Atari ST - Games - [ST]";
    private const string Amiga = "Commodore Amiga - Games - [ADF]";

    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("fr");
    private readonly HeadlessDialogService _dialogs = new();

    public CatalogAuditViewModelTests()
    {
        WriteDat("A.dat", AtariSt,
            ("Shared (1990)(Pub)", [("Shared (1990)(Pub).st", "SHARED DISK")]),
            ("Lemmings (1991)(Psygnosis)", [("Lemmings (1991)(Psygnosis).st", "LEMMINGS")]),
            ("Lemmings (1991)(Psygnosis)(de)", [("Lemmings (1991)(Psygnosis)(de).st", "LEMMINGS DE")]));
        WriteDat("B.dat", Amiga,
            ("Same (1990)(Pub)", [("Same (1990)(Pub).adf", "SHARED DISK")]),
            ("Twin (1990)(Pub)", [("Twin (1990)(Pub)(Disk 1 of 2).adf", "LEMMINGS"), ("Twin (1990)(Pub)(Disk 2 of 2).adf", "TWIN OWN")]),
            ("Alone (1990)(Pub)", [("Alone (1990)(Pub).adf", "ALONE")]));
    }

    public void Dispose() => _temp.Dispose();

    private static string Crc(string data) => Crc32.HashToUInt32(Encoding.ASCII.GetBytes(data)).ToString("x8");

    private void WriteDat(string file, string name, params (string Game, (string Rom, string Data)[] Roms)[] games) =>
        _temp.WriteText(Path.Combine("dats", file), $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description><homepage>TOSEC</homepage></header>
            {string.Concat(games.Select(g => $"""
            	<game name="{g.Game}"><description>{g.Game}</description>{string.Concat(g.Roms.Select(r => $"""<rom name="{r.Rom}" size="{r.Data.Length}" crc="{Crc(r.Data)}"/>"""))}</game>

            """))}
            </datafile>
            """);

    private string _datFile = string.Empty;

    private SortConfig Config() => new()
    {
        SourceDir = string.Empty,
        DestinationDir = string.Empty,
        DatFile = _datFile.Length > 0 ? _datFile : _temp.GetFilePath("dats"),
        Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en"] }
    };

    private CatalogAuditViewModel CreateViewModel(Func<SortConfig>? buildConfig = null) =>
        new(_services.Processor, _services.I18n, _dialogs, buildConfig ?? Config);

    private static async Task<CatalogAuditViewModel> AuditedAsync(CatalogAuditViewModel vm)
    {
        await vm.StartAsync();
        await vm.FilterTask;
        return vm;
    }

    private static string[] ShownGames(CatalogAuditViewModel vm) => [.. vm.Games.Select(g => g.Game)];

    [Fact]
    public async Task Audit_ShouldShowEveryDatThenEachDat_WithTheSummary()
    {
        var vm = await AuditedAsync(CreateViewModel());

        vm.HasReport.Should().BeTrue();
        vm.IsAuditing.Should().BeFalse();
        vm.Dats.Select(d => d.Name).Should().Equal("Tous les DAT", AtariSt, Amiga);
        vm.SelectedDat.Should().BeSameAs(vm.Dats[0]);
        vm.Games.Should().HaveCount(6);
        vm.ShownCountText.Should().Be("Affichés : 6 sur 6");
        vm.SummaryText.Should().Be("DAT : 2 · jeux : 6 · gardés : 5 · écartés : 1 · doublons : 0");
        vm.IsLot.Should().BeTrue();
        vm.SharedText.Should().StartWith("ROMs partagées entre DAT : 2");
        vm.OneGameOneRomText.Should().Be("Aucune anomalie du 1G1R.");
        vm.IsOneGameOneRomWarning.Should().BeFalse();
        vm.StartLabel.Should().Be("Relancer l'audit");
        vm.Dats[2].CountText.Should().Be("3 / 3");
        vm.Dats[2].HasSharing.Should().BeTrue();
        vm.Dats[1].Tooltip.Should().Contain("A.dat");
    }

    [Fact]
    public async Task ChoosingADat_ShouldShowItsGamesOnly()
    {
        var vm = await AuditedAsync(CreateViewModel());

        vm.SelectedDat = vm.Dats[2];
        await vm.FilterTask;

        ShownGames(vm).Should().Equal("Same (1990)(Pub)", "Twin (1990)(Pub)", "Alone (1990)(Pub)");
        vm.ShownCountText.Should().Be("Affichés : 3 sur 3");
    }

    [Theory]
    [InlineData(CatalogAuditShown.Excluded, new[] { "Lemmings (1991)(Psygnosis)(de)" })]
    [InlineData(CatalogAuditShown.SortedElsewhere, new[] { "Same (1990)(Pub)", "Twin (1990)(Pub)" })]
    [InlineData(CatalogAuditShown.SharedWithOtherDats, new[] { "Shared (1990)(Pub)", "Lemmings (1991)(Psygnosis)", "Same (1990)(Pub)", "Twin (1990)(Pub)" })]
    [InlineData(CatalogAuditShown.Anomalies, new string[0])]
    public async Task WhatToShow_ShouldFilterTheGames(CatalogAuditShown shown, string[] expected)
    {
        var vm = await AuditedAsync(CreateViewModel());

        vm.Shown = shown;
        await vm.FilterTask;

        ShownGames(vm).Should().Equal(expected);
    }

    [Theory]
    [InlineData("twin", new[] { "Twin (1990)(Pub)" })]
    [InlineData("lemmings -de", new[] { "Lemmings (1991)(Psygnosis)" })]
    // A DAT finds its games, and the games of the other DATs that share their ROMs with it
    [InlineData("\"commodore amiga\"", new[] { "Shared (1990)(Pub)", "Lemmings (1991)(Psygnosis)", "Same (1990)(Pub)", "Twin (1990)(Pub)", "Alone (1990)(Pub)" })]
    [InlineData("langue", new[] { "Lemmings (1991)(Psygnosis)(de)" })]
    public async Task Search_ShouldFindTheGamesByNameDatOrReason(string search, string[] expected)
    {
        var vm = await AuditedAsync(CreateViewModel());

        vm.SearchText = search;
        await vm.FilterTask;

        ShownGames(vm).Should().Equal(expected);
        vm.HasSearchText.Should().BeTrue();
        vm.ClearSearch();
        await vm.FilterTask;
        vm.Games.Should().HaveCount(6);
    }

    [Fact]
    public async Task SelectedGame_ShouldTellItsStatusWinnerAndDats_AndStaySelectedWhileShown()
    {
        var vm = await AuditedAsync(CreateViewModel());

        var german = vm.Games.Single(g => g.Game == "Lemmings (1991)(Psygnosis)(de)");
        german.StatusLabel.Should().Be("Exclu");
        german.Winner.Should().Be("Lemmings (1991)(Psygnosis).st");
        german.CriterionText.Should().NotBeEmpty();
        german.ReasonText.Should().Contain("Lemmings (1991)(Psygnosis)");

        var same = vm.Games.Single(g => g.Game == "Same (1990)(Pub)");
        same.Status.Should().Be(FileStatus.Valid);
        same.DuplicateText.Should().Be($"Rangé avec {AtariSt}");
        same.AlsoInText.Should().Be(AtariSt);
        same.RomsText.Should().StartWith("1 (");

        vm.SelectedGame = same;
        vm.Shown = CatalogAuditShown.SortedElsewhere;
        await vm.FilterTask;
        vm.SelectedGame.Should().BeSameAs(same);
        vm.Shown = CatalogAuditShown.Excluded;
        await vm.FilterTask;
        vm.SelectedGame.Should().BeNull();
        vm.HasSelectedGame.Should().BeFalse();
    }

    [Theory]
    [InlineData("audit.csv", "audit.csv")]
    [InlineData("audit.json", "audit.json")]
    [InlineData("audit", "audit.csv")]
    public async Task Export_ShouldWriteTheAuditShown_WithoutAuditingAgain(string picked, string written)
    {
        var buildCount = 0;
        var vm = await AuditedAsync(CreateViewModel(() =>
        {
            buildCount++;
            return Config();
        }));
        _dialogs.NextPickedSaveFile = _temp.GetFilePath(picked);

        await vm.ExportAsync();

        var path = _temp.GetFilePath(written);
        File.Exists(path).Should().BeTrue();
        (await File.ReadAllTextAsync(path)).Should().Contain("Twin (1990)(Pub)");
        vm.OutcomeText.Should().Be($"Rapport d'audit écrit : {path}");
        vm.IsOutcomeError.Should().BeFalse();
        buildCount.Should().Be(1, "the report exported is the audit shown");
    }

    [Fact]
    public async Task Export_Cancelled_ShouldWriteNothing()
    {
        var vm = await AuditedAsync(CreateViewModel());
        _dialogs.NextPickedSaveFile = null;

        await vm.ExportAsync();

        vm.HasOutcome.Should().BeFalse();
        vm.ExportCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task StoppedAudit_ShouldShowNothing_AndSaySo()
    {
        CatalogAuditViewModel? vm = null;
        vm = CreateViewModel(() =>
        {
            vm!.Stop();
            return Config();
        });

        await vm.StartAsync();

        vm.HasReport.Should().BeFalse();
        vm.Dats.Should().BeEmpty();
        vm.OutcomeText.Should().Be("Audit arrêté.");
        vm.IsOutcomeError.Should().BeFalse();
        vm.IsAuditing.Should().BeFalse();
        vm.ExportCommand.CanExecute(null).Should().BeFalse();
        vm.StartCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task FailedAudit_ShouldSayWhy()
    {
        _datFile = _temp.GetFilePath("missing.dat");
        var vm = CreateViewModel();

        await vm.StartAsync();

        vm.HasReport.Should().BeFalse();
        vm.IsOutcomeError.Should().BeTrue();
        vm.OutcomeText.Should().StartWith("L'audit a échoué");
    }

    [Fact]
    public async Task AuditAgain_ShouldReadTheOptionsOfTheMoment()
    {
        var oneGameOneRom = true;
        var vm = await AuditedAsync(CreateViewModel(() =>
        {
            var config = Config();
            config.Filters.OneGameOneRom = oneGameOneRom;
            return config;
        }));
        oneGameOneRom = false;

        await AuditedAsync(vm);

        vm.Report!.OneGameOneRom.Should().Be(OneGameOneRomState.Off);
        vm.OneGameOneRomText.Should().StartWith("Le 1G1R est désactivé");
        vm.IsOneGameOneRomWarning.Should().BeTrue();
        vm.Games.Should().HaveCount(6);
    }

    [Fact]
    public async Task OneGameOneRomWithoutAnyPriority_ShouldAskForOne()
    {
        var vm = await AuditedAsync(CreateViewModel(() =>
        {
            var config = Config();
            config.Filters.PriorityLanguages = [];
            return config;
        }));

        vm.Report!.OneGameOneRom.Should().Be(OneGameOneRomState.NoPriority);
        vm.OneGameOneRomText.Should().StartWith("Le 1G1R n'agit pas").And.Contain("une langue ou un pays prioritaire");
        vm.IsOneGameOneRomWarning.Should().BeTrue();
    }

    [Fact]
    public async Task SingleDat_ShouldNotSpeakOfOtherDats()
    {
        _datFile = _temp.GetFilePath(Path.Combine("dats", "A.dat"));

        var vm = await AuditedAsync(CreateViewModel());

        vm.IsLot.Should().BeFalse();
        vm.SharedText.Should().BeEmpty();
        vm.Dats.Should().HaveCount(2);
        vm.Games.Should().OnlyContain(g => !g.HasDuplicate);
    }

    [Fact]
    public async Task LanguageSwitch_ShouldTranslateTheWindowAndItsRowsAgain()
    {
        var vm = await AuditedAsync(CreateViewModel());
        var german = vm.Games.Single(g => g.Game == "Lemmings (1991)(Psygnosis)(de)");
        _ = german.ReasonText;

        _services.I18n.SetLocale("en");
        vm.RefreshTranslations();

        vm.Dats[0].Name.Should().Be("All DATs");
        vm.SummaryText.Should().StartWith("DATs: 2");
        vm.ShownCountText.Should().Be("Shown: 6 of 6");
        german.StatusLabel.Should().Be("Excluded");
        german.ReasonText.Should().NotContain("retenu");
        vm.ShownOptions.Select(o => o.Label).Should().Contain("Put in another DAT");
    }
}
