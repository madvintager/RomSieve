using System;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RomSieve.App.Abstractions;
using RomSieve.App.Controls;
using RomSieve.App.Services;
using RomSieve.App.ViewModels;
using RomSieve.Core.Abstractions;

namespace RomSieve.App.Views;

/// <summary>
/// Minimal code-behind for the Avalonia UI main window (<see cref="MainWindow"/>).
/// All presentation, state, and orchestration logic is handled by <see cref="MainViewModel"/>.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Position of the column of related files in the preview table: after the disk column.</summary>
    internal const int RelatedColumnDisplayIndex = 4;

    private readonly MainViewModel _initialViewModel;
    private ListBox? _logViewerList;
    private MainViewModel? _subscribedViewModel;
    private MainViewModel? _themedViewModel;
    private int _logScrollPending;
    private DispatcherTimer? _previewTooltipResumeTimer;
    private PriorityItemViewModel? _pressedChipItem;
    private Point _pressedChipPoint;

    private const string PriorityChipClass = "priority-chip";
    private PriorityItemViewModel? _draggedChipItem;

    /// <summary>The drag carries the code of the chip; the chip itself stays in <see cref="_draggedChipItem"/>.</summary>
    private static readonly DataFormat<string> PriorityChipDataFormat = DataFormat.CreateStringApplicationFormat("romsieve-priority-item");
    private const double PriorityChipDragThreshold = 4;

    /// <summary>How long the preview table keeps its tooltips off after the last mouse wheel step.</summary>
    internal static readonly TimeSpan PreviewTooltipResumeDelay = TimeSpan.FromMilliseconds(500);

    public MainWindow()
        : this(viewModel: null, configFilePath: null)
    {
    }

    /// <summary>
    /// Window of the configuration <paramref name="configFilePath"/>; <paramref name="localization"/> gives the language
    /// shown until the configuration names one (English by default).
    /// </summary>
    public MainWindow(string? configFilePath, IDialogService? dialogService = null, ILocalizationService? localization = null)
        : this(viewModel: null, configFilePath: configFilePath, dialogService: dialogService, localization: localization)
    {
    }

    public MainWindow(
        MainViewModel? viewModel, string? configFilePath = null, IDialogService? dialogService = null, ILocalizationService? localization = null)
    {
        InitializeComponent();
        SetBrowseMinWidth();

        _initialViewModel = viewModel ?? AppServiceCollectionExtensions.CreateMainViewModel(
            dialogService ?? new AvaloniaDialogService(() => this),
            configFilePath,
            localization: localization);

        WireDoubleClickAndCloseEvents();

        DataContext = _initialViewModel;
    }

    public MainViewModel ViewModel => (DataContext as MainViewModel) ?? _initialViewModel;

    /// <summary>Width of the target path column of the preview table: the room left, or wider as the user chose.</summary>
    internal FillingColumnSizer? TargetColumnSizer { get; private set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        var vm = DataContext as MainViewModel;
        SubscribeToLogEntries(vm);
        SubscribeToTheme(vm);
        if (this.FindControl<DataGrid>("TablePreview")?.ContextMenu is { } ctx)
        {
            ctx.DataContext = vm;
        }
    }

    /// <summary>Applies the color theme chosen in the ViewModel to the application, now and whenever it changes.</summary>
    private void SubscribeToTheme(MainViewModel? vm)
    {
        if (_themedViewModel is not null)
        {
            _themedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _themedViewModel = vm;
        if (vm is not null)
        {
            vm.PropertyChanged += OnViewModelPropertyChanged;
            ApplyTheme(vm.UiTheme);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.UiTheme) && sender is MainViewModel vm)
        {
            ApplyTheme(vm.UiTheme);
        }
        else if (e.PropertyName is nameof(PreviewTableViewModel.CurrentSortColumn) or nameof(PreviewTableViewModel.IsSortAscending))
        {
            UpdatePreviewSortIndicators();
        }
    }

    /// <summary>
    /// Switches the theme variant of the application: the palette resources (<c>DynamicResource</c>) and the colors
    /// computed by <see cref="Converters.ThemeResourceConverter"/> from the variant of each control follow at once.
    /// </summary>
    internal static void ApplyTheme(Core.Models.UiTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                Core.Models.UiTheme.Dark => ThemeVariant.Dark,
                Core.Models.UiTheme.System => ThemeVariant.Default,
                _ => ThemeVariant.Light
            };
        }
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void WireDoubleClickAndCloseEvents()
    {
        _logViewerList = this.FindControl<ListBox>("LogViewerList");

        // Chips of the language and country lists: drag-and-drop and keyboard reordering, whatever chip raised the event
        AddHandler(PointerPressedEvent, OnPriorityChipPointerPressed);
        AddHandler(PointerMovedEvent, OnPriorityChipPointerMoved);
        AddHandler(PointerReleasedEvent, (_, _) => _pressedChipItem = null);
        AddHandler(DragDrop.DragOverEvent, OnPriorityChipDragOver);
        AddHandler(DragDrop.DropEvent, OnPriorityChipDrop);
        // Tunnel: the scroll viewer and the tab control would otherwise take the arrow keys first
        AddHandler(KeyDownEvent, OnPriorityChipKeyDown, RoutingStrategies.Tunnel);

        // The sources of the Collection step: keys and double click on the list, folders dropped on the card
        if (this.FindControl<ListBox>("ListSources") is { } listSources)
        {
            // Tunnel: the list would otherwise take Ctrl+arrows to move its selection
            listSources.AddHandler(KeyDownEvent, (_, e) => OnSourcesKeyDown(listSources, e), RoutingStrategies.Tunnel);
            listSources.DoubleTapped += (_, _) => ViewModel.Directories.BeginEditSelectedSourceCommand.Execute(null);
            // The field of a line edited in place: it gets the focus, and its path is kept when the focus goes elsewhere
            ViewModel.Directories.SourceEditStarted += (_, row) => FocusSourceLineEditor(listSources, row);
            listSources.AddHandler(LostFocusEvent, OnSourceLineEditorLostFocus);
            // The focus gone from the list ends an edit in place, even when the field of the line never had it
            listSources.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsKeyboardFocusWithinProperty && e.NewValue is false)
                {
                    EndSourceEditOnceFocusLeft(listSources);
                }
            };
            // The ranks take the width of the widest one, so that the folders line up from 9 to 10
            ViewModel.Directories.SourceRows.CollectionChanged += (_, _) => UpdateSourceRankWidth();
            UpdateSourceRankWidth();
            // Handled events too: the controls under the pointer handle their press
            AddHandler(PointerPressedEvent, (_, e) => OnPressedOutsideSources(listSources, e), RoutingStrategies.Bubble, handledEventsToo: true);
        }

        if (this.FindControl<Border>("CardSource") is { } cardSource)
        {
            cardSource.AddHandler(DragDrop.DragOverEvent, OnSourcesDragOver);
            cardSource.AddHandler(DragDrop.DropEvent, OnSourcesDrop);
        }

        if (this.FindControl<Border>("CardDat") is { } cardDat)
        {
            cardDat.AddHandler(DragDrop.DragOverEvent, OnDatDragOver);
            cardDat.AddHandler(DragDrop.DropEvent, OnDatDrop);
        }

        if (this.FindControl<DataGrid>("TablePreview") is { } tablePreview)
        {
            // The column of related files is declared last, so that the indexes of the other columns did not change:
            // it is shown after the disk column
            tablePreview.Columns[PreviewTableViewModel.RelatedColumnIndex].DisplayIndex = RelatedColumnDisplayIndex;
            // The target path fills the room left by the other columns, and the user can widen it beyond (horizontal scroll)
            TargetColumnSizer = new FillingColumnSizer(tablePreview, tablePreview.Columns[PreviewTableViewModel.TargetColumnIndex]);
            tablePreview.ContextRequested += OnTablePreviewContextRequested;
            tablePreview.Sorting += OnTablePreviewSorting;
            tablePreview.TemplateApplied += (_, _) => Dispatcher.UIThread.Post(UpdatePreviewSortIndicators, DispatcherPriority.Loaded);
            // Tunnel: the DataGrid would otherwise take the arrow keys to move between cells
            tablePreview.AddHandler(KeyDownEvent, OnTablePreviewKeyDown, RoutingStrategies.Tunnel);
            // The rows selected with Ctrl or Shift are checked at once for a partial sort (menu, space bar)
            tablePreview.SelectionChanged += (_, _) =>
                ViewModel.PartialSort.SetGridSelection(tablePreview.SelectedItems.OfType<PreviewRowViewModel>());
            // Tunnel and handledEventsToo: the DataGrid marks the wheel event as handled when it scrolls
            tablePreview.AddHandler(
                PointerWheelChangedEvent,
                OnTablePreviewPointerWheelChanged,
                RoutingStrategies.Tunnel,
                handledEventsToo: true);
            if (tablePreview.ContextMenu is { } ctx)
            {
                ctx.DataContext = ViewModel;
            }
        }

        if (this.FindControl<TextBox>("EditPattern") is { } editPattern)
        {
            // The caret placed by the user is where a variable of the menu is inserted
            editPattern.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.CaretIndexProperty && editPattern.IsFocused)
                {
                    ViewModel.Directories.PatternCaretIndex = editPattern.CaretIndex;
                }
            };

            if (this.FindControl<DropDownButton>("BtnInsertVariable")?.Flyout is { } variableMenu)
            {
                variableMenu.Closed += (_, _) => Dispatcher.UIThread.Post(() => FocusPatternAtCaret(editPattern, ViewModel.Directories.PatternCaretIndex));
            }
        }

        // The same for the pattern of the patched versions, with its own caret
        if (this.FindControl<TextBox>("EditPatchedPattern") is { } editPatchedPattern)
        {
            editPatchedPattern.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.CaretIndexProperty && editPatchedPattern.IsFocused)
                {
                    ViewModel.Directories.PatchedPatternCaretIndex = editPatchedPattern.CaretIndex;
                }
            };

            if (this.FindControl<DropDownButton>("BtnInsertPatchedVariable")?.Flyout is { } patchedVariableMenu)
            {
                patchedVariableMenu.Closed += (_, _) =>
                    Dispatcher.UIThread.Post(() => FocusPatternAtCaret(editPatchedPattern, ViewModel.Directories.PatchedPatternCaretIndex));
            }
        }

        Closing += OnWindowClosing;

        // The source or the DAT may have been mounted or created while the window was in the background
        Activated += (_, _) => ViewModel.Navigation.RefreshIndicators();
    }

    /// <summary>Gives the focus back to a pattern field, the caret after the inserted variable.</summary>
    internal static void FocusPatternAtCaret(TextBox editPattern, int caret)
    {
        if (caret < 0 || !editPattern.IsEffectivelyEnabled)
        {
            return;
        }

        editPattern.Focus();
        editPattern.CaretIndex = Math.Min(caret, editPattern.Text?.Length ?? 0);
        editPattern.ClearSelection();
    }

    private void OnTablePreviewContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is DataGrid dg && dg.ContextMenu is { } ctx)
        {
            ctx.DataContext = ViewModel;
        }

        if (e.Source is Visual visual)
        {
            var row = visual as DataGridRow ?? visual.FindAncestorOfType<DataGridRow>();
            if (row?.DataContext is PreviewRowViewModel previewRow)
            {
                ViewModel.PreviewTable.SelectedRow = previewRow;
                if (!ViewModel.CanOpenPreviewContextMenu)
                {
                    e.Handled = true;
                }
                return;
            }
        }

        // If the right click does not target any data row (e.g. column header or empty space)
        e.Handled = true;
    }

    /// <summary>
    /// Sorts the preview table by the ViewModel instead of the DataGrid: the grid would sort the rows alone, and mix
    /// the headers of the view grouped by game with the files. The ViewModel sorts the files, then groups them.
    /// </summary>
    private void OnTablePreviewSorting(object? sender, DataGridColumnEventArgs e)
    {
        e.Handled = true;
        if (sender is DataGrid grid)
        {
            ViewModel.PreviewTable.SortPreviewByColumn(grid.Columns.IndexOf(e.Column));
        }
    }

    /// <summary>
    /// Shows the sort of the ViewModel on the column headers of the preview table (the arrow of the sorted column),
    /// which the DataGrid only does for its own sort.
    /// </summary>
    internal void UpdatePreviewSortIndicators()
    {
        if (this.FindControl<DataGrid>("TablePreview") is not { } grid)
        {
            return;
        }

        var table = ViewModel.PreviewTable;
        foreach (var header in grid.GetVisualDescendants().OfType<DataGridColumnHeader>())
        {
            // A header shows the Header of its column; the filler header after the last column has none
            var column = header.Content is null ? null : grid.Columns.FirstOrDefault(c => Equals(c.Header, header.Content));
            var isSorted = column is not null && grid.Columns.IndexOf(column) == table.CurrentSortColumn;
            // Plain classes: the header resets its sort pseudo-classes from the grid's own sort on each pointer move
            header.Classes.Set("sort-ascending", isSorted && table.IsSortAscending);
            header.Classes.Set("sort-descending", isSorted && !table.IsSortAscending);
        }
    }

    /// <summary>
    /// Keyboard of a selected game header in the view grouped by game: left arrow folds it, right arrow unfolds it,
    /// Space switches between both. On selected files, Space checks or unchecks their games for a partial sort.
    /// </summary>
    private void OnTablePreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        // Space on files checks or unchecks their games for a partial sort; on a header, it folds or unfolds it
        if (ViewModel.PreviewTable.SelectedGroupHeader is not { } header)
        {
            if (e.Key == Key.Space)
            {
                ViewModel.PartialSort.ToggleGridSelection();
                e.Handled = true;
            }

            return;
        }

        bool? expand = e.Key switch
        {
            Key.Left => false,
            Key.Right => true,
            Key.Space => !header.IsExpanded,
            _ => null
        };

        if (expand is { } isExpanded)
        {
            ViewModel.PreviewTable.SetGroupExpanded(header, isExpanded);
            e.Handled = true;
        }
    }

    private void OnTablePreviewPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (sender is DataGrid grid)
        {
            SuspendPreviewTooltips(grid);
        }
    }

    /// <summary>
    /// Turns the tooltips of the preview table off while the mouse wheel scrolls it, and back on
    /// <see cref="PreviewTooltipResumeDelay"/> after the last wheel step. Otherwise each row passing under the pointer
    /// opens its tooltip at once (a tooltip already shown makes the next one skip its delay): one popup window opened
    /// and closed per row makes the cursor flicker, slows scrolling down, and wheel steps landing on a popup are lost.
    /// </summary>
    internal void SuspendPreviewTooltips(DataGrid grid)
    {
        if (ToolTip.GetServiceEnabled(grid))
        {
            ToolTip.SetServiceEnabled(grid, false);
            foreach (var control in grid.GetVisualDescendants().OfType<Control>())
            {
                if (ToolTip.GetIsOpen(control))
                {
                    ToolTip.SetIsOpen(control, false);
                }
            }
        }

        if (_previewTooltipResumeTimer is null)
        {
            _previewTooltipResumeTimer = new DispatcherTimer { Interval = PreviewTooltipResumeDelay };
            _previewTooltipResumeTimer.Tick += (_, _) =>
            {
                _previewTooltipResumeTimer.Stop();
                ToolTip.SetServiceEnabled(grid, true);
            };
        }

        // Restarted on each wheel step: the tooltips come back only once scrolling has stopped
        _previewTooltipResumeTimer.Stop();
        _previewTooltipResumeTimer.Start();
    }

    private void SubscribeToLogEntries(MainViewModel? newVm)
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.Log.Entries.CollectionChanged -= OnLogEntriesCollectionChanged;
        }

        _subscribedViewModel = newVm;

        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.Log.Entries.CollectionChanged += OnLogEntriesCollectionChanged;
        }
    }

    private void OnLogEntriesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || _logViewerList is null)
        {
            return;
        }

        if (Interlocked.Exchange(ref _logScrollPending, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Volatile.Write(ref _logScrollPending, 0);
                if (_logViewerList is not null && ViewModel.Log.Entries.Count > 0)
                {
                    _logViewerList.ScrollIntoView(ViewModel.Log.Entries[^1]);
                }
            }, DispatcherPriority.Background);
        }
    }

    /// <summary>The chip of a language or country list that contains the element, if any.</summary>
    private static Border? FindPriorityChip(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains(PriorityChipClass));

    private static PriorityItemViewModel? PriorityChipItem(object? source) =>
        FindPriorityChip(source)?.DataContext as PriorityItemViewModel;

    private void OnPriorityChipPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressedChipItem = null;
        var isInButton = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>().Any() == true;
        if (isInButton || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || FindPriorityChip(e.Source) is not { } chip)
        {
            return;
        }

        chip.Focus();
        _pressedChipItem = chip.DataContext as PriorityItemViewModel;
        _pressedChipPoint = e.GetPosition(this);
    }

    /// <summary>A drag starts once the pointer has moved a few pixels with the button down.</summary>
    private async void OnPriorityChipPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedChipItem is not { } item || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var offset = e.GetPosition(this) - _pressedChipPoint;
        if (Math.Abs(offset.X) < PriorityChipDragThreshold && Math.Abs(offset.Y) < PriorityChipDragThreshold)
        {
            return;
        }

        _pressedChipItem = null;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(PriorityChipDataFormat, item.Code));
        _draggedChipItem = item;
        try
        {
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        finally
        {
            _draggedChipItem = null;
        }
    }

    private (PriorityItemViewModel Dragged, PriorityItemViewModel Target)? PriorityChipDrop(DragEventArgs e) =>
        _draggedChipItem is { Owner: not null } dragged
        && e.DataTransfer.TryGetValue(PriorityChipDataFormat) == dragged.Code
        && PriorityChipItem(e.Source) is { } target
        && ReferenceEquals(dragged.Owner, target.Owner)
            ? (dragged, target)
            : null;

    private void OnPriorityChipDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Contains(PriorityChipDataFormat))
        {
            e.DragEffects = PriorityChipDrop(e) is null ? DragDropEffects.None : DragDropEffects.Move;
            e.Handled = true;
        }
    }

    /// <summary>A chip dropped on another chip of the same list takes its place.</summary>
    private void OnPriorityChipDrop(object? sender, DragEventArgs e)
    {
        if (PriorityChipDrop(e) is not var (dragged, target))
        {
            return;
        }

        var list = dragged.Owner!;
        list.MovePriorityItem(list.PriorityItems.IndexOf(dragged), list.PriorityItems.IndexOf(target));
        e.Handled = true;
    }

    /// <summary>
    /// A count of decided games in the order of the 1G1R criteria shows those games in the results (its command):
    /// the panel of the criteria closes, since the page it opened from is no longer shown. The click is raised before
    /// the command runs, and a button closed with its panel no longer runs it: the panel closes once the click is over.
    /// </summary>
    private void OnDecidedGamesClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => this.FindControl<Button>("BtnTiebreakOrder")?.Flyout?.Hide());

    /// <summary>Keyboard reordering of the focused chip: Delete removes it, Ctrl+arrows move it, Ctrl+Home puts it first.</summary>
    private void OnPriorityChipKeyDown(object? sender, KeyEventArgs e)
    {
        if (PriorityChipItem(e.Source) is not { } item)
        {
            return;
        }

        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Key is Key.Delete or Key.Back)
        {
            item.RemoveCommand.Execute(null);
        }
        else if (control && e.Key is Key.Left or Key.Up)
        {
            item.MoveUpCommand.Execute(null);
        }
        else if (control && e.Key is Key.Right or Key.Down)
        {
            item.MoveDownCommand.Execute(null);
        }
        else if (control && e.Key == Key.Home)
        {
            item.MoveToTopCommand.Execute(null);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    /// <summary>
    /// Keys of the list of the sources, on the selected line: Ctrl+arrows move it, Delete removes it, F2 or Enter edits
    /// its path in place, Ctrl+V adds the folders copied. In the field of a line edited in place, Enter keeps the path
    /// typed and Escape gives up; the other keys are the field's.
    /// </summary>
    private void OnSourcesKeyDown(ListBox listSources, KeyEventArgs e)
    {
        var directories = ViewModel.Directories;
        if (e.Source is TextBox { DataContext: SourceRowViewModel row })
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                if (e.Key == Key.Enter)
                {
                    directories.CommitSourceEdit(row);
                }
                else
                {
                    directories.CancelSourceEdit(row);
                }

                FocusSelectedSourceLine(listSources);
                e.Handled = true;
            }

            return;
        }

        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (control && e.Key == Key.V)
        {
            e.Handled = true;
            _ = PasteSourcesAsync();
            return;
        }

        System.Windows.Input.ICommand? command = e.Key switch
        {
            Key.Up when control => directories.MoveSelectedSourceUpCommand,
            Key.Down when control => directories.MoveSelectedSourceDownCommand,
            Key.Delete or Key.Back => directories.RemoveSelectedSourceCommand,
            Key.F2 or Key.Enter => directories.BeginEditSelectedSourceCommand,
            _ => null
        };
        if (command is null)
        {
            return;
        }

        if (command.CanExecute(null))
        {
            command.Execute(null);
        }

        e.Handled = true;
    }

    // The field of the line edited in place, once its template shows it: focused, its whole path selected
    private static void FocusSourceLineEditor(ListBox listSources, SourceRowViewModel row) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (row.IsEditing
                && listSources.ContainerFromItem(row) is Control container
                && container.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "EditSourceLine") is { } editor)
            {
                editor.Focus();
                editor.SelectAll();
            }
        }, DispatcherPriority.Loaded);

    // After an edit in place, the keys go back to the list, on the selected line
    private static void FocusSelectedSourceLine(ListBox listSources) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (listSources.SelectedIndex >= 0 && listSources.ContainerFromIndex(listSources.SelectedIndex) is { } container)
            {
                container.Focus();
            }
        }, DispatcherPriority.Loaded);

    // Once the focus has settled (a context menu that closes gives it back, the field of a line takes it after its
    // template shows it), a list without the focus has no line left edited in place: its path is kept, as Enter does
    private void EndSourceEditOnceFocusLeft(ListBox listSources) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!listSources.IsKeyboardFocusWithin)
            {
                ViewModel.Directories.CommitPendingSourceEdit();
            }
        }, DispatcherPriority.Background);

    /// <summary>Name of the resource that gives the width of the ranks of the list of the sources.</summary>
    internal const string SourceRankWidthKey = "SourceRankWidth";

    /// <summary>
    /// Width of the ranks of the list of the sources: the widest number of as many digits as the last rank, in the font of
    /// the ranks. The ranks are right-aligned in it, the folders after them all start at the same place.
    /// </summary>
    private void UpdateSourceRankWidth()
    {
        var digits = Math.Max(1, ViewModel.Directories.SourceRows.Count.ToString(CultureInfo.CurrentCulture).Length);
        var width = "0123456789".Max(digit => MeasureTextWidth(new string(digit, digits), FontFamily, SourceRankFontSize));
        Resources[SourceRankWidthKey] = Math.Ceiling(width) + 1;
    }

    /// <summary>Size of the font of the ranks (style <c>TextBlock.source-rank</c>).</summary>
    private const double SourceRankFontSize = 11;

    /// <summary>Name of the resource that gives the minimum width of the Browse buttons (style <c>Button.browse</c>).</summary>
    internal const string BrowseMinWidthKey = "BrowseButtonMinWidth";

    /// <summary>Name of the resource that gives the width of the buttons of the selected source (style <c>Button.source-order</c>).</summary>
    private const string SourceOrderButtonWidthKey = "SourceOrderButtonWidth";

    /// <summary>
    /// Minimum width of the Browse buttons of the Collection and Output steps: that of the row of the buttons of the
    /// selected source under the Browse of the sources (its buttons, their width and the spacing of the row). Without
    /// it, a label narrower than the row (French, Spanish or English with the real fonts) made Browse widen, and the
    /// field shrink, when a second source showed the row; every Browse shares it so that they keep lining up.
    /// </summary>
    private void SetBrowseMinWidth()
    {
        if (this.FindControl<StackPanel>("PanelSourceOrder") is { Children.Count: > 0 } row
            && Resources[SourceOrderButtonWidthKey] is double buttonWidth)
        {
            var count = row.Children.Count;
            Resources[BrowseMinWidthKey] = (count * buttonWidth) + ((count - 1) * row.Spacing);
        }
    }

    private static double MeasureTextWidth(string text, FontFamily fontFamily, double fontSize)
    {
        var sample = new TextBlock
        {
            FontFamily = fontFamily,
            FontSize = fontSize,
            Text = text
        };
        sample.Measure(Size.Infinity);
        return sample.DesiredSize.Width;
    }

    // The focus gone from the field of a line edited in place (a click elsewhere) keeps the path typed, as Enter does
    private void OnSourceLineEditorLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox { Name: "EditSourceLine", DataContext: SourceRowViewModel row })
        {
            ViewModel.Directories.CommitSourceEdit(row);
        }
    }

    /// <summary>
    /// A press outside the list of the sources takes the focus from it, even on a part of the window that takes no focus
    /// (the background of a card, a label): its selected line then leaves the accent color, which tells where the focus
    /// is, and a line edited in place keeps its path. The line stays selected, since Browse and the buttons of the list
    /// act on it.
    /// </summary>
    private void OnPressedOutsideSources(ListBox listSources, PointerPressedEventArgs e)
    {
        if (!listSources.IsKeyboardFocusWithin
            || (e.Source is Visual source && (source == listSources || listSources.IsVisualAncestorOf(source))))
        {
            return;
        }

        // After the press, which gives the focus to the control pressed when it takes it
        Dispatcher.UIThread.Post(() =>
        {
            if (listSources.IsKeyboardFocusWithin)
            {
                FocusManager?.ClearFocus();
            }
        }, DispatcherPriority.Input);
    }

    /// <summary>
    /// Ctrl+V in the list of the sources: the folders copied in a file manager, or the paths of a copied text (one per
    /// line), are added after the sources, as dropped folders are.
    /// </summary>
    private async Task PasteSourcesAsync()
    {
        if (Clipboard is not { } clipboard)
        {
            return;
        }

        var files = await clipboard.TryGetFilesAsync();
        var folders = (files ?? [])
            .OfType<IStorageFolder>()
            .Select(folder => folder.TryGetLocalPath())
            .OfType<string>()
            .ToList();
        if (folders.Count == 0)
        {
            folders = [.. DirectoriesViewModel.PathsFromText(await clipboard.TryGetTextAsync())];
        }

        ViewModel.Directories.AddSources(folders);
    }

    // Folders dragged from a file manager onto the Source card are added as sources; files are not sources
    private void OnSourcesDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DroppedFolders(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
    }

    private void OnSourcesDrop(object? sender, DragEventArgs e)
    {
        if (DroppedFolders(e) is { Count: > 0 } folders)
        {
            ViewModel.Directories.AddSources(folders);
            e.Handled = true;
        }
    }

    // One DAT, archive or folder of DATs dragged onto the DAT card becomes the DAT, as if chosen by Browse
    private void OnDatDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DroppedDat(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
    }

    private async void OnDatDrop(object? sender, DragEventArgs e)
    {
        if (DroppedDat(e) is { } path)
        {
            e.Handled = true;
            await ViewModel.Directories.DropDatAsync(path);
        }
    }

    // The path of the one item dropped, when it can be a DAT; several items are no DAT
    private static string? DroppedDat(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles() ?? []) is [var item]
        && item.TryGetLocalPath() is { } path
        && DirectoriesViewModel.CanBeDat(path)
            ? path
            : null;

    private static List<string> DroppedFolders(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles() ?? [])
            .OfType<IStorageFolder>()
            .Select(folder => folder.TryGetLocalPath())
            .OfType<string>()
            .ToList();

    /// <summary>Whether the window waits for the end of a sort or an undo to close, as the user confirmed it.</summary>
    private bool _isClosingWhenIdle;

    /// <summary>Whether the window closes at last: the sort or undo it waited for has ended.</summary>
    private bool _isIdleForClosing;

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        // A sort or an undo ended with the process would leave the file being written: the window closes once it has ended
        if (!_isIdleForClosing && ViewModel.Execution.IsWritingToDisk)
        {
            e.Cancel = true;
            if (!_isClosingWhenIdle)
            {
                CloseWhenIdle(ask: e.CloseReason != WindowCloseReason.OSShutdown);
            }

            return;
        }

        SubscribeToLogEntries(null);

        if (ViewModel.Execution.IsRunning)
        {
            ViewModel.Execution.Stop();
        }

        if (Width > 0)
        {
            ViewModel.WindowWidth = (int)Width;
        }

        if (Height > 0)
        {
            ViewModel.WindowHeight = (int)Height;
        }

        ViewModel.SaveConfigurationAsync().GetAwaiter().GetResult();
    }

    /// <summary>
    /// Closes the window once the running sort or undo has ended, if the user confirms it (unless the system is shutting
    /// down): the sort is stopped first, and removes the file it was writing.
    /// </summary>
    private async void CloseWhenIdle(bool ask)
    {
        _isClosingWhenIdle = true;
        try
        {
            if (!await ViewModel.Execution.ConfirmCloseWhileWritingAsync(ask))
            {
                return;
            }

            await ViewModel.Execution.WhenIdleAsync();
            _isIdleForClosing = true;
            Close();
        }
        finally
        {
            _isClosingWhenIdle = false;
        }
    }
}
