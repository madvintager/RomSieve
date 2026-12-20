using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using RomSieve.App.ViewModels;

namespace RomSieve.App.Views;

/// <summary>
/// The files of a torrent unknown to the DAT (<see cref="TorrentUnknownViewModel"/>), to check before the list is written or
/// the choice is sent to qBittorrent. Its result is true for « Write the list » or « Continue »; Cancel, Escape and the close button stop the whole choice.
/// </summary>
public partial class TorrentUnknownWindow : Window
{
    public TorrentUnknownWindow()
    {
        AvaloniaXamlLoader.Load(this);

        // Before the table, whose own keys would take it
        this.FindControl<DataGrid>("GridTorrentUnknown")?.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Space changes the boxes of the lines selected, as in the table of the results.</summary>
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || e.KeyModifiers != KeyModifiers.None || sender is not DataGrid grid)
        {
            return;
        }

        var rows = grid.SelectedItems.OfType<TorrentUnknownRowViewModel>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var isChecked = !rows.TrueForAll(row => row.IsChecked);
        foreach (var row in rows)
        {
            row.IsChecked = isChecked;
        }

        e.Handled = true;
    }

    private void OnWriteClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
