using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RomSieve.App.Abstractions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

/// <summary>
/// Directories tab: naming convention and its badge, DAT file, source and destination, transfer and collision
/// modes, directory pattern with its variable and preset menus and its live preview, and multi-disk playlists.
/// </summary>
public sealed partial class DirectoriesViewModel : ConfigSectionViewModel
{
    public const string DefaultPattern = SortSettings.DefaultPattern;
    public const string NoIntroRegionPattern = "{country}/{title}/";
    public const string NoIntroLetterPattern = "{letter}/{title}/";

    /// <summary>A folder per Amiga chipset (AGA, OCS-AGA, OCS-ECS), then by letter.</summary>
    public const string AmigaChipsetPattern = "{chipset}/{letter}/{title}/";

    private static readonly (string Tag, string LabelKey, string TipKey)[] CommonPatternVariableSpecs =
    [
        ("{title}", "var.title", "var.tooltip_title"),
        ("{letter}", "var.letter", "var.tooltip_letter"),
        ("{country}", "var.country", "var.tooltip_country"),
        ("{language}", "var.language", "var.tooltip_language"),
        ("{version}", "var.version", "var.tooltip_version")
    ];

    private static readonly (string Tag, string LabelKey, string TipKey)[] TosecPatternVariableSpecs =
    [
        ("{publisher}", "var.publisher", "var.tooltip_publisher"),
        ("{year}", "var.year", "var.tooltip_year"),
        ("{system}", "var.system", "var.tooltip_system"),
        ("{chipset}", "var.chipset", "var.tooltip_chipset"),
        ("{video}", "var.video", "var.tooltip_video"),
        ("{dump_status}", "var.dump_status", "var.tooltip_dump_status")
    ];

    // Category of a MAME machine, from the category file
    private static readonly (string Tag, string LabelKey, string TipKey)[] MamePatternVariableSpecs =
    [
        ("{genre}", "var.genre", "var.tooltip_genre"),
        ("{category}", "var.category", "var.tooltip_category")
    ];

    // The DAT of a file: last, so that the menu keeps the index of the other variables
    private static readonly (string Tag, string LabelKey, string TipKey)[] DatPatternVariableSpecs =
    [
        ("{dat}", "var.dat", "var.tooltip_dat")
    ];

    // Folders of the original ROM, in the pattern of the patched versions only: after the variables of the main pattern
    private static readonly (string Tag, string LabelKey, string TipKey, PatternVariableScope Scope)[] FolderPatternVariableSpecs =
    [
        ("{origin_folder}", "var.origin_folder", "var.tooltip_origin_folder", PatternVariableScope.All),
        ("{dat_folder}", "var.dat_folder", "var.tooltip_dat_folder", PatternVariableScope.DatFolder)
    ];

    private readonly ILocalizationService _localization;
    private readonly IDialogService _dialogService;
    private readonly IDatService _datService;
    private readonly INoIntroRedumpParser _noIntroParser;
    private bool _suppressSourceDirChangeReset;

    public DirectoriesViewModel(
        ILocalizationService localization,
        IDialogService dialogService,
        IDatService datService,
        INoIntroRedumpParser noIntroParser,
        IPathOrganizerService pathOrganizer,
        IMameDescriptionParser mameParser,
        IFrontendPlatformService frontends,
        TimeSpan? previewDebounce = null)
    {
        _localization = localization;
        _dialogService = dialogService;
        _datService = datService;
        _noIntroParser = noIntroParser;
        _datInfoText = string.Empty;
        DatLot = new DatLotViewModel(localization, frontends, pathOrganizer);
        DatLot.ExcludedChanged += (_, _) =>
        {
            _syncingLot = true;
            try
            {
                ExcludedDats = DatLot.ExcludedNames;
            }
            finally
            {
                _syncingLot = false;
            }

            ShowLotInfo();
        };

        NamingConventionOptions = new LocalizedOptionList<NamingConvention>(
            localization,
            (NamingConvention.Auto, "tab1.convention_auto"),
            (NamingConvention.Tosec, "tab1.convention_tosec"),
            (NamingConvention.NoIntro, "tab1.convention_nointro"),
            (NamingConvention.Redump, "tab1.convention_redump"),
            (NamingConvention.Mame, "tab1.convention_mame"),
            (NamingConvention.MameSoftwareList, "tab1.convention_softlist"));
        CollisionModeOptions = new LocalizedOptionList<CollisionMode>(
            localization,
            (CollisionMode.Rename, "tab1.collision_rename"),
            (CollisionMode.Skip, "tab1.collision_skip"),
            (CollisionMode.Overwrite, "tab1.collision_overwrite"));
        M3uPlacementOptions = new LocalizedOptionList<M3uPlacementMode>(
            localization,
            (M3uPlacementMode.Parent, "tab1.m3u_placement_parent"),
            (M3uPlacementMode.ParentHidden, "tab1.m3u_placement_parent_hidden"),
            (M3uPlacementMode.Subfolder, "tab1.m3u_placement_subfolder"),
            (M3uPlacementMode.GameFolder, "tab1.m3u_placement_game_folder"));
        FrontendOptions = new LocalizedOptionList<FrontendTarget>(
            localization,
            (FrontendTarget.None, "tab1.frontend_none"),
            (FrontendTarget.Batocera, "tab1.frontend_batocera"),
            (FrontendTarget.RetroPie, "tab1.frontend_retropie"),
            (FrontendTarget.EsDe, "tab1.frontend_es_de"),
            (FrontendTarget.Recalbox, "tab1.frontend_recalbox"),
            (FrontendTarget.MiSTer, "tab1.frontend_mister"));
        HashingParallelismOptions = new LocalizedOptionList<int>(
            localization,
            (1, "tab1.hashing_parallelism_1"),
            (2, "tab1.hashing_parallelism_2"),
            (4, "tab1.hashing_parallelism_4"),
            (8, "tab1.hashing_parallelism_8"),
            (SortConfig.AutoHashingParallelism, "tab1.hashing_parallelism_auto"));

        PatternVariables = CreatePatternVariables(InsertVariableAtCaret);
        PatchedPatternVariables =
        [
            .. CreatePatternVariables(InsertPatchedVariableAtCaret),
            .. FolderPatternVariableSpecs.Select(spec => CreatePatternVariable((spec.Tag, spec.LabelKey, spec.TipKey), spec.Scope, InsertPatchedVariableAtCaret))
        ];
        UpdatePatternVariables();
        TransferModeOptions =
        [
            new(localization, TransferMode.Copy, "tab1.radio_copy", "tab1.mode_hint_copy", "tab1.tooltip_mode_copy"),
            new(localization, TransferMode.Move, "tab1.radio_move", "tab1.mode_hint_move", "tab1.tooltip_mode_move"),
            new(localization, TransferMode.HardLink, "tab1.radio_hardlink", "tab1.mode_hint_hardlink", "tab1.tooltip_mode_hardlink"),
            new(localization, TransferMode.SymbolicLink, "tab1.radio_symlink", "tab1.mode_hint_symlink", "tab1.tooltip_mode_symlink"),
            new(localization, TransferMode.Zip, "tab1.radio_zip", "tab1.mode_hint_zip", "tab1.tooltip_mode_zip")
        ];
        _transferModeHint = TransferModeHintFor(SelectedTransferMode);

        var defaults = new SortSettings();
        Advanced = new AdvancedOptionsViewModel(
            localization,
            this,
            new AdvancedOption(nameof(ScanArchives), "tab1.chk_scan_archives", () => ScanArchives != defaults.ScanArchives),
            new AdvancedOption(nameof(VerifySha1), "tab1.chk_verify_sha1", () => VerifySha1 != defaults.VerifySha1),
            new AdvancedOption(nameof(VerifyArchiveContents), "tab1.chk_verify_archive_contents", () => VerifyArchiveContents != defaults.VerifyArchiveContents),
            new AdvancedOption(nameof(MatchChdByName), "tab1.chk_match_chd_by_name", () => MatchChdByName != defaults.MatchChdByName));

        // Last: the preview reads the options above
        Preview = new PatternPreviewViewModel(localization, noIntroParser, pathOrganizer, mameParser, frontends, this, previewDebounce);
    }

    /// <summary>Live preview of the paths produced by the pattern.</summary>
    public PatternPreviewViewModel Preview { get; }

    /// <summary>
    /// Advanced options of the collection step (archives, SHA-1, CHD by name: how the files are identified), shown in a
    /// drop-down panel. The verification of the copies is a visible option of the output step, and the place of the
    /// playlists stays next to the option that enables it.
    /// </summary>
    public AdvancedOptionsViewModel Advanced { get; }

    /// <summary>The DATs of a lot (a folder of No-Intro, Redump or TOSEC DATs), to check; empty for any other DAT.</summary>
    public DatLotViewModel DatLot { get; }

    /// <summary>Header name of the DAT chosen (the name of the folder for a folder of DATs), the value of <c>{dat}</c>; empty without a DAT.</summary>
    [ObservableProperty]
    private string _datHeaderName = string.Empty;

    /// <summary>
    /// The DAT the examples of the preview of the pattern are sorted with: for a lot, its first DAT checked of the
    /// convention of the examples (with its folder, mirrored or not); the DAT chosen otherwise; none without a DAT.
    /// </summary>
    internal DatPlacement? PreviewDatPlacement(NamingConvention convention)
    {
        if (DatLot.IsLot)
        {
            var entry = DatLot.Entries.Where(e => e.IsIncluded).OrderBy(e => e.Convention == convention ? 0 : 1).FirstOrDefault();
            return entry is null
                ? null
                : new DatPlacement(entry.Name, Path.GetDirectoryName(entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)), IsLotMember: true);
        }

