using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RomSieve.App.Services;
using RomSieve.App.ViewModels;
using RomSieve.App.Views;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.App.Tests;

/// <summary>
/// The window that gives qBittorrent the files chosen in a torrent: its fields and its buttons, its closing, and nothing
/// cut at its minimum size, in each language.
/// </summary>
public sealed partial class GuiTests
{
    private static QbittorrentService CreateQbittorrentService(TempDirectoryFixture tmp, FakeQbittorrent fake) =>
        new(tmp.GetFilePath(QbittorrentService.SettingsFileName), new HttpClient(fake, disposeHandler: false), new TorrentReader());

    private static QbittorrentViewModel CreateQbittorrent(
        TempDirectoryFixture tmp, FakeQbittorrent fake, MainViewModel main, AvaloniaDialogService dialogs, int changedBoxes = 0)
    {
        var path = tmp.GetFilePath("set.torrent");
        var selection = QbittorrentViewModelTests.WriteSelection(path);
        fake.Add = _ => QbittorrentViewModelTests.InQbittorrent(selection, 1, 1, 1);
        return new QbittorrentViewModel(
            CreateQbittorrentService(tmp, fake),
            dialogs,
            main.Localization,
            new QbittorrentSendRequest(path, selection, OneGameOneRomState.Active, string.Empty, changedBoxes),
            (_, _) => { });
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        // What the condition triggers has run too, even when it is already met
        var tries = 0;
        do
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        while (!condition() && ++tries < 1000);

        condition().Should().BeTrue();
    }

    [Fact]
    public async Task QbittorrentWindow_ShouldConnectAtOnceToAnAddressKept_ThenSend()
    {
        using var tmp = new TempDirectoryFixture();
        await RunOnUiThreadAsync(async () =>
        {
            var main = CreateViewModel();
            var owner = new MainWindow(main);
            owner.Show();
            try
            {
                var fake = new FakeQbittorrent();
                var dialogs = new AvaloniaDialogService(() => owner);
                CreateQbittorrentService(tmp, fake).SaveConnection(QbittorrentConnection.Create("http://127.0.0.1:8090"));
                var vm = CreateQbittorrent(tmp, fake, main, dialogs, changedBoxes: 1);
                var shown = dialogs.ShowQbittorrentAsync(vm);
                var window = owner.OwnedWindows.Should().ContainSingle().Subject;
                await WaitUntilAsync(() => vm is { IsBusy: false, ConnectionText.Length: > 0 });
                Settle(window);

                window.FindControl<TextBox>("EditQbittorrentAddress")!.Text.Should().Be("http://127.0.0.1:8090/");
                window.FindControl<TextBox>("EditQbittorrentApiKey")!.PasswordChar.Should().Be('●');
                window.FindControl<TextBox>("EditQbittorrentSavePath")!.Watermark.Should().Be("/downloads");
                var send = window.FindControl<Button>("BtnQbittorrentSend")!;
                send.IsEffectivelyEnabled.Should().BeTrue();

                send.Command!.Execute(null);
                await WaitUntilAsync(() => vm is { IsBusy: false, OutcomeText.Length: > 0 });
                Settle(window);
                vm.IsOutcomeError.Should().BeFalse();
                send.IsEffectivelyEnabled.Should().BeFalse();
                fake.Torrents.Should().ContainSingle();

                // The choice is sent: nothing is lost, nothing is asked
                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                await shown.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                owner.Close();
            }
        });
    }

    [Fact]
    public async Task QbittorrentWindow_ClosedWithoutSending_ShouldAskAboveItselfBeforeLosingTheBoxes()
    {
        using var tmp = new TempDirectoryFixture();
        await RunOnUiThreadAsync(async () =>
        {
            var main = CreateViewModel();
            var owner = new MainWindow(main);
            owner.Show();
            try
            {
                var dialogs = new AvaloniaDialogService(() => owner);
                var fake = new FakeQbittorrent();
                var shown = dialogs.ShowQbittorrentAsync(CreateQbittorrent(tmp, fake, main, dialogs, changedBoxes: 2));
                var window = owner.OwnedWindows.Should().ContainSingle().Subject;
                Settle(window);
                fake.Requests.Should().BeEmpty("no connection succeeded before");

                async Task<Window> AskAsync()
                {
                    // Twice: a second click asks nothing more
                    window.Close();
                    window.Close();
                    await WaitUntilAsync(() => window.OwnedWindows.Count > 0);
                    var question = window.OwnedWindows.Should().ContainSingle().Subject;
                    Settle(question);
                    return question;
                }

                var question = await AskAsync();
                question.Title.Should().Be("Fermer sans envoyer ?");
                question.Close();
                await WaitUntilAsync(() => window.OwnedWindows.Count == 0);
                window.IsVisible.Should().BeTrue("the question was not accepted");

                question = await AskAsync();
                question.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Oui")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => shown.IsCompleted);
            }
            finally
            {
                owner.Close();
            }
        });
    }

