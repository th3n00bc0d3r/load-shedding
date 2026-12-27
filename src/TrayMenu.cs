using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using LoadShedding.Core;

namespace LoadShedding;

/// <summary>The right-click menu of the tray icon, drawn in the Windows 11 style.</summary>
internal static class TrayMenu
{
    /// <summary>Opens the menu at the mouse pointer.</summary>
    public static void Open(App app, Outage? next)
    {
        // A tray icon has no window, and a menu only closes on an outside click if its app has focus.
        // So give focus to an invisible owner first; changing focus after opening would close the menu.
        var owner = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Opacity = 0,
            Width = 1, Height = 1, Left = -10000, Top = -10000, ShowInTaskbar = false, Title = "Load Shedding menu",
        };
        owner.Show();
        Native.SetForegroundWindow(new WindowInteropHelper(owner).Handle);

        var menu = Build(app, next);
        menu.PlacementTarget = owner;
        menu.Placement = PlacementMode.MousePoint;
        menu.Closed += (_, _) => owner.Close();
        menu.IsOpen = true;
    }

    private static ContextMenu Build(App app, Outage? next)
    {
        var s = app.Settings;
        var menu = new ContextMenu { MinWidth = 250, StaysOpen = false };

        var title = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        title.Children.Add(new TextBlock
        {
            FontSize = 15, FontWeight = FontWeights.SemiBold,
            Text = next is { } o ? $"Next outage in {AlertWindow.Span(o.Start - DateTime.Now)}" : "No outages scheduled",
        });
        title.Children.Add(new TextBlock
        {
            FontSize = 12, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0),
            Text = next is { } n ? $"{n.Start:dddd} {Clock.Show(n.Start)} to {Clock.Show(n.End)}" : "Open the app to add your times",
        });
        menu.Items.Add(new MenuItem { Header = title, IsHitTestVisible = false, Focusable = false }); // a heading, not a command
        menu.Items.Add(new Separator());

        menu.Items.Add(Item("Open Load Shedding", app.ShowMain, glyph: "\uE8A7"));
        if (next is { } upcoming)
            menu.Items.Add(Toggle("Skip next outage", s.HandledOutage == upcoming.Start, on => app.SetSkipped(upcoming, on)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Toggle("Power off automatically", s.AutoPowerOff, on => app.Change(() => s.AutoPowerOff = on)));
        menu.Items.Add(Toggle("Practice mode", s.PracticeMode, on => app.Change(() => s.PracticeMode = on)));
        menu.Items.Add(Toggle("Start with Windows", Startup.Enabled, on => app.Change(() => Startup.Enabled = on)));
        menu.Items.Add(new Separator());
        menu.Items.Add(app.NewVersion is { } v
            ? Item($"Download version {v}", app.DownloadUpdate, glyph: "\uE896")
            : Item("Check for updates", () => app.ShowAbout(check: true), glyph: "\uE895"));
        menu.Items.Add(Item("About", () => app.ShowAbout(), glyph: "\uE946"));
        menu.Items.Add(Item("Quit", app.Quit, glyph: "\uE7E8"));
        return menu;
    }

    private static MenuItem Item(string text, Action click, string glyph)
    {
        var item = new MenuItem
        {
            Header = text,
            Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 },
        };
        item.Click += (_, _) => click();
        return item;
    }

    private static MenuItem Toggle(string text, bool on, Action<bool> changed)
    {
        var item = new MenuItem { Header = text, IsCheckable = true, IsChecked = on };
        item.Checked += (_, _) => changed(true);
        item.Unchecked += (_, _) => changed(false);
        return item;
    }
}