        return string.IsNullOrWhiteSpace(DatHeaderName) ? null : new DatPlacement(DatHeaderName);
    }

    /// <summary>
    /// The DATs of the sort with their convention: the DATs checked of a lot, the DAT chosen otherwise (with the convention
    /// its content shows); none without a DAT, for a folder of software lists, or while a folder is read.
    /// </summary>
    public IReadOnlyList<(string Name, NamingConvention Convention)> ChosenDats()
    {
        if (DatLot.IsLot)
        {
            return [.. DatLot.Entries.Where(e => e.IsIncluded).Select(e => (e.Name, e.Convention))];
        }

        return HoldsSeveralDats || string.IsNullOrWhiteSpace(DatHeaderName) || DetectedDatConvention is not { } convention
            ? []
            : [(DatHeaderName, convention)];
    }

    // The DATs checked are being written to ExcludedDats, which must not check them again
    private bool _syncingLot;

    /// <summary>
    /// Whether the DAT chosen is a folder: its subfolders may then be read (<see cref="DatRecursive"/>), and the folder
    /// options of the output step apply to a lot.
    /// </summary>
    public bool IsDatFolder => !string.IsNullOrWhiteSpace(DatFilePath) && Directory.Exists(DatFilePath.Trim());

    /// <summary>
    /// Whether the DAT chosen is read as a folder of DATs (<see cref="IDatService.HoldsSeveralDats"/>): a folder, or an
    /// archive that does not hold exactly one DAT. The folder options of the output step then apply to a lot. Known once
    /// the path is chosen, without reading the archive again at each binding.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDatFolderMirrorEnabled))]
    [NotifyPropertyChangedFor(nameof(IsFolderPerDatEnabled))]
    [NotifyPropertyChangedFor(nameof(IsOneGameOneRomPerPlatformEnabled))]
    private bool _holdsSeveralDats;

    /// <summary>Raised when the user changes the source directory (not while a configuration is being loaded).</summary>
    public event EventHandler? SourceDirChangedByUser;

    /// <summary>
    /// Raised each time the effective convention (selected, or detected from the DAT in Auto mode) is evaluated:
    /// the filters tab shows the options of that convention.
    /// </summary>
    public event EventHandler<NamingConvention>? EffectiveConventionChanged;

    public LocalizedOptionList<NamingConvention> NamingConventionOptions { get; }
    /// <summary>Transfer modes of the list, each with the sentence that says what it does.</summary>
    public IReadOnlyList<TransferModeOptionViewModel> TransferModeOptions { get; }

    public LocalizedOptionList<CollisionMode> CollisionModeOptions { get; }
    public LocalizedOptionList<M3uPlacementMode> M3uPlacementOptions { get; }

    /// <summary>Frontends the destination may be organized for, none first.</summary>
    public LocalizedOptionList<FrontendTarget> FrontendOptions { get; }
    public LocalizedOptionList<int> HashingParallelismOptions { get; }

    /// <summary>
    /// Entries of the "Insert a variable" menu: the variables of every convention, then those of TOSEC names, then those
    /// of the MAME categories. All are always shown; those without value with the effective convention are greyed out
    /// (<see cref="PatternVariableViewModel.IsApplicable"/>, <see cref="AreTosecVariablesApplicable"/>,
    /// <see cref="AreMameVariablesApplicable"/>).
    /// </summary>
    public IReadOnlyList<PatternVariableViewModel> PatternVariables { get; }

    /// <summary>
    /// Caret position in the pattern field, where a variable is inserted; -1 when the user has not placed it since
    /// the pattern was last replaced (a variable is then added as a new folder at the end).
    /// </summary>
    public int PatternCaretIndex { get; set; } = -1;

    /// <summary>
    /// Entries of the "Insert a variable" menu of the pattern of the patched versions: those of the main pattern, in the
    /// same order, then <c>{origin_folder}</c> and <c>{dat_folder}</c>, which this pattern alone knows.
    /// </summary>
    public IReadOnlyList<PatternVariableViewModel> PatchedPatternVariables { get; }

    /// <summary>Caret position in the field of the pattern of the patched versions (see <see cref="PatternCaretIndex"/>).</summary>
    public int PatchedPatternCaretIndex { get; set; } = -1;

    /// <summary>Convention that the settings steps follow: the selected one, or the one detected from the DAT in Auto mode.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AreTosecVariablesApplicable), nameof(IsMameConvention), nameof(AreMameVariablesApplicable))]
    private NamingConvention _effectiveConvention = NamingConvention.Auto;

    /// <summary>Folder of the CHDs of a MAME collection, read in addition to the source; empty: none.</summary>
    [ObservableProperty]
    private string _chdDir = string.Empty;

    /// <summary>
    /// Folder of the patches (IPS, IPS32, UPS, BPS), read in addition to the source: each patch whose original ROM is
    /// identified gives a patched version. Empty: none. Always shown, whatever the convention.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPatchDir), nameof(UsesPatches), nameof(IsPatchedPatternEnabled))]
    private string _patchDir = string.Empty;

    /// <summary>
    /// Whether the patches of <see cref="PatchDir"/> are applied (<see cref="SortConfig.ApplyPatches"/>): unchecked, the
    /// folder stays in the settings for later, and the options of the patched versions are greyed out. Checked again
    /// when a folder is chosen with Browse.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesPatches), nameof(IsPatchedPatternEnabled))]
    private bool _applyPatches = true;

    /// <summary>Whether only the patched versions are written, not the original ROMs they replace.</summary>
    [ObservableProperty]
    private bool _patchOnly;

    /// <summary>
    /// Pattern of the folders of the patched versions, from the root of the destination; empty: next to their original
    /// ROM (<see cref="SortConfig.PatchedPattern"/>).
    /// </summary>
    [ObservableProperty]
    private string _patchedPattern = string.Empty;

    /// <summary>Whether a patch folder is given.</summary>
    public bool HasPatchDir => !string.IsNullOrWhiteSpace(PatchDir);

    /// <summary>
    /// Whether the run applies patches: a patch folder is given and <see cref="ApplyPatches"/> is checked
    /// (<see cref="SortConfig.UsesPatches"/>). The option to write the patched versions only is greyed out otherwise.
    /// </summary>
    public bool UsesPatches => ApplyPatches && HasPatchDir;

    /// <summary>
    /// Whether the pattern of the patched versions can be edited: only when patches are applied, since nothing patched
    /// is written otherwise. Greyed out, it keeps its value, and its tooltip says when it applies.
    /// </summary>
    public bool IsPatchedPatternEnabled => !IsRunning && UsesPatches;

    /// <summary>
    /// Whether the effective convention is MAME: the MAME files (CHD folder, categories, ratings) are then read, and the
    /// CHD folder checked against the destination. They are always shown, kept for the next MAME sort otherwise.
    /// </summary>
    public bool IsMameConvention => EffectiveConvention == NamingConvention.Mame;

    /// <summary>Category file of the MAME machines (catver.ini, catlist.ini, genre.ini); empty: none.</summary>
    [ObservableProperty]
    private string _mameCategoryFile = string.Empty;

    /// <summary>Rating file of the MAME machines (bestgames.ini); empty: none.</summary>
    [ObservableProperty]
    private string _mameRatingFile = string.Empty;

    /// <summary>Whether the variables of the MAME categories have a value: only for MAME machines.</summary>
    public bool AreMameVariablesApplicable => EffectiveConvention == NamingConvention.Mame;

    /// <summary>
    /// Whether the variables of TOSEC names have a value: the effective convention is TOSEC or not known yet. They have
    /// none in No-Intro and Redump names, nor for MAME.
    /// </summary>
    public bool AreTosecVariablesApplicable =>
        EffectiveConvention is NamingConvention.Auto or NamingConvention.Tosec || DatLot.Includes(NamingConvention.Tosec);

    /// <summary>What the selected transfer mode does, shown under the modes.</summary>
    [ObservableProperty]
    private string _transferModeHint;

    [ObservableProperty]
    private NamingConvention _selectedNamingConvention = NamingConvention.Auto;

    [ObservableProperty]
    private NamingConvention? _detectedDatConvention;

    /// <summary>
    /// Parent / clone relations of the chosen DAT: present as soon as its first games have a clone, otherwise known once
    /// the whole DAT is read. Set before <see cref="EffectiveConventionChanged"/> is raised.
    /// </summary>
    [ObservableProperty]
    private DatCloneRelations _datCloneRelations = DatCloneRelations.NoDat;

    // What the names of the files of the chosen DAT tell, once the whole DAT is read; null before, without a DAT, or for
    // a lot (its DATs are read by their headers only)
    private DatNameTraits? _datNameTraitsRead;

    /// <summary>
    /// What the names of the files of the chosen DAT tell the 1G1R criteria read from a name
    /// (<see cref="TiebreakApplicability.GetDatNameTraits"/>), once the whole DAT is read; <see langword="null"/> when not
    /// known. With <see cref="MatchChdByName"/>, a CHD keeps its own extension: the formats of the DAT are then not
    /// claimed. Set before <see cref="EffectiveConventionChanged"/> is raised.
    /// </summary>
    public DatNameTraits? DatNameTraits =>
        _datNameTraitsRead is { } traits && MatchChdByName ? traits with { HasOneMediaFormat = false } : _datNameTraitsRead;

    /// <summary>
    /// Mechanical machines of the chosen DAT, known once the whole DAT is read; <c>null</c> before, without a DAT, or
    /// when the DAT has none.
    /// </summary>
    [ObservableProperty]
    private MameDatSummary? _datMameSummary;

    /// <summary>
    /// Number of games of each category of the chosen DAT, and of its uncategorized games (<see cref="DatCategory.CountGames"/>),
    /// known once the whole DAT is read, without any category when it gives none; <c>null</c> before, without a DAT, or for
    /// a lot (its DATs are read by their headers only).
    /// </summary>
    [ObservableProperty]
    private DatCategoryCounts? _datCategoryCounts;

    [ObservableProperty]
    private string _conventionBadgeText = string.Empty;

    /// <summary>Theme tone of the convention badge: <c>Auto</c>, <c>Tosec</c>, <c>NoIntro</c> or <c>Redump</c>.</summary>
    [ObservableProperty]
    private string _conventionBadgeTone = "Auto";

    [ObservableProperty]
    private string _datFilePath = string.Empty;

    [ObservableProperty]
    private string _datInfoText;

    /// <summary>Theme tone of the DAT summary: <c>Neutral</c>, <c>Ok</c> or <c>Error</c>.</summary>
    [ObservableProperty]
    private string _datInfoTone = "Neutral";

    /// <summary>
    /// Whether a folder of DATs is being read for its DATs (<see cref="DatLot"/>): the simulation and the sort wait for
    /// its end, since the DATs of the lot and their boxes are not known yet. The DAT can still be changed, which drops
    /// the read; a single DAT, read for its summary only, never sets it.
    /// </summary>
    [ObservableProperty]
    private bool _isReadingDatFolder;

    /// <summary>DATs of the folder read so far (<see cref="IsReadingDatFolder"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatFolderReadText))]
    [NotifyPropertyChangedFor(nameof(IsDatFolderReadCountKnown))]
    private int _datFolderReadCount;

    /// <summary>DATs of the folder being read, 0 while the folder is listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatFolderReadText))]
    [NotifyPropertyChangedFor(nameof(IsDatFolderReadCountKnown))]
    private int _datFolderReadTotal;

    /// <summary>Whether the number of DATs of the folder is known: until then, the progress bar runs without a value.</summary>
    public bool IsDatFolderReadCountKnown => DatFolderReadTotal > 0;

    /// <summary>The DATs read out of the DATs of the folder, next to the progress bar; empty while the folder is listed.</summary>
    public string DatFolderReadText => DatFolderReadTotal > 0
        ? _localization.Tr("tab1.dat_folder_read_count", ("read", DatFolderReadCount), ("total", DatFolderReadTotal))
        : string.Empty;

    [ObservableProperty]
    private string _sourceDir = string.Empty;

    /// <summary>
    /// Sources after the first one (<see cref="SortSettings.ExtraSourceDirs"/>), in their order; replaced as a whole on
    /// each change. With them, the Collection step shows the list of all the sources (<see cref="SourceRows"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSeveralSources))]
    private IReadOnlyList<string> _extraSourceDirs = [];

    /// <summary>
    /// Lines of the list of the sources, the first one included, once the sort has several: the list takes the place of
    /// the field of the source, and its height is bounded whatever their number.
    /// </summary>
    public ObservableCollection<SourceRowViewModel> SourceRows { get; } = [];

    /// <summary>Whether the sort has several sources: the Collection step then shows them as a list.</summary>
    public bool HasSeveralSources => ExtraSourceDirs.Count > 0;

    /// <summary>
    /// The source Browse and the cross of the field act on: the source of a sort of one (the text of its field), or the
    /// line selected in the list of several (the first source when none is).
    /// </summary>
    public string SourceField
    {
        get => HasSeveralSources && SelectedSourceRow is { } row ? row.Path : SourceDir;
        set
        {
            if (HasSeveralSources && SelectedSourceRow is { } row)
            {
                var sources = SourceFields();
                if (row.Index < sources.Count && sources[row.Index] != value)
                {
                    // An emptied line stays in the list (marked), so that typing another folder does not drop it
                    sources[row.Index] = value;
                    SetSources(sources, changesTheSources: true, selectedIndex: row.Index);
                }

                return;
            }

            SourceDir = value;
        }
    }

    // Set while the list is rebuilt: its lines are cleared first, which briefly unselects the line the field shows
    private bool _rebuildingSourceRows;

    partial void OnSelectedSourceRowChanged(SourceRowViewModel? value)
    {
        if (!_rebuildingSourceRows)
        {
            // Another line selected ends the edit of the line edited in place
            if (_editingSourceRow is { } editing && editing != value)
            {
                CommitSourceEdit(editing);
            }

            OnPropertyChanged(nameof(SourceField));
        }
    }

    /// <summary>
    /// The line whose path is edited in place, if any: its edit ends however the focus leaves it (Enter, Escape, another
    /// line selected, the focus gone from the list, <see cref="CommitPendingSourceEdit"/>), so that no line stays a field.
    /// </summary>
    private SourceRowViewModel? _editingSourceRow;

    /// <summary>Every source as the fields give it, first one first, without the empty ones.</summary>
    public IReadOnlyList<string> Sources => SortSettingsSerializer.NormalizeSourceDirs([SourceDir, .. ExtraSourceDirs]);

    /// <summary>Line of the list the buttons and the keys act on.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveSelectedSourceUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveSelectedSourceDownCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedSourceCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditSelectedSourceCommand))]
    private SourceRowViewModel? _selectedSourceRow;

    partial void OnExtraSourceDirsChanged(IReadOnlyList<string> value) => RebuildSourceRows();

    partial void OnIsRecursiveChanged(bool value) => RebuildSourceRows();

    /// <summary>
    /// Shows the sources in the list, each with what the sort would refuse about it, and selects the line at
    /// <paramref name="selectedIndex"/> (the line that was selected, by default, or the first one): a line is always
    /// selected, the one the field above the list shows.
    /// </summary>
    private void RebuildSourceRows(int? selectedIndex = null)
    {
        var selected = selectedIndex ?? SelectedSourceRow?.Index ?? 0;
        // The lines are made again, none of them edited
        _editingSourceRow = null;
        _rebuildingSourceRows = true;
        try
        {
            SourceRows.Clear();
            if (!HasSeveralSources)
            {
                SelectedSourceRow = null;
                return;
            }

            var sources = SourceFields();
            for (var index = 0; index < sources.Count; index++)
            {
                SourceRows.Add(new SourceRowViewModel(index, sources[index], ProblemOf(sources, index)));
            }

            SelectedSourceRow = SourceRows[Math.Clamp(selected, 0, SourceRows.Count - 1)];
        }
        finally
        {
            _rebuildingSourceRows = false;
            OnPropertyChanged(nameof(SourceField));
        }
    }

    /// <summary>
    /// Whether a source exists, for the marks of the list: replaced by the screenshots of the guide, whose sample folders
    /// do not exist on the machine that takes them.
    /// </summary>
    internal Func<string, bool> SourceExists { get; set; } = Directory.Exists;

    // What the sort would refuse about a source: missing, then the same as another one or inside it
    private string? ProblemOf(IReadOnlyList<string> sources, int index)
    {
        var source = sources[index];
        if (string.IsNullOrWhiteSpace(source) || !SourceExists(source))
        {
            return _localization.Tr("log.source_dir_not_found", ("path", source));
        }

        for (var other = 0; other < sources.Count; other++)
        {
            if (other != index && SortConfigValidator.GetSourcesError([sources[Math.Min(index, other)], sources[Math.Max(index, other)]], IsRecursive) is { } error)
            {
                return _localization.Format(error);
            }
        }

        return null;
    }

    // Every source as the fields hold them, the first field included even when empty
    private List<string> SourceFields() => [SourceDir, .. ExtraSourceDirs];

    /// <summary>
    /// Shows <paramref name="sources"/>: the first one as the source of a sort of one, all of them in the list otherwise.
    /// A change of the sources themselves (<paramref name="changesTheSources"/>, not their order) is a change of source by
    /// the user. The line at <paramref name="selectedIndex"/> is selected afterwards.
    /// </summary>
    private void SetSources(IReadOnlyList<string> sources, bool changesTheSources, int? selectedIndex = null)
    {
        var suppressed = _suppressSourceDirChangeReset;
        _suppressSourceDirChangeReset = true;
        try
        {
            SourceDir = sources.Count > 0 ? sources[0] : string.Empty;
            ExtraSourceDirs = sources.Skip(1).ToList();
        }
        finally
        {
            _suppressSourceDirChangeReset = suppressed;
        }

        RebuildSourceRows(selectedIndex);
        if (changesTheSources && !suppressed)
        {
            SourceDirChangedByUser?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool CanMoveSelectedSourceUp() => SelectedSourceRow is { Index: > 0 };

    private bool CanMoveSelectedSourceDown() => SelectedSourceRow is { } row && row.Index < SourceRows.Count - 1;

    private bool HasSelectedSource() => SelectedSourceRow is not null;

    /// <summary>Puts the selected source before the previous one, which stays selected.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveSelectedSourceUp))]
    public void MoveSelectedSourceUp() => MoveSelectedSource(-1);

    [RelayCommand(CanExecute = nameof(CanMoveSelectedSourceDown))]
    public void MoveSelectedSourceDown() => MoveSelectedSource(1);

    private void MoveSelectedSource(int offset)
    {
        if (SelectedSourceRow is not { } row)
        {
            return;
        }

        var sources = SourceFields();
        var target = row.Index + offset;
        if (target < 0 || target >= sources.Count)
        {
            return;
        }

        (sources[row.Index], sources[target]) = (sources[target], sources[row.Index]);
        SetSources(sources, changesTheSources: false, selectedIndex: target);
    }

    /// <summary>Removes the selected source; the next one, or the last, is selected. With one source left, the list gives way to the field.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedSource))]
    public void RemoveSelectedSource()
    {
        if (SelectedSourceRow is { } row)
        {
            RemoveSource(row.Index);
        }
    }

    private void RemoveSource(int index)
    {
        var sources = SourceFields();
        if (index < 0 || index >= sources.Count)
        {
            return;
        }

        sources.RemoveAt(index);
        SetSources(sources, changesTheSources: true, selectedIndex: Math.Min(index, sources.Count - 1));
    }

    /// <summary>Chooses another folder for the selected source, in a folder picker that opens on it.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedSource))]
    public async Task EditSelectedSourceAsync()
    {
        if (SelectedSourceRow is not { } row)
        {
            return;
        }

        var folder = await _dialogService.PickFolderAsync(_localization.Tr("dialog.edit_source_title"), row.Path);
        var sources = SourceFields();
        if (string.IsNullOrEmpty(folder) || row.Index >= sources.Count || folder == sources[row.Index])
        {
            return;
        }

        sources[row.Index] = folder;
        SetSources(sources, changesTheSources: true, selectedIndex: row.Index);
    }

    /// <summary>
    /// Raised when the path of a line starts to be edited in place, so that the window gives the focus to its field.
    /// </summary>
    public event EventHandler<SourceRowViewModel>? SourceEditStarted;

    /// <summary>
    /// Edits the path of the selected line in place (F2, Enter, double click, context menu): its field starts with its
    /// folder. A line already edited keeps what was typed.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelectedSource))]
    public void BeginEditSelectedSource()
    {
        if (SelectedSourceRow is not { } row || row.IsEditing)
        {
            return;
        }

        if (_editingSourceRow is { } other)
        {
            CommitSourceEdit(other);
        }

        row.EditText = row.Path;
        row.IsEditing = true;
        _editingSourceRow = row;
        SourceEditStarted?.Invoke(this, row);
    }

    /// <summary>
    /// Ends the edit of the line edited in place, if any, keeping its path (the focus gone from the list, even when its
    /// field never had it).
    /// </summary>
    public void CommitPendingSourceEdit()
    {
        if (_editingSourceRow is { } row)
        {
            CommitSourceEdit(row);
        }
    }

    /// <summary>
    /// Ends the edit of <paramref name="row"/> (Enter, or the focus gone elsewhere): the path typed, without the spaces and
    /// quotes that a copied path may carry, becomes its folder. An empty path changes nothing.
    /// </summary>
    public void CommitSourceEdit(SourceRowViewModel row)
    {
        if (!row.IsEditing)
        {
            return;
        }

        EndSourceEdit(row);
        var folder = CleanPath(row.EditText);
        var sources = SourceFields();
        if (folder.Length == 0 || row.Index >= sources.Count || folder == sources[row.Index])
        {
            return;
        }

        sources[row.Index] = folder;
        SetSources(sources, changesTheSources: true, selectedIndex: row.Index);
    }

    /// <summary>Ends the edit of <paramref name="row"/> without changing its folder (Escape).</summary>
    public void CancelSourceEdit(SourceRowViewModel row) => EndSourceEdit(row);

    private void EndSourceEdit(SourceRowViewModel row)
    {
        row.IsEditing = false;
        if (_editingSourceRow == row)
        {
            _editingSourceRow = null;
        }
    }

    // A path as copied: "Copy as path" of the Windows explorer puts it between quotes
    private static string CleanPath(string? text) => (text ?? string.Empty).Trim().Trim('"').Trim();

    /// <summary>
    /// Folders given by a text pasted in the list of the sources: one per line, without the spaces and quotes of a copied
    /// path, full paths only (a text that is no path adds nothing).
    /// </summary>
    public static IReadOnlyList<string> PathsFromText(string? text) =>
        (text ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(CleanPath)
            .Where(path => path.Length > 0 && Path.IsPathFullyQualified(path))
            .ToList();

    /// <summary>Adds sources after the others, chosen in a folder picker that takes several folders.</summary>
    [RelayCommand]
    public async Task AddSourceAsync()
    {
        var startDir = SourceFields().LastOrDefault(s => !string.IsNullOrWhiteSpace(s))?.Trim() ?? string.Empty;
        AddSources(await _dialogService.PickFoldersAsync(_localization.Tr("dialog.add_source_title"), startDir));
    }

    /// <summary>
    /// Adds <paramref name="folders"/> after the sources (chosen in the picker, or dropped on the Source card), leaving out
    /// those already given; the first one becomes the source when there is none. The last one added is selected.
    /// </summary>
    public void AddSources(IEnumerable<string> folders)
    {
        var sources = SortSettingsSerializer.NormalizeSourceDirs(SourceFields());
        var added = 0;
        foreach (var folder in folders)
        {
            if (!string.IsNullOrWhiteSpace(folder)
                && !sources.Any(s => SortConfigValidator.GetPathOverlap(s, folder, recursive: false) == PathOverlap.Identical))
            {
                sources.Add(folder);
                added++;
            }
        }

        if (added > 0)
        {
            SetSources(sources, changesTheSources: true, selectedIndex: sources.Count - 1);
        }
    }

    [ObservableProperty]
    private string _destinationDir = string.Empty;

    [ObservableProperty]
    private bool _isRecursive = true;

    [ObservableProperty]
    private bool _scanArchives = true;

    [ObservableProperty]
    private bool _appendToDestination;

    /// <summary>Number of files hashed at once, or <see cref="SortConfig.AutoHashingParallelism"/>.</summary>
    [ObservableProperty]
    private int _hashingParallelism = 1;

    /// <summary>Whether the SHA-1 provided by the DAT is checked for the files identified by CRC32.</summary>
    [ObservableProperty]
    private bool _verifySha1;

    /// <summary>Whether the data of every archive member is checked against the CRC32 its archive records.</summary>
    [ObservableProperty]
    private bool _verifyArchiveContents;

    /// <summary>Whether a CHD is matched with the DAT game of the same name when the DAT describes tracks (Redump).</summary>
    [ObservableProperty]
    private bool _matchChdByName;

    /// <summary>Whether a folder of DATs is read with its subfolders.</summary>
    [ObservableProperty]
    private bool _datRecursive;

    /// <summary>Header names of the DATs of a lot left out of the sort; replaced as a whole on each change.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _excludedDats = [];

    /// <summary>Whether each DAT of a lot gets a folder of its own in the destination.</summary>
    [ObservableProperty]
    private bool _folderPerDat = true;

    /// <summary>Whether the folder of each DAT of a lot is placed under the folders of its path.</summary>
    [ObservableProperty]
    private bool _datFolderMirror;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTransferCopy))]
    [NotifyPropertyChangedFor(nameof(IsTransferMove))]
    [NotifyPropertyChangedFor(nameof(IsTransferHardLink))]
    [NotifyPropertyChangedFor(nameof(IsTransferSymbolicLink))]
    [NotifyPropertyChangedFor(nameof(IsTransferZip))]
    [NotifyPropertyChangedFor(nameof(CanPreserveArchives))]
    private TransferMode _selectedTransferMode = TransferMode.Copy;

    partial void OnSelectedTransferModeChanged(TransferMode value) => TransferModeHint = TransferModeHintFor(value);

    public bool IsTransferCopy
    {
        get => SelectedTransferMode == TransferMode.Copy;
        set { if (value) SelectedTransferMode = TransferMode.Copy; }
    }

    public bool IsTransferMove
    {
        get => SelectedTransferMode == TransferMode.Move;
        set { if (value) SelectedTransferMode = TransferMode.Move; }
    }

    public bool IsTransferHardLink
    {
        get => SelectedTransferMode == TransferMode.HardLink;
        set { if (value) SelectedTransferMode = TransferMode.HardLink; }
    }

    public bool IsTransferSymbolicLink
    {
        get => SelectedTransferMode == TransferMode.SymbolicLink;
        set { if (value) SelectedTransferMode = TransferMode.SymbolicLink; }
    }

    public bool IsTransferZip
    {
        get => SelectedTransferMode == TransferMode.Zip;
        set { if (value) SelectedTransferMode = TransferMode.Zip; }
    }

    public bool CanPreserveArchives => SelectedTransferMode != TransferMode.Zip;

    [ObservableProperty]
    private CollisionMode _selectedCollisionMode = CollisionMode.Rename;

    [ObservableProperty]
    private bool _verifyCopies;

    [ObservableProperty]
    private bool _preserveArchives;

    /// <summary>Whether the sort writes the non-conforming files in <c>_unmatched</c> of the destination.</summary>
    [ObservableProperty]
    private bool _isolateUnmatched = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPatternEditingEnabled))]
    [NotifyPropertyChangedFor(nameof(IsPatternLayout))]
    [NotifyPropertyChangedFor(nameof(IsRootLayout))]
    private bool _flatDestination;

    /// <summary>
    /// Choices of the organization of the destination, as radio buttons: folders from the pattern, or everything at the
    /// root (<see cref="FlatDestination"/>, saved apart from the pattern). Setting false is ignored, as the other choice
    /// sets it.
    /// </summary>
    public bool IsPatternLayout
    {
        get => !FlatDestination;
        set
        {
            if (value)
            {
                FlatDestination = false;
            }
        }
    }

    public bool IsRootLayout
    {
        get => FlatDestination;
        set
        {
            if (value)
            {
                FlatDestination = true;
            }
        }
    }

    [ObservableProperty]
    private string _pattern = DefaultPattern;

    [ObservableProperty]
    private bool _restoreArticles = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsM3uPlacementEnabled))]
    private bool _subfolderMultidisk = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsM3uPlacementEnabled))]
    private bool _generateM3u;

    [ObservableProperty]
    private M3uPlacementMode _selectedM3uPlacement = M3uPlacementMode.Parent;

    /// <summary>Every game on a disc image in a folder of its own (<see cref="SortConfig.FolderPerDiscGame"/>).</summary>
    [ObservableProperty]
    private bool _folderPerDiscGame;

    /// <summary>Frontend the destination is organized for (<see cref="SortConfig.Frontend"/>).</summary>
    [ObservableProperty]
    private FrontendTarget _frontend;

    /// <summary>1G1R across the DATs of a lot that the frontend gathers in the folder of a platform (<see cref="SortConfig.OneGameOneRomPerPlatform"/>).</summary>
    [ObservableProperty]
    private bool _oneGameOneRomPerPlatform;

    public bool IsPatternEditingEnabled => !IsRunning && !FlatDestination;
    public bool IsM3uPlacementEnabled => !IsRunning && GenerateM3u && SubfolderMultidisk;

    protected override void OnRunningStateChanged()
    {
        OnPropertyChanged(nameof(IsPatternEditingEnabled));
        OnPropertyChanged(nameof(IsPatchedPatternEnabled));
        OnPropertyChanged(nameof(IsM3uPlacementEnabled));
    }

    partial void OnSelectedNamingConventionChanged(NamingConvention value) => UpdateEffectiveConvention();

    // A CHD matched by its name keeps its own extension: the 1G1R criteria of the formats are greyed out again, or no more
    partial void OnMatchChdByNameChanged(bool value)
    {
        if (_datNameTraitsRead is not null)
        {
            UpdateEffectiveConvention();
        }
    }

    partial void OnDatFilePathChanged(string value)
    {
        OnPropertyChanged(nameof(IsDatFolder));
        HoldsSeveralDats = _datService.HoldsSeveralDats(value.Trim());
        UpdateDatStatusInfo(value);
        UpdatePatternVariables();
    }

    // The mirror only acts with a folder per DAT, as {dat_folder}
    partial void OnFolderPerDatChanged(bool value)
    {
        OnPropertyChanged(nameof(IsDatFolderMirrorEnabled));
        UpdatePatternVariables();
    }

    /// <summary>
    /// Whether the folders of the DATs may be mirrored: a folder or an archive of DATs, each with a folder of its own,
    /// without a frontend, whose folder of the platform takes the place of these folders.
    /// </summary>
    public bool IsDatFolderMirrorEnabled => HoldsSeveralDats && FolderPerDat && Frontend == FrontendTarget.None;

    /// <summary>Whether each DAT of a lot may have a folder of its own: a lot, without a frontend.</summary>
    public bool IsFolderPerDatEnabled => HoldsSeveralDats && Frontend == FrontendTarget.None;

    /// <summary>Whether the 1G1R may decide between the DATs of a platform: a lot, with a frontend that gathers them.</summary>
    public bool IsOneGameOneRomPerPlatformEnabled => HoldsSeveralDats && Frontend != FrontendTarget.None;

    /// <summary>Tooltip of « A folder per DAT », which says why it has no effect with a frontend.</summary>
    public string FolderPerDatTooltip => _localization.Tr(Frontend == FrontendTarget.None
        ? "tab1.tooltip_folder_per_dat"
        : "tab1.tooltip_folder_per_dat_frontend");

    /// <summary>Tooltip of « Mirror the folders of the DATs », which says why it has no effect with a frontend.</summary>
    public string DatFolderMirrorTooltip => _localization.Tr(Frontend == FrontendTarget.None
        ? "tab1.tooltip_dat_folder_mirror"
        : "tab1.tooltip_folder_per_dat_frontend");

    // A frontend puts each DAT under the folder of its platform: the folders of the DATs no longer apply, {dat_folder}
    // gives that folder, and the window of the lot shows it. Chosen by the user, it offers its recommended settings
    partial void OnFrontendChanged(FrontendTarget value)
    {
        OnPropertyChanged(nameof(IsFolderPerDatEnabled));
        OnPropertyChanged(nameof(IsDatFolderMirrorEnabled));
        OnPropertyChanged(nameof(IsOneGameOneRomPerPlatformEnabled));
        OnPropertyChanged(nameof(FolderPerDatTooltip));
        OnPropertyChanged(nameof(DatFolderMirrorTooltip));
        UpdatePatternVariables();
        DatLot.ShowFrontend(value);
        if (!_readingSettings)
        {
            RecommendationTask = OfferRecommendedSettingsAsync(value);
        }
    }

    // A configuration or a profile being read: its frontend comes with its own settings, which are not questioned
    private bool _readingSettings;

    /// <summary>The offer of the recommended settings of the last frontend chosen by the user (for the tests).</summary>
    internal Task RecommendationTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Offers the output settings <paramref name="frontend"/> reads best (<see cref="FrontendRecommendation.For"/>),
    /// listing those that would change; nothing when none would. Accepted, they are applied; refused, the frontend stays
    /// chosen with the settings as they are. The pattern, the filters and the transfer mode are never touched.
    /// </summary>
    private async Task OfferRecommendedSettingsAsync(FrontendTarget frontend)
    {
        if (FrontendRecommendation.For(frontend) is not { } recommended)
        {
            return;
        }

        var on = _localization.Tr("dialog.frontend_settings_on");
        var off = _localization.Tr("dialog.frontend_settings_off");
        var changes = new List<string>();
        void Change(string settingKey, string value) =>
            changes.Add(_localization.Tr("dialog.frontend_settings_change", ("setting", _localization.Tr(settingKey)), ("value", value)));

        if (recommended.FlatDestination is { } flat && flat != FlatDestination)
        {
            Change("tab1.lbl_layout", _localization.Tr(flat ? "tab1.chk_flat_destination" : "tab1.layout_pattern"));
        }

        if (recommended.SubfolderMultidisk != SubfolderMultidisk)
        {
            Change("tab1.chk_subfolder_multidisk", recommended.SubfolderMultidisk ? on : off);
        }

        if (recommended.GenerateM3u != GenerateM3u)
        {
            Change("tab1.chk_generate_m3u", recommended.GenerateM3u ? on : off);
        }

        // The placement only acts on playlists of games in a subfolder
        var placementApplies = recommended.GenerateM3u && recommended.SubfolderMultidisk;
        if (placementApplies && recommended.M3uPlacement is { } placement && placement != SelectedM3uPlacement)
        {
            Change("tab1.lbl_m3u_placement", M3uPlacementOptions.First(o => o.Value == placement).Label);
        }

        if (recommended.FolderPerDiscGame != FolderPerDiscGame)
        {
            Change("tab1.chk_folder_per_disc_game", recommended.FolderPerDiscGame ? on : off);
        }

        if (changes.Count == 0)
        {
            return;
        }

        var accepted = await _dialogService.ShowConfirmationAsync(
            _localization.Tr("dialog.frontend_settings_title", ("frontend", frontend.DisplayName())),
            _localization.Tr("dialog.frontend_settings_message", ("frontend", frontend.DisplayName()), ("changes", string.Join(Environment.NewLine, changes))));

        // The user may have chosen another frontend while the question was shown
        if (!accepted || Frontend != frontend)
        {
            return;
        }

        if (recommended.FlatDestination is { } flatDestination)
        {
            FlatDestination = flatDestination;
        }

        SubfolderMultidisk = recommended.SubfolderMultidisk;
        GenerateM3u = recommended.GenerateM3u;
        if (placementApplies && recommended.M3uPlacement is { } m3uPlacement)
        {
            SelectedM3uPlacement = m3uPlacement;
        }

        FolderPerDiscGame = recommended.FolderPerDiscGame;
    }

    // The subfolders change the DATs of the lot
    partial void OnDatRecursiveChanged(bool value)
    {
        if (IsDatFolder)
        {
            UpdateDatStatusInfo(DatFilePath);
        }
    }

    // A configuration or a profile loaded checks the DATs it names
    partial void OnExcludedDatsChanged(IReadOnlyList<string> value)
    {
        if (!_syncingLot && DatLot.IsLot)
        {
            DatLot.ApplyExcluded(value);
            ShowLotInfo();
        }
    }

    partial void OnSourceDirChanged(string value)
    {
        // The first line of the list, when the sort has several sources (the rebuild refreshes the field)
        if (HasSeveralSources)
        {
            RebuildSourceRows();
        }
        else
        {
            OnPropertyChanged(nameof(SourceField));
        }

        if (!_suppressSourceDirChangeReset)
        {
            SourceDirChangedByUser?.Invoke(this, EventArgs.Empty);
        }
    }


    // =========================================================================
    // Commands: file and folder pickers
    // =========================================================================

    // The folder of the field: the source of a sort of one, or the selected line of the list of several. The picker
    // takes several folders, which replace that source (ReplaceFieldSource)
    [RelayCommand]
    public async Task BrowseSourceAsync()
    {
        var startDir = SourceField?.Trim() ?? string.Empty;
        ReplaceFieldSource(await _dialogService.PickFoldersAsync(_localization.Tr("dialog.browse_source_title"), startDir));
    }

    /// <summary>
    /// Gives the source of the field (<see cref="SourceField"/>) the folders chosen by Browse: one folder becomes its
    /// folder; several take its place and rank, in their order, leaving out those already given by another source and
    /// the repeated ones. The first of them is then selected. Nothing changes when none is chosen, or when all the folders
    /// chosen are already sources.
    /// </summary>
    public void ReplaceFieldSource(IReadOnlyList<string> folders)
    {
        var chosen = folders.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        if (chosen.Count == 1)
        {
            SourceField = chosen[0];
            return;
        }

        var sources = SourceFields();
        var index = HasSeveralSources ? SelectedSourceRow?.Index ?? 0 : 0;
        if (chosen.Count == 0 || index >= sources.Count)
        {
            return;
        }

        sources.RemoveAt(index);
        var added = new List<string>();
        foreach (var folder in chosen)
        {
            if (!sources.Concat(added).Any(s => !string.IsNullOrWhiteSpace(s)
                && SortConfigValidator.GetPathOverlap(s, folder, recursive: false) == PathOverlap.Identical))
            {
                added.Add(folder);
            }
        }

        if (added.Count > 0)
        {
            sources.InsertRange(index, added);
            SetSources(sources, changesTheSources: true, selectedIndex: index);
        }
    }

    [RelayCommand]
    public async Task BrowseChdDirAsync()
    {
        var startDir = ChdDir?.Trim() ?? string.Empty;
        var folder = await _dialogService.PickFolderAsync(_localization.Tr("dialog.browse_chd_title"), startDir);
        if (!string.IsNullOrEmpty(folder))
        {
            ChdDir = folder;
        }
    }

    [RelayCommand]
    public async Task BrowsePatchDirAsync()
    {
        var startDir = PatchDir?.Trim() ?? string.Empty;
        var folder = await _dialogService.PickFolderAsync(_localization.Tr("dialog.browse_patch_title"), startDir);
        if (!string.IsNullOrEmpty(folder))
        {
            // Choosing a folder of patches asks for them
            PatchDir = folder;
            ApplyPatches = true;
        }
    }

    [RelayCommand]
    public async Task BrowseMameCategoryFileAsync()
    {
        var current = MameCategoryFile?.Trim() ?? string.Empty;
        var startDir = string.IsNullOrEmpty(current) ? string.Empty : Path.GetDirectoryName(current) ?? string.Empty;
        FileDialogFilter[] filters =
        [
            new(_localization.Tr("dialog.browse_categories_filter"), ["ini"]),
            FileDialogFilter.AllFiles(_localization)
        ];

        var file = await _dialogService.PickOpenFileAsync(_localization.Tr("dialog.browse_categories_title"), filters, startDir);
        if (!string.IsNullOrEmpty(file))
        {
            MameCategoryFile = file;
        }
    }

    [RelayCommand]
    public async Task BrowseMameRatingFileAsync()
    {
        var current = MameRatingFile?.Trim() ?? string.Empty;
        var startDir = string.IsNullOrEmpty(current) ? string.Empty : Path.GetDirectoryName(current) ?? string.Empty;
        FileDialogFilter[] filters =
        [
            new(_localization.Tr("dialog.browse_ratings_filter"), ["ini"]),
            FileDialogFilter.AllFiles(_localization)
        ];

        var file = await _dialogService.PickOpenFileAsync(_localization.Tr("dialog.browse_ratings_title"), filters, startDir);
        if (!string.IsNullOrEmpty(file))
        {
            MameRatingFile = file;
        }
    }

    [RelayCommand]
    public async Task BrowseDestinationAsync()
    {
        var startDir = DestinationDir?.Trim() ?? string.Empty;
        var folder = await _dialogService.PickFolderAsync(_localization.Tr("dialog.browse_dest_title"), startDir);
        if (!string.IsNullOrEmpty(folder))
        {
            DestinationDir = folder;
        }
    }

    [RelayCommand]
    public async Task BrowseDatAsync()
    {
        var currentPath = DatFilePath?.Trim() ?? string.Empty;
        var startDir = string.Empty;
        if (!string.IsNullOrEmpty(currentPath))
        {
            if (Directory.Exists(currentPath))
            {
                startDir = currentPath;
            }
            else
            {
                var parent = Path.GetDirectoryName(currentPath);
                startDir = !string.IsNullOrEmpty(parent) ? parent : currentPath;
            }
        }

        FileDialogFilter[] filters =
        [
            new(_localization.Tr("dialog.browse_dat_filter"), DatFileExtensions),
            FileDialogFilter.AllFiles(_localization)
        ];

        var file = await _dialogService.PickOpenFileAsync(_localization.Tr("dialog.browse_dat_title"), filters, startDir);
        if (string.IsNullOrEmpty(file) || file == DatFilePath)
        {
            return;
        }

        // A new archive of several DATs is a lot, whose DATs open to check once read, as for a folder
        await BrowseToDatAsync(file);
    }

    /// <summary>
    /// Chooses a folder of DATs: a lot of No-Intro, Redump or TOSEC DATs, or the DATs of several MAME software lists,
    /// sorted together. A new lot opens its DATs to check, once read, all of them unchecked (not the same folder chosen
    /// again, nor a lot a configuration, a profile or the subfolders option reads, which keep their boxes).
    /// </summary>
    [RelayCommand]
    public async Task BrowseDatFolderAsync()
    {
        var currentPath = DatFilePath?.Trim() ?? string.Empty;
        var startDir = Directory.Exists(currentPath) ? currentPath : Path.GetDirectoryName(currentPath) ?? string.Empty;
        var folder = await _dialogService.PickFolderAsync(_localization.Tr("dialog.browse_dat_folder_title"), startDir);
        if (string.IsNullOrEmpty(folder) || folder == DatFilePath)
        {
            return;
        }

        await BrowseToDatAsync(folder);
    }

    /// <summary>Extensions of the files the DAT field takes: a DAT, or an archive of one DAT or of a lot.</summary>
    private static readonly string[] DatFileExtensions = ["dat", "xml", "zip", "7z", "rar"];

    /// <summary>
    /// Whether <paramref name="path"/>, dropped on the DAT card, can be its DAT: a folder of DATs, or a file with the
    /// extension of a DAT or of an archive (as the file picker of the DAT offers them).
    /// </summary>
    public static bool CanBeDat(string path) =>
        Directory.Exists(path)
        || (File.Exists(path) && DatFileExtensions.Contains(Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Takes a DAT, an archive or a folder of DATs dropped on the DAT card, as if chosen by Browse: a new lot opens its
    /// DATs to check once read.
    /// </summary>
    public async Task DropDatAsync(string path)
    {
        if (CanBeDat(path) && path != DatFilePath)
        {
            await BrowseToDatAsync(path);
        }
    }

    // A DAT browsed to is being read: its lot opens below, not at the end of its read (LoadDatFolderAsync)
    private bool _browsingToDat;

    /// <summary>
    /// Reads the DAT the user just browsed to; a lot then opens its DATs, none of them checked: a pack holds hundreds of
    /// DATs, of which the user picks those to sort with. Cancel leaves them unchecked, as they were at the opening.
    /// </summary>
    private async Task BrowseToDatAsync(string path)
    {
        _browsingToDat = true;
        try
        {
            DatFilePath = path;
            await DatLoadTask;
        }
        finally
        {
            _browsingToDat = false;
        }

        if (DatLot.IsLot && DatFilePath == path)
        {
            ExcludedDats = DatLot.Entries.Select(e => e.Name).ToList();
            await ChooseLotDatsAsync();
        }
    }

    /// <summary>
    /// Shows the DATs of the lot to check, all of them (no search, no choice of the DATs shown). The boxes change the
    /// lot at once; Cancel puts back the DATs left out at the opening.
    /// </summary>
    [RelayCommand]
    public async Task ChooseLotDatsAsync()
    {
        if (!DatLot.IsLot)
        {
            return;
        }

        var excludedAtOpening = ExcludedDats;
        DatLot.ShowEverything();
        if (!await _dialogService.ShowDatLotAsync(DatLot))
        {
            // The same list when nothing changed: no change, so no notification
            ExcludedDats = excludedAtOpening;
        }
    }

    // Clearing a field is the same as emptying it by hand: every effect of the change follows (for the source, a change
    // by the user, which forgets the manual 1G1R choices)

    [RelayCommand]
    public void ClearDat()
    {
        DatFilePath = string.Empty;
    }

    // With several sources, the cross of the field removes the line it shows (the first one when none is selected)
    [RelayCommand]
    public void ClearSource()
    {
        if (HasSeveralSources)
        {
            RemoveSource(SelectedSourceRow?.Index ?? 0);
            return;
        }

        SourceDir = string.Empty;
    }

    [RelayCommand]
    public void ClearDestination() => DestinationDir = string.Empty;

    [RelayCommand]
    public void ClearChdDir() => ChdDir = string.Empty;

    [RelayCommand]
    public void ClearPatchDir() => PatchDir = string.Empty;

    [RelayCommand]
    public void ClearMameCategoryFile() => MameCategoryFile = string.Empty;

    [RelayCommand]
    public void ClearMameRatingFile() => MameRatingFile = string.Empty;

    // =========================================================================
    // Commands: pattern templates and variables
    // =========================================================================

    [RelayCommand]
    public void ResetPattern() => ApplyPreset(DefaultPattern);

    [RelayCommand]
    public void PresetNoIntroRegion() => ApplyPreset(NoIntroRegionPattern);

    [RelayCommand]
    public void PresetNoIntroLetter() => ApplyPreset(NoIntroLetterPattern);

    [RelayCommand]
    public void PresetAmigaChipset() => ApplyPreset(AmigaChipsetPattern);

    /// <summary>
    /// Applies a preset pattern, which leaves the output at the root of the destination. The option "At the root"
    /// is <see cref="FlatDestination"/>: it disables the pattern without clearing it, since both are saved apart.
    /// </summary>
    private void ApplyPreset(string pattern)
    {
        FlatDestination = false;
        Pattern = pattern;
        PatternCaretIndex = -1;
    }

    /// <summary>
    /// Inserts a variable or segment directly at the end of the <see cref="Pattern"/> mask.
    /// </summary>
    public void InsertVariable(string variable)
    {
        if (string.IsNullOrEmpty(variable))
        {
            return;
        }

        Pattern = $"{Pattern}{variable}";
    }

    /// <summary>
    /// Inserts a variable at the caret of the pattern field (<see cref="PatternCaretIndex"/>), and places the caret
    /// after it. Without a caret placed by the user, the variable becomes a new folder at the end of the pattern.
    /// </summary>
    public void InsertVariableAtCaret(string tag)
    {
        if (string.IsNullOrEmpty(tag) || !IsPatternEditingEnabled)
        {
            return;
        }

        (Pattern, PatternCaretIndex) = InsertAtCaret(Pattern, PatternCaretIndex, tag);
    }

    /// <summary>
    /// Inserts a variable at the caret of the field of the pattern of the patched versions
    /// (<see cref="PatchedPatternCaretIndex"/>), as <see cref="InsertVariableAtCaret"/> does in the main pattern.
    /// </summary>
    public void InsertPatchedVariableAtCaret(string tag)
    {
        if (string.IsNullOrEmpty(tag) || !IsPatchedPatternEnabled)
        {
            return;
        }

        (PatchedPattern, PatchedPatternCaretIndex) = InsertAtCaret(PatchedPattern, PatchedPatternCaretIndex, tag);
    }

    /// <summary>
    /// A pattern with <paramref name="tag"/> inserted at <paramref name="caret"/>, and the caret after it; without a caret
    /// in the pattern, the tag becomes a new folder at its end.
    /// </summary>
    private static (string Pattern, int Caret) InsertAtCaret(string? pattern, int caret, string tag)
    {
        var current = pattern ?? string.Empty;
        if (caret < 0 || caret > current.Length)
        {
            var prefix = current.Length == 0 || current.EndsWith('/') ? current : $"{current}/";
            return ($"{prefix}{tag}/", prefix.Length + tag.Length);
        }

        return (current.Insert(caret, tag), caret + tag.Length);
    }

    // =========================================================================
    // Commands: presets of the pattern of the patched versions
    // =========================================================================

    /// <summary>The patched versions next to their original ROM: an empty pattern.</summary>
    [RelayCommand]
    public void PresetPatchedNextToOrigin() => ApplyPatchedPreset(string.Empty);

    /// <summary>A subfolder of the folder of the original ROM: <c>{origin_folder}/Patches</c>, the folder name translated.</summary>
    [RelayCommand]
    public void PresetPatchedSubfolder() =>
        ApplyPatchedPreset($"{{{PathOrganizerService.OriginFolderVariable}}}/{_localization.Tr("tab1.patched_folder_name")}");

    /// <summary>A folder at the root of the destination, by DAT then by title: <c>Patches/{dat}/{title}</c>.</summary>
    [RelayCommand]
    public void PresetPatchedRoot() => ApplyPatchedPreset($"{_localization.Tr("tab1.patched_folder_name")}/{{dat}}/{{title}}");

    private void ApplyPatchedPreset(string pattern)
    {
        PatchedPattern = pattern;
        PatchedPatternCaretIndex = -1;
    }

    // =========================================================================
    // DAT information and convention badge
    // =========================================================================

    public void UpdateConventionBadge(NamingConvention? detectedConvention = null)
    {
        if (detectedConvention.HasValue)
        {
            DetectedDatConvention = detectedConvention.Value;
        }

        UpdateEffectiveConvention();
    }

    /// <summary>
    /// Updates the variable buttons and the convention badge after a configuration was loaded, without switching steps.
    /// </summary>
    public void RefreshConventionState()
    {
        UpdateEffectiveConvention();
    }

    // Read of the DAT under way: a DAT chosen again before its end wins, the older read is dropped
    private int _datLoadVersion;
    private CancellationTokenSource? _datLoadCts;

    // Message of the DAT information line, translated again when the language changes (the DAT is not read again)
    private LocalizedMessage? _datInfoMessage;

    /// <summary>Read of the whole DAT for its summary (completed when there is nothing to read): awaited by the tests.</summary>
    internal Task DatLoadTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Shows what the DAT is at once, from its header and its first games (<see cref="IDatService.ReadDatPreview"/>):
    /// the convention badge and the MAME frames appear as soon as it is chosen. The whole DAT, hundreds of megabytes
    /// for MAME, is then read off the UI thread for its summary (<see cref="DatLoadTask"/>). A folder is read off the UI
    /// thread from the start (<see cref="LoadDatFolderAsync"/>).
    /// </summary>
    private void UpdateDatStatusInfo(string pathStr)
    {
        var version = ++_datLoadVersion;
        _datLoadCts?.Cancel();
        _datLoadCts?.Dispose();
        _datLoadCts = null;
        DatLoadTask = Task.CompletedTask;
        IsReadingDatFolder = false;

        var cleanPath = pathStr?.Trim() ?? string.Empty;
        DatHeaderName = string.Empty;
        if (string.IsNullOrEmpty(cleanPath))
        {
            DatLot.Clear();
            ShowDatInfo(null, "Neutral", null, DatCloneRelations.NoDat);
            return;
        }

        // A folder holds the DATs of several MAME software lists
        if (!File.Exists(cleanPath) && !Directory.Exists(cleanPath))
        {
            DatLot.Clear();
            ShowDatInfo(LocalizedMessage.Create("tab1.dat_info_error"), "Error", null, DatCloneRelations.Unknown);
            return;
        }

        DatLot.Clear();

        // A folder (or an archive) of DATs, a lot or the DATs of MAME software lists, is listed and read off the UI
        // thread: it may hold thousands of DATs, or be on the network. It is named after itself (an archive without its
        // extension), whatever its first DAT says.
        if (HoldsSeveralDats)
        {
            var folderName = Directory.Exists(cleanPath)
                ? Path.GetFileName(Path.TrimEndingDirectorySeparator(cleanPath))
                : Path.GetFileNameWithoutExtension(cleanPath);
            DatHeaderName = folderName;
            ShowDatInfo(LocalizedMessage.Create("tab1.dat_info_reading", ("name", folderName)), "Neutral", null, DatCloneRelations.Unknown);
            DatFolderReadCount = 0;
            DatFolderReadTotal = 0;
            IsReadingDatFolder = true;
            _datLoadCts = new CancellationTokenSource();
            DatLoadTask = LoadDatFolderAsync(cleanPath, DatRecursive, version, _datLoadCts.Token);
            return;
        }

        DatCatalog preview;
        try
        {
            preview = _datService.ReadDatPreview(cleanPath);
        }
        catch (Exception ex)
        {
            ShowDatInfo(DatErrorMessage(ex), "Error", null, DatCloneRelations.Unknown);
            return;
        }

        DatHeaderName = DatDisplayName(preview, cleanPath);
        ShowDatSummaryReading(preview, cleanPath);
        _datLoadCts = new CancellationTokenSource();
        DatLoadTask = LoadDatSummaryAsync(cleanPath, version, _datLoadCts.Token);
    }

    // What the first games of a DAT read whole for its summary tell, until its end
    private void ShowDatSummaryReading(DatCatalog preview, string path) =>
        ShowDatInfo(
            LocalizedMessage.Create("tab1.dat_info_reading", ("name", DatDisplayName(preview, path))),
            "Neutral",
            DetectConvention(preview),
            // The first games only prove that the DAT has clones: their absence waits for the whole DAT
            TiebreakApplicability.GetCloneRelations(preview) == DatCloneRelations.Present ? DatCloneRelations.Present : DatCloneRelations.Unknown);

    private async Task LoadDatSummaryAsync(string path, int version, CancellationToken cancellationToken)
    {
        DatCatalog? catalog = null;
        MameDatSummary? mameSummary = null;
        DatNameTraits? nameTraits = null;
        DatCategoryCounts? categoryCounts = null;
        Exception? error = null;
        try
        {
            (catalog, mameSummary, nameTraits, categoryCounts) = await Task.Run(async () =>
            {
                var read = await _datService.ParseDatFileAsync(path, cancellationToken);
                return (read, MameDatSummary.FromCatalog(read), TiebreakApplicability.GetDatNameTraits(read), DatCategory.CountGames(read));
            }, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            error = ex;
        }

        if (version != _datLoadVersion)
        {
            return;
        }

        if (catalog is null)
        {
            ShowDatInfo(DatErrorMessage(error), "Error", null, DatCloneRelations.Unknown);
            return;
        }

        // The whole DAT has the last word on the convention, should its first games have said otherwise
        ShowDatInfo(
            catalog.SoftwareLists is { } lists
                ? LocalizedMessage.Create(
                    "tab1.dat_info_summary_lists",
                    ("name", DatDisplayName(catalog, path)),
                    ("lists", lists.Count),
                    ("games", catalog.Games.Count),
                    ("count", catalog.Entries.Count))
                : LocalizedMessage.Create(
                    "tab1.dat_info_summary",
                    ("name", DatDisplayName(catalog, path)),
                    ("version", !string.IsNullOrEmpty(catalog.Header.Version) ? catalog.Header.Version : "N/A"),
                    ("count", catalog.Entries.Count),
                    ("games", catalog.Games.Count)),
            "Ok",
            DetectConvention(catalog),
            TiebreakApplicability.GetCloneRelations(catalog),
            mameSummary,
            nameTraits,
            categoryCounts);
    }

    /// <summary>
    /// A folder of DATs, off the UI thread: its first DAT tells whether it holds MAME software lists, read whole for their
    /// summary (<see cref="LoadDatSummaryAsync"/>); otherwise it is a lot, whose DATs are read by their headers only
    /// (<see cref="IDatService.ReadDatFolderPreview"/>, its progress shown), refused as a sort would refuse them
    /// (<see cref="Core.Services.DatService.CheckDatFolder"/>), then shown to check with the summary of the lot.
    /// </summary>
    private async Task LoadDatFolderAsync(string path, bool recursive, int version, CancellationToken cancellationToken)
    {
        // Created on the UI thread, which hears the reports; a report of an older read, or one late after the end, is dropped
        var progress = new Progress<DatFolderReadProgress>(report =>
        {
            if (version == _datLoadVersion && IsReadingDatFolder)
            {
                DatFolderReadTotal = report.Total;
                DatFolderReadCount = report.Read;
            }
        });

        DatCatalog? preview = null;
        IReadOnlyList<DatFolderEntry>? entries = null;
        Exception? error = null;
        try
        {
            (preview, entries) = await Task.Run(() =>
            {
                var first = _datService.ReadDatPreview(path);
                if (first.Header.Convention == NamingConvention.MameSoftwareList)
                {
                    return (first, (IReadOnlyList<DatFolderEntry>?)null);
                }

                var read = _datService.ReadDatFolderPreview(path, recursive, progress, cancellationToken);
                Core.Services.DatService.CheckDatFolder(path, read);
                return (first, read);
            }, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            error = ex;
        }

        if (version != _datLoadVersion)
        {
            return;
        }

        IsReadingDatFolder = false;
        if (preview is null)
        {
            DatHeaderName = string.Empty;
            ShowDatInfo(DatErrorMessage(error), "Error", null, DatCloneRelations.Unknown);
            return;
        }

        if (entries is null)
        {
            ShowDatSummaryReading(preview, path);
            await LoadDatSummaryAsync(path, version, cancellationToken);
            return;
        }

        DatLot.Show(entries, ExcludedDats);
        ShowLotInfo();

        // A lot of the configuration or of a profile without a DAT checked cannot be sorted: its DATs open to be chosen,
        // as those of a lot browsed to (which opens them itself)
        if (DatLot.IncludedCount == 0 && !_browsingToDat)
        {
            await ChooseLotDatsAsync();
        }
    }

    // Summary of the lot and convention of most of its DATs checked, again after a DAT is checked or unchecked
    private void ShowLotInfo()
    {
        if (!DatLot.IsLot)
        {
            return;
        }

        var main = DatLot.MainConvention;
        ShowDatInfo(
            LocalizedMessage.Verbatim(DatLot.Summary()),
            DatLot.IncludedCount == 0 ? "Error" : "Ok",
            main == NamingConvention.Auto ? null : main,
            DatCloneRelations.Unknown);
        _datInfoIsLot = true;
        OnPropertyChanged(nameof(DatLot));
        OnPropertyChanged(nameof(AreTosecVariablesApplicable));
        UpdatePatternVariables();
    }

    // The summary of a lot is rebuilt at a change of language, the names of its conventions with it
    private bool _datInfoIsLot;

    // Why a DAT cannot be read: the reason of a folder of DATs, translated, or the message of the error
    private static LocalizedMessage DatErrorMessage(Exception? error) =>
        error is DatFolderException folderError
            ? folderError.Reason
            : LocalizedMessage.Verbatim($"({error?.Message})");

    private static string DatDisplayName(DatCatalog catalog, string path) =>
        !string.IsNullOrEmpty(catalog.Header.Name) ? catalog.Header.Name : Path.GetFileName(path);

    private NamingConvention DetectConvention(DatCatalog catalog)
    {
        var headerHint = $"{catalog.Header.Name} {catalog.Header.Description} {catalog.Header.Comment} {catalog.Header.Homepage} {catalog.Header.Url}";
        var sampleRom = catalog.Entries.FirstOrDefault()?.Name ?? string.Empty;
        // A MAME DAT is recognized from its machines, the DAT of a software list from its software (their publisher):
        // their ROM names say nothing
        return catalog.Header.Convention.IsMameSets()
            ? catalog.Header.Convention
            : _noIntroParser.DetectNamingConvention(sampleRom, headerText: headerHint);
    }

    private void ShowDatInfo(
        LocalizedMessage? message,
        string tone,
        NamingConvention? detected,
        DatCloneRelations cloneRelations,
        MameDatSummary? mameSummary = null,
        DatNameTraits? nameTraits = null,
        DatCategoryCounts? categoryCounts = null)
    {
        _datInfoMessage = message;
        _datInfoIsLot = false;
        DatCloneRelations = cloneRelations;
        _datNameTraitsRead = nameTraits;
        DatMameSummary = mameSummary;
        DatCategoryCounts = categoryCounts;
        DatInfoText = message is null ? string.Empty : _localization.Format(message);
        DatInfoTone = tone;
        DetectedDatConvention = detected;
        UpdateEffectiveConvention();
    }

    private void UpdateEffectiveConvention()
    {
        var current = SelectedNamingConvention;
        if (current != NamingConvention.Auto)
        {
            if (current == NamingConvention.Tosec)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_tosec");
                ConventionBadgeTone = "Tosec";
            }
            else if (current == NamingConvention.NoIntro)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_nointro");
                ConventionBadgeTone = "NoIntro";
            }
            else if (current == NamingConvention.Redump)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_redump");
                ConventionBadgeTone = "Redump";
            }
            else if (current == NamingConvention.Mame)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_mame");
                ConventionBadgeTone = "Mame";
            }
            else if (current == NamingConvention.MameSoftwareList)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_softlist");
                ConventionBadgeTone = "Mame";
            }
        }
        else
        {
            if (DetectedDatConvention == NamingConvention.NoIntro)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_nointro_detected");
                ConventionBadgeTone = "NoIntro";
            }
            else if (DetectedDatConvention == NamingConvention.Redump)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_redump_detected");
                ConventionBadgeTone = "Redump";
            }
            else if (DetectedDatConvention == NamingConvention.Tosec)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_tosec_detected");
                ConventionBadgeTone = "Tosec";
            }
            else if (DetectedDatConvention == NamingConvention.Mame)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_mame_detected");
                ConventionBadgeTone = "Mame";
            }
            else if (DetectedDatConvention == NamingConvention.MameSoftwareList)
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_softlist_detected");
                ConventionBadgeTone = "Mame";
            }
            else
            {
                ConventionBadgeText = _localization.Tr("tab1.badge_auto");
                ConventionBadgeTone = "Auto";
            }
        }

        var effectiveConvention = current == NamingConvention.Auto && DetectedDatConvention.HasValue
            ? DetectedDatConvention.Value
            : current;
        EffectiveConvention = effectiveConvention;
        EffectiveConventionChanged?.Invoke(this, effectiveConvention);
    }

    // =========================================================================
    // Pattern variables and transfer mode hint
    // =========================================================================

    /// <summary>The variables of the main pattern, in the order of its menu, inserted by <paramref name="onInsert"/>.</summary>
    private List<PatternVariableViewModel> CreatePatternVariables(Action<string> onInsert) =>
    [
        .. CommonPatternVariableSpecs.Select(spec => CreatePatternVariable(spec, PatternVariableScope.All, onInsert)),
        .. TosecPatternVariableSpecs.Select(spec => CreatePatternVariable(spec, PatternVariableScope.Tosec, onInsert)),
        .. MamePatternVariableSpecs.Select(spec => CreatePatternVariable(spec, PatternVariableScope.Mame, onInsert)),
        .. DatPatternVariableSpecs.Select(spec => CreatePatternVariable(spec, PatternVariableScope.Dat, onInsert))
    ];

    private PatternVariableViewModel CreatePatternVariable(
        (string Tag, string LabelKey, string TipKey) spec, PatternVariableScope scope, Action<string> onInsert) =>
        new(spec.Tag, spec.LabelKey, _localization.Tr(spec.LabelKey), spec.TipKey, _localization.Tr(spec.TipKey), scope, onInsert);

    partial void OnEffectiveConventionChanged(NamingConvention value) => UpdatePatternVariables();

    /// <summary>
    /// Greys out the variables without value with the effective convention, their tooltip then saying when they apply.
    /// </summary>
    private void UpdatePatternVariables()
    {
        foreach (var variable in PatternVariables.Concat(PatchedPatternVariables))
        {
            var (isApplicable, hintKey) = variable.Scope switch
            {
                PatternVariableScope.Tosec => (AreTosecVariablesApplicable, "var.hint_tosec_only"),
                PatternVariableScope.Mame => (AreMameVariablesApplicable, "var.hint_mame_only"),
                PatternVariableScope.Dat => (!string.IsNullOrWhiteSpace(DatFilePath), "var.hint_dat_only"),
                PatternVariableScope.DatFolder => (
                    Frontend == FrontendTarget.None ? HoldsSeveralDats && FolderPerDat : !string.IsNullOrWhiteSpace(DatFilePath),
                    "var.hint_dat_folder_only"),
                _ => (true, null)
            };
            variable.IsApplicable = isApplicable;
            var tooltip = _localization.Tr(variable.TooltipKey);
            variable.Tooltip = isApplicable || hintKey is null ? tooltip : $"{tooltip}\n{_localization.Tr(hintKey)}";
        }
    }

    // Under the list, the hint of a copy says that the archives are extracted when they are: a copy of the source is
    // otherwise understood as a copy of its archives (issue #10); the list itself keeps the short description
    private string TransferModeHintFor(TransferMode mode) =>
        mode == TransferMode.Copy && ExtractsEveryArchive
            ? _localization.Tr("tab1.mode_hint_copy_extracts")
            : TransferModeOptions.FirstOrDefault(o => o.Value == mode)?.Description ?? TransferModeOptions[0].Description;

    /// <summary>
    /// Whether the sort writes the files held by an inspected archive rather than the archive: archives inspected, none
    /// preserved, out of the ZIP mode (which writes archives of its own). The preview of the pattern, which shows the
    /// name of a source archive, then warns of it.
    /// </summary>
    public bool ExtractsEveryArchive => ScanArchives && !PreserveArchives && SelectedTransferMode != TransferMode.Zip;

    partial void OnScanArchivesChanged(bool value) => TransferModeHint = TransferModeHintFor(SelectedTransferMode);

    partial void OnPreserveArchivesChanged(bool value) => TransferModeHint = TransferModeHintFor(SelectedTransferMode);

    // =========================================================================
    // Configuration
    // =========================================================================

    public override void WriteTo(SortSettings settings)
    {
        settings.SourceDir = SourceDir;
        settings.ExtraSourceDirs = ExtraSourceDirs.ToList();
        settings.DestinationDir = DestinationDir;
        settings.DatFile = DatFilePath;
        settings.DatRecursive = DatRecursive;
        settings.ExcludedDats = ExcludedDats.ToList();
        settings.FolderPerDat = FolderPerDat;
        settings.DatFolderMirror = DatFolderMirror;
        settings.ChdDir = ChdDir;
        settings.PatchDir = PatchDir;
        settings.ApplyPatches = ApplyPatches;
        settings.PatchOnly = PatchOnly;
        settings.PatchedPattern = PatchedPattern;
        settings.MameCategoryFile = MameCategoryFile;
        settings.MameRatingFile = MameRatingFile;
        settings.NamingConvention = SelectedNamingConvention;
        settings.Recursive = IsRecursive;
        settings.ScanArchives = ScanArchives;
        settings.AppendToDestination = AppendToDestination;
        settings.TransferMode = SelectedTransferMode;
        settings.CollisionMode = SelectedCollisionMode;
        settings.VerifyCopies = VerifyCopies;
        settings.PreserveArchives = PreserveArchives;
        settings.IsolateUnmatched = IsolateUnmatched;
        settings.HashingParallelism = HashingParallelism;
        settings.VerifySha1 = VerifySha1;
        settings.VerifyArchiveContents = VerifyArchiveContents;
        settings.MatchChdByName = MatchChdByName;
        settings.FlatDestination = FlatDestination;
        settings.Pattern = Pattern;
        settings.RestoreArticles = RestoreArticles;
        settings.SubfolderMultidisk = SubfolderMultidisk;
        settings.GenerateM3u = GenerateM3u;
        settings.M3uPlacement = SelectedM3uPlacement;
        settings.FolderPerDiscGame = FolderPerDiscGame;
        settings.Frontend = Frontend;
        settings.OneGameOneRomPerPlatform = OneGameOneRomPerPlatform;
    }

    public override void ReadFrom(SortSettings settings)
    {
        _readingSettings = true;
        try
        {
            ReadSettings(settings);
        }
        finally
        {
            _readingSettings = false;
        }
    }

    private void ReadSettings(SortSettings settings)
    {
        // How a folder of DATs is read, before the DAT whose summary depends on it
        DatRecursive = settings.DatRecursive;

        // Loading a configuration is not a user change of the source directory
        _suppressSourceDirChangeReset = true;
        try
        {
            SourceDir = settings.SourceDir;
            ExtraSourceDirs = settings.ExtraSourceDirs.ToList();
            DestinationDir = settings.DestinationDir;
            DatFilePath = settings.DatFile;
        }
        finally
        {
            _suppressSourceDirChangeReset = false;
        }

        ExcludedDats = settings.ExcludedDats.ToList();
        FolderPerDat = settings.FolderPerDat;
        DatFolderMirror = settings.DatFolderMirror;
        ChdDir = settings.ChdDir;
        PatchDir = settings.PatchDir;
        ApplyPatches = settings.ApplyPatches;
        PatchOnly = settings.PatchOnly;
        PatchedPattern = settings.PatchedPattern;
        PatchedPatternCaretIndex = -1;
        MameCategoryFile = settings.MameCategoryFile;
        MameRatingFile = settings.MameRatingFile;
        SelectedNamingConvention = settings.NamingConvention;
        IsRecursive = settings.Recursive;
        ScanArchives = settings.ScanArchives;
        AppendToDestination = settings.AppendToDestination;
        SelectedTransferMode = settings.TransferMode;
        SelectedCollisionMode = settings.CollisionMode;
        VerifyCopies = settings.VerifyCopies;
        PreserveArchives = settings.PreserveArchives;
        IsolateUnmatched = settings.IsolateUnmatched;
        HashingParallelism = settings.HashingParallelism;
        VerifySha1 = settings.VerifySha1;
        VerifyArchiveContents = settings.VerifyArchiveContents;
        MatchChdByName = settings.MatchChdByName;
        Pattern = settings.Pattern;
        PatternCaretIndex = -1;
        FlatDestination = settings.FlatDestination;
        RestoreArticles = settings.RestoreArticles;
        SubfolderMultidisk = settings.SubfolderMultidisk;
        GenerateM3u = settings.GenerateM3u;
        SelectedM3uPlacement = settings.M3uPlacement;
        FolderPerDiscGame = settings.FolderPerDiscGame;
        Frontend = settings.Frontend;
        OneGameOneRomPerPlatform = settings.OneGameOneRomPerPlatform;
    }

    public override void RefreshTranslations()
    {
        RebuildSourceRows();
        OnPropertyChanged(nameof(FolderPerDatTooltip));
        OnPropertyChanged(nameof(DatFolderMirrorTooltip));
        NamingConventionOptions.RefreshTranslations();
        CollisionModeOptions.RefreshTranslations();
        M3uPlacementOptions.RefreshTranslations();
        FrontendOptions.RefreshTranslations();
        HashingParallelismOptions.RefreshTranslations();
        Advanced.RefreshTranslations();

        foreach (var variable in PatternVariables.Concat(PatchedPatternVariables))
        {
            variable.Label = _localization.Tr(variable.LabelKey);
        }

        UpdatePatternVariables();

        foreach (var option in TransferModeOptions)
        {
            option.RefreshTranslations();
        }

        TransferModeHint = TransferModeHintFor(SelectedTransferMode);
        DatLot.RefreshTranslations();
        if (_datInfoIsLot)
        {
            ShowLotInfo();
        }
        else
        {
            DatInfoText = _datInfoMessage is null ? string.Empty : _localization.Format(_datInfoMessage);
        }

        Preview.Refresh();
    }
}
