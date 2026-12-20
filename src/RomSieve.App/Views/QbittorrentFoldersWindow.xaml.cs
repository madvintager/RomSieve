using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using RomSieve.App.ViewModels;

namespace RomSieve.App.Views;

/// <summary>
/// The folders qBittorrent sees (<see cref="QbittorrentFoldersViewModel"/>). Its result is true once one is chosen; Cancel,
/// Escape and the close button choose none.
/// </summary>
public partial class QbittorrentFoldersWindow : Window
{
    private readonly ListBox? _list;

    public QbittorrentFoldersWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _list = this.FindControl<ListBox>("ListQbittorrentFolders");

        // Before the list and the default button, which would take these keys
        _list?.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        Opened += OnOpened;
    }

    private async void OnOpened(object? sender, System.EventArgs e)
    {
        if (DataContext is QbittorrentFoldersViewModel vm)
        {
            await vm.OpenAsync();
            FocusList();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        (DataContext as QbittorrentFoldersViewModel)?.Stop();
        base.OnClosing(e);
    }

    private async void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || DataContext is not QbittorrentFoldersViewModel vm)
        {
            return;
        }

        // Enter without a folder selected is for the default button, which chooses the folder open
        IAsyncRelayCommand? command = e.Key switch
        {
            Key.Enter when vm.SelectedFolder is not null => vm.OpenSelectedCommand,
            Key.Back => vm.OpenParentCommand,
            _ => null
        };
        if (command is not null)
        {
            e.Handled = true;
            await RunAsync(command);
        }
    }

    private async void OnFolderDoubleTapped(object? sender, TappedEventArgs e)
    {
        // Neither the scroll bar nor the empty space below the folders. The second click takes back the selection of the first.
        if (DataContext is QbittorrentFoldersViewModel vm
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: string name })
        {
            vm.SelectedFolder = name;
            await RunAsync(vm.OpenSelectedCommand);
        }
    }

    private async Task RunAsync(IAsyncRelayCommand command)
    {
        if (command.CanExecute(null))
        {
            await command.ExecuteAsync(null);
            FocusList();
        }
    }

    // The line that had the focus is gone with the folder that was open
    private void FocusList()
    {
        _list?.UpdateLayout();
        (_list?.ContainerFromIndex(0) ?? _list)?.Focus();
    }

    private void OnChooseClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
