using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

/// <summary>What the table of the audit of the catalog shows (<see cref="CatalogAuditViewModel.Shown"/>).</summary>
public enum CatalogAuditShown
{
    All,
    Kept,
    Excluded,

    /// <summary>Other dumps of a medium the 1G1R keeps.</summary>
    Duplicate,

    /// <summary>Games that share a ROM with another DAT of the lot, whatever a sort does with their files.</summary>
    SharedWithOtherDats,

    /// <summary>Games whose files a sort would write, all or in part, with another DAT of the lot.</summary>
    SortedElsewhere,

    Anomalies
}

/// <summary>
/// A game of the audit of the catalog, as its table shows it (<see cref="CatalogAuditGame"/>): read only. The texts that
/// depend on the language are built when first read and forgotten on a language switch (<see cref="Retranslate"/>):
/// the table of a whole pack only ever shows a few hundred of its million games.
/// </summary>
public sealed class CatalogAuditGameViewModel : ObservableObject
{
    private const string ListSeparator = ", ";

    private readonly ILocalizationService _localization;
    private string? _reasonText;
    private string? _searchName;
    private string? _searchOthers;
    private string? _searchReason;

    public CatalogAuditGameViewModel(CatalogAuditGame game, ILocalizationService localization)
    {
        Model = game;
        _localization = localization;
    }

    public CatalogAuditGame Model { get; }

    public string Game => Model.Game;

    public string Dat => Model.Dat;

    public string Title => Model.Title;

    /// <summary>The key that gathers the releases of a game, readable (without the DAT of a lot).</summary>
    public string GameKey => Model.GameKeyText;

    /// <summary>The status, which the view turns into the colors of the badges of the simulation table.</summary>
    public FileStatus Status => Model.Status;

    public string StatusLabel => _localization.Tr(Model.Status switch
    {
        FileStatus.Valid => "status.valid",
        FileStatus.Excluded => "status.excluded",
        FileStatus.Duplicate => "status.duplicate",
        FileStatus.Unmatched => "status.unmatched",
        _ => "status.error"
    });

    /// <summary>The reason of the status, in the language of the interface.</summary>
    public string ReasonText => _reasonText ??= Model.StatusReason is { } reason ? _localization.Format(reason) : string.Empty;

    public bool IsWinner => Model.Is1G1RWinner;

    public string Winner => Model.Winner;

    /// <summary>The 1G1R criterion that left the game out; empty for a game a filter leaves out, or kept.</summary>
    public string CriterionText => Model.EliminatedBy switch
    {
        TiebreakCriterion.None => string.Empty,
        TiebreakCriterion.Name => _localization.Tr("audit.criterion_name"),
        var criterion => _localization.Tr($"tiebreak.{criterion.ToConfigString()}")
    };

    public CatalogDuplicateKind Duplicate => Model.Duplicate;

    public bool HasDuplicate => Model.Duplicate != CatalogDuplicateKind.None;

    /// <summary>How the game shares its ROMs with the other DATs of the lot, in a few words for its column.</summary>
    public string DuplicateText => Model.Duplicate switch
    {
        CatalogDuplicateKind.SortedElsewhere => _localization.Tr("audit.duplicate_elsewhere", ("dats", Join(Model.SortedWith))),
        CatalogDuplicateKind.Split => _localization.Tr("audit.duplicate_split", ("dats", Join(Model.SortedWith))),
        CatalogDuplicateKind.Shared => _localization.Tr("audit.duplicate_shared", ("dats", Join(Model.AlsoIn))),
        _ => string.Empty
    };

    public string AlsoInText => Join(Model.AlsoIn);

    public string SortedWithText => Join(Model.SortedWith);

    /// <summary>The DATs a sort writes the files of the game with, for the detail: its own when no other DAT takes them.</summary>
    public string SortedWithDetail => Model.SortedWith.Count == 0
        ? _localization.Tr("audit.sorted_with_own", ("dat", Model.Dat))
        : Join(Model.SortedWith);

    public string SameDatGamesText => Join(Model.SameDatGames);

    public bool HasSameDatGames => Model.SameDatGames.Count > 0;

    public bool HasAnomaly => Model.Anomaly != CatalogAuditAnomaly.None;

    public string AnomalyText => Model.Anomaly switch
    {
        CatalogAuditAnomaly.SeveralEditions => _localization.Tr("audit.anomaly_several_editions"),
        CatalogAuditAnomaly.TwoWinnersForOneMedium => _localization.Tr("audit.anomaly_two_winners"),
        _ => string.Empty
    };

