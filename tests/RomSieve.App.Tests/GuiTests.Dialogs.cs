using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using RomSieve.App.Services;
using RomSieve.App.Views;

namespace RomSieve.App.Tests;

/// <summary>
/// The dialog service of the application refuses a confirmation it cannot show: it used to accept it, so that a purge
/// asked while no window could show the question went ahead without the user.
/// </summary>
public sealed partial class GuiTests
{
    [Fact]
    public async Task AvaloniaDialogService_ConfirmationOverAHiddenWindow_ShouldBeRefused()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var window = new Window();
            var dialogs = new AvaloniaDialogService(() => window);

            (await dialogs.ShowConfirmationAsync("Purge", "Purge the destination?")).Should().BeFalse();
        });
    }

    [Fact]
    public async Task AvaloniaDialogService_ConfirmationOverAWindowWithoutViewModel_ShouldBeRefused()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var window = new Window();
            window.Show();
            try
            {
                var dialogs = new AvaloniaDialogService(() => window);

                (await dialogs.ShowConfirmationAsync("Purge", "Purge the destination?")).Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>The questions and the outcome of the choice of the files of a torrent: every button shows whole, and the command can be copied.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task TorrentDialogs_ShouldShowTheirButtonsWhole_AndLetTheTextBeSelected(string locale)
    {
        await RunOnUiThreadAsync(async () =>
        {
            var vm = CreateViewModel();
            vm.UiLocale = locale;
            var owner = new MainWindow(vm);
            owner.Show();
            try
            {
                Settle(owner);
                var dialogs = new AvaloniaDialogService(() => owner);
                string Tr(string key, params (string, object?)[] args) => vm.Localization.Tr(key, args);

                // Titles as long as those of a real torrent
                var list = string.Join(Path.DirectorySeparatorChar, "Torrents", "Nintendo - Super Nintendo Entertainment System (RomSieve).txt");
                string outcome = Tr("torrent.summary", ("chosen", 2076), ("total", 2988), ("chosen_size", "525"), ("total_size", "842"))
                    + "\n• " + Tr("torrent.summary_unknown", ("count", 12), ("titles", 3))
                    + "\n• " + Tr("torrent.summary_no_1g1r")
                    + "\n\n" + Tr("log.torrent_selection_written", ("path", list))
                    + "\n\n" + Tr("torrent.aria2_hint", ("path", list));

                await CheckAsync("form", () => dialogs.ShowChoiceAsync(
                    Tr("dialog.torrent_list_title"),
                    Tr("dialog.torrent_list_choice"),
                    [Tr("dialog.torrent_choice_aria2"), Tr("dialog.torrent_choice_paths"), Tr("dialog.torrent_choice_qbittorrent")]));
                await CheckAsync("report", () => dialogs.ShowChoiceAsync(
                    Tr("dialog.torrent_list_title"),
                    Tr("dialog.torrent_report_choice_replace", ("path", list)),
                    [Tr("dialog.torrent_choice_with_report"), Tr("dialog.torrent_choice_without_report")]));
                await CheckAsync("choices", () => dialogs.ShowChoiceAsync(
                    Tr("dialog.torrent_choices_title"),
                    Tr("dialog.torrent_choices_question", ("torrent", "Nintendo - Super Nintendo Entertainment System"), ("left_out", 7),
                        ("names", string.Join(", ", Enumerable.Repeat("Space Quest (Japan) (Beta)", 5)))),
                    [Tr("dialog.torrent_choices_take"), Tr("dialog.torrent_choices_leave")]));
                await CheckAsync("outcome", () => dialogs.ShowInfoAsync(Tr("dialog.torrent_done_title"), outcome));
            }
            finally
            {
                owner.Close();
            }

            async Task CheckAsync(string name, Func<Task> show)
            {
                var shown = show();
                var dialog = owner.OwnedWindows.Should().ContainSingle().Subject;
                Settle(dialog);
                dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Should().ContainSingle();
                foreach (var button in dialog.GetVisualDescendants().OfType<Button>())
                {
                    var corner = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), dialog)!.Value;
                    corner.X.Should().BeLessThanOrEqualTo(dialog.ClientSize.Width, "{0} of {1} ({2})", button.Content, name, locale);
                    corner.Y.Should().BeLessThanOrEqualTo(dialog.ClientSize.Height, "{0} of {1} ({2})", button.Content, name, locale);
                    button.TranslatePoint(new Point(0, 0), dialog)!.Value.X.Should().BeGreaterThanOrEqualTo(0);
                }

                // With the captures of the themes (ROMSIEVE_THEME_CAPTURE_DIR), to look at the dialogs
                if (Environment.GetEnvironmentVariable("ROMSIEVE_THEME_CAPTURE_DIR") is { Length: > 0 } outputDir)
                {
                    Directory.CreateDirectory(outputDir);
                    dialog.CaptureRenderedFrame();
                    dialog.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, $"romsieve_torrent_{name}_{locale}.png"));
                }

                dialog.Close();
                await shown;
            }
        });
    }
}
