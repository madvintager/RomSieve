using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using RomSieve.App.ViewModels;
using RomSieve.App.Views;

namespace RomSieve.App.Tests;

/// <summary>
/// The audit of the catalog in the window: the entry of the export menu, offered with a DAT only; the window that audits
/// on opening, shows the summary, the DATs, the games and the detail of the one selected, filters them, exports the
/// report and stops an audit under way when it is closed; nothing cut at its minimum size, in each language.
/// </summary>
public sealed partial class GuiTests
{
    // A lot of two DATs that share their only ROM: the game of the second one goes to the first one in a sort
    private async Task<(MainViewModel Vm, HeadlessDialogService Dialogs)> CreateAuditViewModelAsync()
    {
        var dialogs = new HeadlessDialogService();
        var vm = CreateViewModel(dialogs);
        vm.Directories.DatFilePath = WriteGuiLot();
        await vm.Directories.DatLoadTask;
        return (vm, dialogs);
    }

    // The window of the audit opened from the export menu, its audit done
    // (a headless window is laid out at the size it is shown with: the minimum size is given before it is shown)
    private async Task<(CatalogAuditWindow Window, CatalogAuditViewModel Audit)> OpenAuditWindowAsync(
        MainViewModel vm, HeadlessDialogService dialogs, bool atMinimumSize = false)
    {
        CatalogAuditWindow? window = null;
        dialogs.OnShowCatalogAudit = audit =>
        {
            window = new CatalogAuditWindow { DataContext = audit };
            if (atMinimumSize)
            {
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
            }

            window.Show();
            return Task.CompletedTask;
        };
        await vm.Export.OpenCatalogAuditCommand.ExecuteAsync(null);
        var audit = dialogs.ShownCatalogAudits.Single();
        await audit.AuditTask;
        await audit.FilterTask;
        Settle(window!);
        return (window!, audit);
    }

    [Fact]
    public async Task CatalogAuditEntry_ShouldOnlyBeOfferedWithADat()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var dialogs = new HeadlessDialogService();
            var vm = CreateViewModel(dialogs);
            vm.Export.OpenCatalogAuditCommand.CanExecute(null).Should().BeFalse("the audit needs a DAT");

            vm.Directories.DatFilePath = WriteGuiLot();
            await vm.Directories.DatLoadTask;