    /// <summary>The ROMs of the game and their size, for the detail.</summary>
    public string RomsText => _localization.Tr("audit.detail_roms_value", ("count", Model.RomCount), ("size", SizeFormatting.Format(_localization, Model.SizeBytes)));

    /// <summary>Normalized name of the game, for the search (<see cref="SearchQuery"/>): built when a search first needs it.</summary>
    public string SearchName => _searchName ??= SearchQuery.Normalize(Model.Game);

    /// <summary>Normalized DAT, winner and other DATs and games of the game, for the search: built when a search first needs it.</summary>
    public string SearchOthers => _searchOthers ??= SearchQuery.Normalize(
        string.Join(' ', [Model.Dat, Model.Winner, .. Model.AlsoIn, .. Model.SameDatGames]));

    /// <summary>Normalized reason of the status, for the search: built when a search first needs it.</summary>
    public string SearchReason => _searchReason ??= SearchQuery.Normalize(ReasonText);

    /// <summary>Whether the game belongs to what the table shows.</summary>
    public bool IsShown(CatalogAuditShown shown) => shown switch
    {
        CatalogAuditShown.Kept => Model.Status == FileStatus.Valid,
        CatalogAuditShown.Excluded => Model.Status == FileStatus.Excluded,
        CatalogAuditShown.Duplicate => Model.Status == FileStatus.Duplicate,
        CatalogAuditShown.SharedWithOtherDats => Model.Duplicate != CatalogDuplicateKind.None,
        CatalogAuditShown.SortedElsewhere => Model.Duplicate is CatalogDuplicateKind.SortedElsewhere or CatalogDuplicateKind.Split,
        CatalogAuditShown.Anomalies => Model.Anomaly != CatalogAuditAnomaly.None,
        _ => true
    };

    /// <summary>Whether the game matches the search, by its name, its DATs, its winner or its reason.</summary>
    public bool Matches(SearchQuery query) => query.IsEmpty || query.Matches(SearchName, SearchOthers, SearchReason);

    /// <summary>Forgets the texts of the former language; a shown row reads them again.</summary>
    public void Retranslate()
    {
        _reasonText = null;
        _searchReason = null;
        OnPropertyChanged(string.Empty);
    }

    private static string Join(IReadOnlyList<string> names) => string.Join(ListSeparator, names);
}

/// <summary>
/// An entry of the list of the DATs of the audit: a DAT and its games, or « every DAT » (<see cref="IsAll"/>), first.
/// </summary>
public sealed class CatalogAuditDatViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;

    public CatalogAuditDatViewModel(CatalogAuditDat? dat, IReadOnlyList<CatalogAuditGameViewModel> games, CatalogAuditResult totals, ILocalizationService localization)
    {
        Dat = dat;
        Games = games;
        _localization = localization;
        KeptCount = dat?.KeptCount ?? totals.KeptCount;
        GameCount = dat?.Games.Count ?? totals.GameCount;
        HasSharing = dat is null ? totals.SharedRomCount > 0 : dat.SharingCount > 0;
        HasAnomaly = dat is null ? totals.AnomalyCount > 0 : dat.AnomalyCount > 0;
    }

    /// <summary>The DAT; <c>null</c> for « every DAT ».</summary>
    public CatalogAuditDat? Dat { get; }

    public bool IsAll => Dat is null;

    public IReadOnlyList<CatalogAuditGameViewModel> Games { get; }

    public int KeptCount { get; }

    public int GameCount { get; }

    /// <summary>A game of the DAT shares a ROM with another DAT of the lot.</summary>
    public bool HasSharing { get; }

    /// <summary>A game of the DAT has 1G1R winners that break a rule.</summary>
    public bool HasAnomaly { get; }

    public string Name => Dat?.Name ?? _localization.Tr("audit.all_dats");

    public string CountText => _localization.Tr("audit.dat_count", ("kept", KeptCount), ("games", GameCount));

    /// <summary>The path of the DAT in the folder of the lot, and what the audit found in it.</summary>
    public string Tooltip => string.Join(Environment.NewLine, new[]
    {
        Dat?.RelativePath?.Replace('\\', '/'),
        CountText,
        HasSharing ? _localization.Tr("audit.dat_has_sharing") : null,
        HasAnomaly ? _localization.Tr("audit.dat_has_anomaly") : null
    }.Where(line => !string.IsNullOrEmpty(line)));

    public void Retranslate() => OnPropertyChanged(string.Empty);
}
