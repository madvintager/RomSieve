using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using RomSieve.App.Controls;
using RomSieve.App.ViewModels;
using RomSieve.App.Views;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.App.Tests;

/// <summary>
/// The window of what changed in a new version: opened by the banner, it reads the notes once open, draws their headings,
/// lists, bold and code, and stops waiting for them when it is closed; nothing cut at its minimum size, in each language.
/// </summary>
public sealed partial class GuiTests
{
    private static readonly UpdateInfo GuiRelease = new(
        "v1.6.0",
        "1.6.0",
        "https://github.com/madvintager/romsieve/releases/tag/v1.6.0",
        Body: """
            RomSieve 1.6.0 reads the data of RetroAchievements: 1G1R can prefer, among the releases of a game, the one whose
            achievements trigger, and a filter can keep only those.

            ## New

            ### RetroAchievements

            - **The release that has achievements.** [RetroAchievements](https://retroachievements.org) only triggers the
              achievements of a game with the dumps it recognizes, from their hash.
            - **On the command line**: `romsieve-cli retroachievements status` shows the downloaded data, and
              `romsieve-cli retroachievements update` downloads the systems of the No-Intro DATs of your settings.
              - The key comes from the `ROMSIEVE_RA_API_KEY` environment variable, or from the file the interface saves;
                no option takes it, so that it never stays in the history of the shell.
            """,
        PublishedAt: new DateTimeOffset(2026, 12, 9, 11, 44, 35, TimeSpan.Zero));

    private static readonly UpdateInfo GuiOlderRelease = new(
        "v1.5.0",
        "1.5.0",
        "https://github.com/madvintager/romsieve/releases/tag/v1.5.0",
        Body: "## Fixed\n\n- A **skipped** version.",
        PublishedAt: new DateTimeOffset(2026, 11, 30, 20, 36, 22, TimeSpan.Zero));

    /// <summary>GitHub with a new release; the list of the releases only comes once <see cref="Answer"/> completes.</summary>
    private sealed class NewReleaseService : IUpdateCheckService
    {
        public TaskCompletionSource<ReleaseListResult> Answer { get; } = new();

        public Task<UpdateCheckResult> CheckForUpdatesAsync(string? currentVersion = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(UpdateCheckResult.Available("1.4.0", GuiRelease));

        public Task<ReleaseListResult> GetReleasesSinceAsync(string? currentVersion = null, CancellationToken cancellationToken = default) =>
            Answer.Task.WaitAsync(cancellationToken);
    }

    private static UpdateWindow ShowUpdateWindow(UpdateWindowViewModel update, bool atMinimumSize = false)
    {
        var window = new UpdateWindow { DataContext = update };
        if (atMinimumSize)
        {
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
        }

        window.Show();
        Settle(window);
        return window;
    }

    private static List<ReleaseNoteTextBlock> NoteTexts(Window window) =>
        window.GetVisualDescendants().OfType<ReleaseNoteTextBlock>().ToList();