            vm.Export.OpenCatalogAuditCommand.CanExecute(null).Should().BeTrue("no source nor run is needed");
            await vm.Export.OpenCatalogAuditCommand.ExecuteAsync(null);
            dialogs.ShownCatalogAudits.Should().ContainSingle();
        });
    }

    [Fact]
    public async Task CatalogAuditWindow_ShouldAuditOnOpening_AndShowTheDatsTheGamesAndTheDetail()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var (vm, dialogs) = await CreateAuditViewModelAsync();
            var (window, audit) = await OpenAuditWindowAsync(vm, dialogs);
            try
            {
                audit.HasReport.Should().BeTrue(audit.OutcomeText);
                window.FindControl<StackPanel>("PanelAuditSummary")!.IsVisible.Should().BeTrue();
                window.FindControl<TextBlock>("LblAuditSummary")!.Text.Should().Be(audit.SummaryText);
                window.FindControl<TextBlock>("LblAuditShared")!.IsVisible.Should().BeTrue("the catalog is a lot");
                window.FindControl<StackPanel>("PanelAuditProgress")!.IsVisible.Should().BeFalse();
                window.FindControl<Button>("BtnAuditStop")!.IsVisible.Should().BeFalse();
                window.FindControl<Button>("BtnAuditStart")!.Content.Should().Be(vm.I18n["audit.start_again"]);
                window.FindControl<Button>("BtnAuditExport")!.IsEffectivelyEnabled.Should().BeTrue();

                var dats = window.FindControl<ListBox>("ListAuditDats")!;
                dats.ItemCount.Should().Be(3, "every DAT, then each of the two DATs");
                dats.SelectedIndex.Should().Be(0);

                var grid = window.FindControl<DataGrid>("GridAuditGames")!;
                grid.ItemsSource.Cast<object>().Should().HaveCount(2);
                window.FindControl<Border>("PanelAuditDetail")!.IsVisible.Should().BeFalse("no game is selected");

                // The game of the second DAT goes to the first one in a sort
                audit.Shown = CatalogAuditShown.SortedElsewhere;
                await audit.FilterTask;
                Settle(window);
                var moved = audit.Games.Should().ContainSingle().Subject;
                moved.Dat.Should().Be("Nintendo - Game Boy Color");
                grid.SelectedItem = moved;
                Settle(window);
                audit.SelectedGame.Should().BeSameAs(moved);
                window.FindControl<Border>("PanelAuditDetail")!.IsVisible.Should().BeTrue();
                window.FindControl<SelectableTextBlock>("LblAuditDetailSortedWith")!.Text.Should().Be("Nintendo - Game Boy");
                window.FindControl<SelectableTextBlock>("LblAuditDetailAlsoIn")!.IsVisible.Should().BeTrue();
                window.FindControl<SelectableTextBlock>("LblAuditDetailAnomaly")!.IsVisible.Should().BeFalse();

                // Another DAT, then the search and its cross
                dats.SelectedIndex = 1;
                await audit.FilterTask;
                Settle(window);
                audit.SelectedDat!.Name.Should().Be("Nintendo - Game Boy");
                window.FindControl<TextBox>("EditAuditSearch")!.Text = "nothing like it";
                await audit.FilterTask;
                Settle(window);
                grid.ItemsSource.Cast<object>().Should().BeEmpty();
                var clear = window.FindControl<Button>("BtnClearAuditSearch")!;
                clear.IsVisible.Should().BeTrue();
                clear.Command!.Execute(null);
                await audit.FilterTask;
                Settle(window);
                audit.SearchText.Should().BeEmpty();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task CatalogAuditWindow_ExportButton_ShouldWriteTheReportAndSaySoInTheWindow()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var (vm, dialogs) = await CreateAuditViewModelAsync();
            var (window, audit) = await OpenAuditWindowAsync(vm, dialogs);
            try
            {
                var path = Path.Combine(_tempDir, "audit.json");
                dialogs.NextPickedSaveFile = path;

                await audit.ExportCommand.ExecuteAsync(null);
                Settle(window);

                File.Exists(path).Should().BeTrue();
                var outcome = window.FindControl<TextBlock>("LblAuditOutcome")!;
                outcome.IsVisible.Should().BeTrue();
                outcome.Text.Should().Contain(path);
                outcome.Classes.Should().NotContain("error");
                dialogs.ShownMessages.Should().BeEmpty("a message box could go behind the modal window");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task ClosingTheCatalogAuditWindow_ShouldStopTheAudit()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var (vm, dialogs) = await CreateAuditViewModelAsync();
            CatalogAuditWindow? window = null;
            dialogs.OnShowCatalogAudit = audit =>
            {
                window = new CatalogAuditWindow { DataContext = audit };
                window.Show();
                window.Close();
                return Task.CompletedTask;
            };

            await vm.Export.OpenCatalogAuditCommand.ExecuteAsync(null);
            var audit = dialogs.ShownCatalogAudits.Single();
            await audit.AuditTask;

            audit.IsAuditing.Should().BeFalse();
            audit.HasReport.Should().BeFalse("the audit was stopped by the closing of its window");
            audit.OutcomeText.Should().Be(vm.I18n["audit.stopped"]);
        });
    }

    /// <summary>
    /// The window at its minimum size, its audit done and a game selected, in each language: no button, choice or
    /// line of the footer cut. Measured with the real fonts only (ROMSIEVE_HEADLESS_SKIA=1).
    /// </summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task CatalogAuditWindow_AtItsMinimumSize_ShouldCutNothing(string locale)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        await RunOnUiThreadAsync(async () =>
        {
            var (vm, dialogs) = await CreateAuditViewModelAsync();
            vm.UiLocale = locale;
            var (window, audit) = await OpenAuditWindowAsync(vm, dialogs, atMinimumSize: true);
            try
            {
                window.Bounds.Width.Should().Be(window.MinWidth);
                audit.Shown = CatalogAuditShown.SharedWithOtherDats;
                await audit.FilterTask;
                audit.SelectedGame = audit.Games.First();
                Settle(window);
                audit.Shown.Should().Be(CatalogAuditShown.SharedWithOtherDats, "the list of what to show keeps the choice ({0})", locale);
                audit.SelectedGame.Should().NotBeNull("the game stays selected ({0})", locale);
                window.FindControl<Border>("PanelAuditDetail")!.IsVisible.Should().BeTrue();

                foreach (var name in new[] { "BtnAuditStart", "BtnAuditExport", "BtnAuditClose", "ComboAuditShown" })
                {
                    AssertNotTrimmed(window.FindControl<Control>(name)!, $"{name} ({locale})");
                }

                foreach (var text in window.FindControl<Border>("PanelAuditDetail")!.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t => t.IsEffectivelyVisible && t.Classes.Contains("detail-label")))
                {
                    AssertNotTrimmed(text, $"\"{text.Text}\" ({locale})");
                }

                window.FindControl<DataGrid>("GridAuditGames")!.Bounds.Height.Should().BeGreaterThan(60, "the table keeps some rows ({0})", locale);

                // With the captures of the themes (ROMSIEVE_THEME_CAPTURE_DIR), the window at its minimum size, to look at it
                if (Environment.GetEnvironmentVariable("ROMSIEVE_THEME_CAPTURE_DIR") is { Length: > 0 } outputDir)
                {
                    Directory.CreateDirectory(outputDir);

                    // The first frame captured may be the one rendered before the last changes
                    window.CaptureRenderedFrame();
                    window.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, $"romsieve_catalog_audit_{locale}.png"));
                }
            }
            finally
            {
                window.Close();
            }
        });
    }
}
