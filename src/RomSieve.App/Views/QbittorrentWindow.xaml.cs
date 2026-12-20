using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using RomSieve.App.ViewModels;

namespace RomSieve.App.Views;

/// <summary>
/// The choice of the files of a torrent given to qBittorrent (<see cref="QbittorrentViewModel"/>). While something is
/// under way, closing only stops it: the window stays to say what is left. Closing without having sent asks first when the
/// user would lose boxes changed by hand.
/// </summary>
public partial class QbittorrentWindow : Window
{
    private bool _isConfirming;
    private bool _isConfirmed;

    public QbittorrentWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Opened += OnOpened;
    }

    private async void OnOpened(object? sender, System.EventArgs e)
    {
        if (DataContext is QbittorrentViewModel vm)
        {
            await vm.OpenAsync();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is QbittorrentViewModel vm)
        {
            vm.Stop();

            // The end of the application, or of its main window, is never held back
            if (e.CloseReason is WindowCloseReason.WindowClosing or WindowCloseReason.Undefined && !_isConfirmed)
            {
                if (vm.IsBusy || _isConfirming)
                {
                    e.Cancel = true;
                }
                else if (vm.NeedsCloseConfirmation)
                {
                    e.Cancel = true;
                    _isConfirming = true;

                    // Once this closing is over: the question is a window of its own
                    Dispatcher.UIThread.Post(() => ConfirmClose(vm));
                }
            }
        }

        base.OnClosing(e);
    }

    private async void ConfirmClose(QbittorrentViewModel vm)
    {
        try
        {
            _isConfirmed = await vm.ConfirmCloseAsync();
        }
        finally
        {
            _isConfirming = false;
        }

        if (_isConfirmed)
        {
            Close();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