    [Fact]
    public async Task UpdateBanner_ShouldOpenTheWindowThatDrawsTheNotes()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var dialogs = new HeadlessDialogService();
            var service = new NewReleaseService();
            var vm = TestMainViewModel.Create(dialogs, _isolatedConfigPath, service);
            await vm.Updates.RunStartupCheckAsync();
            var main = new MainWindow(vm);
            main.Show();
            UpdateWindow? window = null;
            try
            {
                Settle(main);
                var view = main.FindControl<Button>("BtnViewUpdate")!;
                view.IsEffectivelyVisible.Should().BeTrue();
                view.Content.Should().Be(vm.I18n["update.btn_view_notes"]);
                view.Command!.Execute(null);

                window = ShowUpdateWindow(dialogs.ShownUpdates.Should().ContainSingle().Subject);
                window.FindControl<StackPanel>("PanelUpdateLoading")!.IsVisible.Should().BeTrue();
                window.FindControl<ItemsControl>("ListUpdateNotes")!.ItemCount.Should().Be(1, "the check has read the notes of the new version");

                service.Answer.SetResult(new ReleaseListResult([GuiRelease, GuiOlderRelease]));
                Settle(window);

                window.FindControl<StackPanel>("PanelUpdateLoading")!.IsVisible.Should().BeFalse();
                window.FindControl<TextBlock>("LblUpdateMessage")!.IsVisible.Should().BeFalse();
                window.FindControl<ItemsControl>("ListUpdateNotes")!.ItemCount.Should().Be(2);

                var texts = NoteTexts(window);
                var title = texts.Single(t => t.Inlines!.Text == "New");
                title.FontWeight.Should().Be(FontWeight.SemiBold);
                title.FontSize.Should().BeGreaterThan(texts[0].FontSize);
                var command = texts.Single(t => t.Inlines!.Text!.StartsWith("On the command line", StringComparison.Ordinal));
                var runs = command.Inlines!.OfType<Avalonia.Controls.Documents.Run>().ToList();
                runs[0].FontWeight.Should().Be(FontWeight.SemiBold);
                runs[1].FontWeight.Should().Be(FontWeight.Normal);
                runs[2].FontFamily.Should().NotBe(runs[1].FontFamily, "code has a fixed width");
                var nested = texts.Single(t => t.Inlines!.Text!.StartsWith("The key comes", StringComparison.Ordinal));
                nested.TranslatePoint(default, window)!.Value.X.Should().BeGreaterThan(command.TranslatePoint(default, window)!.Value.X);

                command.SelectAll();
                command.SelectedText.Should().StartWith("On the command line: romsieve-cli", "the notes can be copied");
            }
            finally
            {
                window?.Close();
                main.Close();
            }
        });
    }

    [Fact]
    public async Task UpdateWindow_ShouldCloseOnIgnoreAndOnEscape()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var dialogs = new HeadlessDialogService();
            var vm = TestMainViewModel.Create(dialogs, _isolatedConfigPath, new NewReleaseService());
            await vm.Updates.CheckForUpdatesAsync();
            await vm.Updates.ShowReleaseNotesAsync();

            // Closed while GitHub has not answered: the notes are no longer waited for
            var later = ShowUpdateWindow(dialogs.ShownUpdates[0]);
            dialogs.ShownUpdates[0].IsLoading.Should().BeTrue();
            later.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle(later);
            later.IsVisible.Should().BeFalse();
            dialogs.ShownUpdates[0].IsLoading.Should().BeFalse();
            dialogs.ShownUpdates[0].HasMessage.Should().BeFalse();
            vm.Updates.IsNotificationVisible.Should().BeTrue("Later keeps the banner");

            var ignored = ShowUpdateWindow(dialogs.ShownUpdates[1]);
            await dialogs.ShownUpdates[1].IgnoreVersionCommand.ExecuteAsync(null);
            Settle(ignored);
            ignored.IsVisible.Should().BeFalse();
            vm.Updates.IsNotificationVisible.Should().BeFalse();
            vm.Updates.IgnoredVersion.Should().Be("1.6.0");
        });
    }

    /// <summary>
    /// The window at its minimum size, in each language: no button cut or over another, no text of the notes wider than
    /// its room. Measured with the real fonts only (ROMSIEVE_HEADLESS_SKIA=1).
    /// </summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task UpdateWindow_AtItsMinimumSize_ShouldCutNothing(string locale)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        await RunOnUiThreadAsync(async () =>
        {
            var dialogs = new HeadlessDialogService();
            var service = new NewReleaseService();
            var vm = TestMainViewModel.Create(dialogs, _isolatedConfigPath, service);
            vm.UiLocale = locale;
            service.Answer.SetResult(new ReleaseListResult([GuiRelease, GuiOlderRelease]));
            await vm.Updates.CheckForUpdatesAsync();
            var window = ShowUpdateWindow(dialogs.ShownUpdates.Single(), atMinimumSize: true);
            try
            {
                foreach (var name in new[] { "BtnUpdateOpenPage", "BtnUpdateIgnore", "BtnUpdateLater" })
                {
                    AssertNotTrimmed(window.FindControl<Control>(name)!, $"{name} ({locale})");
                }

                var openPage = window.FindControl<Button>("BtnUpdateOpenPage")!;
                var ignore = window.FindControl<Button>("BtnUpdateIgnore")!;
                ignore.TranslatePoint(default, window)!.Value.X.Should().BeGreaterThan(
                    openPage.TranslatePoint(default, window)!.Value.X + openPage.Bounds.Width, "the buttons stay apart ({0})", locale);
                var scroll = window.FindControl<ScrollViewer>("ScrollUpdateNotes")!;
                scroll.Extent.Width.Should().BeLessThanOrEqualTo(scroll.Viewport.Width);
                scroll.Extent.Height.Should().BeGreaterThan(scroll.Viewport.Height, "long notes scroll");

                // With the captures of the themes (ROMSIEVE_THEME_CAPTURE_DIR), the window at both sizes, to look at it
                if (Environment.GetEnvironmentVariable("ROMSIEVE_THEME_CAPTURE_DIR") is { Length: > 0 } outputDir)
                {
                    Directory.CreateDirectory(outputDir);
                    window.CaptureRenderedFrame();
                    window.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, $"romsieve_update_min_{locale}.png"));

                    var dark = new UpdateWindow { DataContext = dialogs.ShownUpdates.Single(), RequestedThemeVariant = ThemeVariant.Dark };
                    dark.Show();
                    Settle(dark);
                    dark.CaptureRenderedFrame();
                    dark.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, $"romsieve_update_{locale}_dark.png"));
                    dark.Close();
                }
            }
            finally
            {
                window.Close();
            }
        });
    }
}
