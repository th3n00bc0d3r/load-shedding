using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using LoadShedding.Core;

namespace LoadShedding;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        // An .ico holds several sizes and WPF would pick a small, blurry one.
        Logo.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.MaxBy(f => f.PixelWidth);
        VersionText.Text = "Version " + typeof(AboutWindow).Assembly.GetName().Version!.ToString(3);
    }

    private void OnFolder(object s, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppSettings.Folder);
        Process.Start(new ProcessStartInfo(AppSettings.Folder) { UseShellExecute = true });
    }

    private void OnClose(object s, RoutedEventArgs e) => Close();
}