    [Fact]
    public async Task QbittorrentWindow_Browse_ShouldShowTheFoldersOfQbittorrentAboveIt()
    {
        using var tmp = new TempDirectoryFixture();
        await RunOnUiThreadAsync(async () =>
        {
            var main = CreateViewModel();
            var owner = new MainWindow(main);
            owner.Show();
            try
            {
                var fake = new FakeQbittorrent { Folders = ["/downloads/Amiga/Games", "/downloads/MSX"] };
                var dialogs = new AvaloniaDialogService(() => owner);
                var vm = CreateQbittorrent(tmp, fake, main, dialogs);
                vm.Address = "http://192.168.1.5:8080";
                _ = dialogs.ShowQbittorrentAsync(vm);
                var window = owner.OwnedWindows.Should().ContainSingle().Subject;
                await vm.ConnectAsync();
                Settle(window);
                var browse = window.FindControl<Button>("BtnQbittorrentBrowse")!;
                browse.IsEffectivelyEnabled.Should().BeTrue();

                async Task<(Window Window, QbittorrentFoldersViewModel Folders, ListBox List)> BrowseAsync()
                {
                    browse.Command!.Execute(null);
                    var opened = window.OwnedWindows.Should().ContainSingle().Subject;
                    var folders = (QbittorrentFoldersViewModel)opened.DataContext!;
                    await WaitUntilAsync(() => folders is { IsBusy: false, Path.Length: > 0 });
                    Settle(opened);
                    return (opened, folders, opened.FindControl<ListBox>("ListQbittorrentFolders")!);
                }

                // With the mouse: a double click opens, a click selects, another one takes the selection back
                var (dialog, folders, list) = await BrowseAsync();
                folders.Path.Should().Be("/downloads");
                Point CenterOf(int index)
                {
                    var line = list.ContainerFromIndex(index)!;
                    return line.TranslatePoint(line.Bounds.WithX(0).WithY(0).Center, dialog)!.Value;
                }

                void Click(Point point)
                {
                    dialog.MouseDown(point, MouseButton.Left);
                    dialog.MouseUp(point, MouseButton.Left);
                }

                var amiga = CenterOf(0);
                Click(amiga);
                folders.ChosenPath.Should().Be("/downloads/Amiga");
                Click(amiga);
                await WaitUntilAsync(() => !folders.IsBusy && folders.Path == "/downloads/Amiga");
                Settle(dialog);
                folders.ChosenPath.Should().Be("/downloads/Amiga", "nothing is selected in the folder just open");
                folders.Folders.Should().Equal("Games");

                // With the keyboard: Backspace goes up, the arrows select, Enter opens, then chooses
                dialog.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
                await WaitUntilAsync(() => !folders.IsBusy && folders.Path == "/downloads");
                Settle(dialog);
                dialog.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                folders.SelectedFolder.Should().Be("MSX");
                dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                await WaitUntilAsync(() => !folders.IsBusy && folders.Path == "/downloads/MSX");
                Settle(dialog);
                dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                await WaitUntilAsync(() => window.OwnedWindows.Count == 0);
                window.FindControl<TextBox>("EditQbittorrentSavePath")!.Text.Should().Be("/downloads/MSX");

                (dialog, _, _) = await BrowseAsync();
                dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                await WaitUntilAsync(() => window.OwnedWindows.Count == 0);
                vm.SavePath.Should().Be("/downloads/MSX");
                window.IsVisible.Should().BeTrue();
            }
            finally
            {
                owner.Close();
            }
        });
    }

    /// <summary>Measured with the real fonts only (ROMSIEVE_HEADLESS_SKIA=1).</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task QbittorrentFoldersWindow_AtItsMinimumSize_ShouldCutNothing(string locale)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        using var tmp = new TempDirectoryFixture();
        await RunOnUiThreadAsync(async () =>
        {
            var main = CreateViewModel();
            main.UiLocale = locale;
            var fake = new FakeQbittorrent
            {
                DefaultSavePath = "/data/torrents",
                Folders = [.. new[] { "Amiga", "Amstrad CPC", "Atari ST", "Commodore 64", "Game Boy", "Mega Drive", "MSX", "MSX2", "Neo Geo", "PlayStation", "Saturn", "Super Nintendo", "ZX Spectrum" }.Select(f => "/data/torrents/" + f)]
            };
            var service = CreateQbittorrentService(tmp, fake);
            var preview = await service.PrepareAsync(QbittorrentConnection.Create("http://192.168.1.5:8080"), QbittorrentViewModelTests.WriteSelection(tmp.GetFilePath("set.torrent")));
            var vm = new QbittorrentFoldersViewModel(service, main.Localization, preview, "/data/torrents/roms/Commodore Amiga - Games");
            var window = new QbittorrentFoldersWindow { DataContext = vm };
            window.Show();

            void Capture(string name)
            {
                Settle(window);
                if (Environment.GetEnvironmentVariable("ROMSIEVE_THEME_CAPTURE_DIR") is { Length: > 0 } outputDir)
                {
                    Directory.CreateDirectory(outputDir);
                    window.CaptureRenderedFrame();
                    window.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, $"romsieve_qbittorrent_folders_{name}_{locale}.png"));
                }
            }

