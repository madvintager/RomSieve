using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using RomSieve.App.ViewModels;

namespace RomSieve.App.Views;

/// <summary>
/// What changed in a new version (<see cref="UpdateWindowViewModel"/>): the notes are read once the window is open, and
/// closing it stops waiting for them.
/// </summary>
public partial class UpdateWindow : Window
{
    public UpdateWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Opened += OnOpened;
    }

    private UpdateWindowViewModel? Update => DataContext as UpdateWindowViewModel;

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (Update is { } update)
        {
            update.CloseRequested += (_, _) => Close();
            await update.LoadAsync();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        Update?.Stop();
        base.OnClosing(e);
    }

    private void OnLaterClick(object? sender, RoutedEventArgs e) => Close();
}
