using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using RomSieve.App.ViewModels;

namespace RomSieve.App.Views;

/// <summary>
/// The audit of the catalog (<see cref="CatalogAuditViewModel"/>), read only: the audit starts once the window is open,
/// and closing the window (its button, Escape or the close button) stops an audit under way.
/// </summary>
public partial class CatalogAuditWindow : Window
{
    public CatalogAuditWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Opened += OnOpened;
    }

    private CatalogAuditViewModel? Audit => DataContext as CatalogAuditViewModel;

    private void OnOpened(object? sender, System.EventArgs e)
    {
        this.FindControl<TextBox>("EditAuditSearch")?.Focus();
        if (Audit is { HasReport: false } audit && audit.StartCommand.CanExecute(null))
        {
            audit.StartCommand.Execute(null);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        Audit?.Stop();
        base.OnClosing(e);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
