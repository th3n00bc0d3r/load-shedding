using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using LoadShedding.Core;

namespace LoadShedding;

public partial class AboutWindow : Window
{
    private readonly App _app;

    public AboutWindow(App app)
    {
        _app = app;
        InitializeComponent();
        // An .ico holds several sizes and WPF would pick a small, blurry one.
        Logo.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.MaxBy(f => f.PixelWidth);
        VersionText.Text = "Version " + Updates.Current;
        if (_app.NewVersion is not null) ShowResult(true);
    }

    private void OnUpdate(object s, RoutedEventArgs e) { if (_app.NewVersion is null) Check(); else _app.DownloadUpdate(); }

    public async void Check()
    {
        if (!UpdateButton.IsEnabled) return;
        UpdateButton.IsEnabled = false;
        Say("Checking…");
        try { ShowResult(await _app.CheckForUpdatesAsync()); }
        catch (Exception e) { Log.Write(e.ToString()); ShowResult(false); }
        UpdateButton.IsEnabled = true;
    }

    private void ShowResult(bool reached)
    {
        Say(!reached ? "Could not reach GitHub. Check your internet connection and try again."
            : _app.NewVersion is { } v ? $"Version {v} is ready. Download it, then open the file. Your settings stay."
            : "You have the newest version.");
        UpdateButton.Content = _app.NewVersion is { } n ? $"Download version {n}" : "Check for updates";
    }

    private void Say(string text) { UpdateText.Text = text; UpdateText.Visibility = Visibility.Visible; }

    private void OnFolder(object s, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppSettings.Folder);
        Process.Start(new ProcessStartInfo(AppSettings.Folder) { UseShellExecute = true });
    }

    private void OnClose(object s, RoutedEventArgs e) => Close();
}
