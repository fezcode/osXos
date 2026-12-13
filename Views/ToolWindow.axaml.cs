using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Markup.Xaml;
using OsXos.Services;
using OsXos.ViewModels;

namespace OsXos.Views;

/// <summary>
/// The one window every tool opens in. It carries no tool-specific code: the stages,
/// the steps, the found list and the result all come from the view model, so adding a
/// tool never means touching a view.
/// </summary>
public partial class ToolWindow : Window
{
    public ToolWindow()
    {
        InitializeComponent();
        Opened += (_, _) => FitTheatreToScreen();

        DataContextChanged += (_, _) =>
        {
            if (DataContext is ToolWindowViewModel vm) vm.CloseRequested += Close;
        };

        // A window closed mid-inspection would otherwise leave the scan running
        // against a view model nothing is watching any more.
        Closed += (_, _) =>
        {
            if (DataContext is ToolWindowViewModel vm) vm.Cancel();
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    void OnTickAll(object? sender, RoutedEventArgs e) => (DataContext as ToolWindowViewModel)?.SetVisible(true);
    void OnTickNone(object? sender, RoutedEventArgs e) => (DataContext as ToolWindowViewModel)?.SetVisible(false);

    // The whole row is the target, not just the 18px box. A tap that landed on the
    // box has already flipped it, so that one is left alone.
    void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: PreviewRow { CanPick: true } row }) return;
        if (e.Source is Visual source && source.FindAncestorOfType<CheckBox>(includeSelf: true) is not null) return;
        row.IsChecked = !row.IsChecked;
    }

    async void OnCopyReport(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ToolWindowViewModel vm || Clipboard is null || sender is not Button button) return;
        try
        {
            await Clipboard.SetTextAsync(vm.ReportText());
            button.Content = "Copied";
        }
        catch
        {
            button.Content = "Could not copy";
        }
    }

    void OnTheatreTitlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    void FitTheatreToScreen()
    {
        if (!ThemeManager.Appearance.IsTheatre || Screens.ScreenFromWindow(Owner ?? this) is not { } screen) return;
        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        SetCurrentValue(WidthProperty, Math.Min(Width, area.Width / scale - 24));
        SetCurrentValue(HeightProperty, Math.Min(Height, area.Height / scale - 24));
        Position = new PixelPoint(
            Math.Clamp(Position.X, area.X + 12, Math.Max(area.X + 12, area.Right - (int)(Width * scale) - 12)),
            Math.Clamp(Position.Y, area.Y + 12, Math.Max(area.Y + 12, area.Bottom - (int)(Height * scale) - 12)));
    }
}