            try
            {
                await WaitUntilAsync(() => vm is { IsBusy: false, Path.Length: > 0 });
                vm.SelectedFolder = "MSX2";
                MainWindow.ApplyTheme(UiTheme.Dark);
                Capture("dark");
                MainWindow.ApplyTheme(UiTheme.Light);
                Capture("light");
                (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
                Capture("minimum");
                foreach (var name in new[] { "BtnQbittorrentFoldersParent", "BtnQbittorrentFoldersChoose", "BtnQbittorrentFoldersCancel" })
                {
                    AssertNotTrimmed(window.FindControl<Control>(name)!, $"{name} ({locale})");
                }

                window.FindControl<ListBox>("ListQbittorrentFolders")!.Bounds.Height.Should().BeGreaterThan(60, "folders show ({0})", locale);
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
                window.Close();
            }
        });
    }

    [Fact]
    public async Task QbittorrentWindow_ClosedWhileItConnects_ShouldStopAndStay()
    {
        using var tmp = new TempDirectoryFixture();
        await RunOnUiThreadAsync(async () =>
        {
            var fake = new FakeQbittorrent
            {
                Intercept = async (_, ct) =>
                {
                    await Task.Delay(Timeout.Infinite, ct);
                    return null;
                }
            };
            var vm = CreateQbittorrent(tmp, fake, CreateViewModel(), new AvaloniaDialogService(() => null));
            var window = new QbittorrentWindow { DataContext = vm };
            window.Show();
            try
            {
                vm.ConnectCommand.Execute(null);
                await WaitUntilAsync(() => fake.Requests.Count > 0);
                window.Close();
                window.IsVisible.Should().BeTrue();
                await WaitUntilAsync(() => !vm.IsBusy);
            }
            finally
            {
                window.Close();
            }

            window.IsVisible.Should().BeFalse();
        });
    }

    /// <summary>Measured with the real fonts only (ROMSIEVE_HEADLESS_SKIA=1).</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task QbittorrentWindow_AtItsMinimumSize_ShouldCutNothing(string locale)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        using var tmp = new TempDirectoryFixture();
        await RunOnUiThreadAsync(async () =>
        {
            var main = CreateViewModel();
            main.UiLocale = locale;
            var fake = new FakeQbittorrent();
            var vm = CreateQbittorrent(tmp, fake, main, new AvaloniaDialogService(() => null));
            var window = new QbittorrentWindow { DataContext = vm };
            var (width, height) = (window.Width, window.Height);
            window.Show();

            // With the captures of the themes (ROMSIEVE_THEME_CAPTURE_DIR), to look at the window
            void Capture(string name)
            {
                Settle(window);
                if (Environment.GetEnvironmentVariable("ROMSIEVE_THEME_CAPTURE_DIR") is { Length: > 0 } outputDir)
                {
                    Directory.CreateDirectory(outputDir);
                    window.CaptureRenderedFrame();
                    window.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, $"romsieve_qbittorrent_{name}_{locale}.png"));
                }
            }

            try
            {
                // Another computer that refuses, with a key that travels in clear: the longest texts
                fake.Intercept = (_, _) => Task.FromResult<HttpResponseMessage?>(FakeQbittorrent.Text("Forbidden", HttpStatusCode.Forbidden));
                vm.Address = "http://192.168.1.5:8080";
                vm.ApiKey = "qbt_TestKey0123456789abcdefghijk";
                await vm.ConnectAsync();
                Capture("refused");

                // Then a torrent it already has, with other files checked
                fake.Intercept = null;
                fake.Torrents.Add(fake.Add([])!);
                fake.Torrents[0].Files[0].Priority = 0;
                vm.ApiKey = string.Empty;
                await vm.ConnectAsync();
                MainWindow.ApplyTheme(UiTheme.Dark);
                Capture("present_dark");
                MainWindow.ApplyTheme(UiTheme.Light);
                Capture("present");

                (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
                Capture("minimum");
                foreach (var name in new[]
                {
                    "BtnQbittorrentSend", "BtnQbittorrentClose", "BtnQbittorrentTest", "BtnQbittorrentBrowse",
                    "LblQbittorrentAddress", "LblQbittorrentApiKey", "RadioQbittorrentKeep", "RadioQbittorrentReplace"
                })
                {
                    AssertNotTrimmed(window.FindControl<Control>(name)!, $"{name} ({locale})");
                }

                window.FindControl<TextBox>("EditQbittorrentAddress")!.Bounds.Width.Should().BeGreaterThan(200, "the address shows ({0})", locale);
                (window.Width, window.Height) = (width, height);
                await vm.SendAsync();
                vm.IsOutcomeError.Should().BeFalse();
                Capture("sent");
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
                window.Close();
            }
        });
    }
}
