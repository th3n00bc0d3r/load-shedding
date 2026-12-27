using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LoadShedding.Core;

namespace LoadShedding;

/// <summary>A notification in the bottom-right corner: a countdown, saving progress, or a short message.</summary>
public partial class AlertWindow : Window
{
    private CancellationTokenSource? _cancel;
    private TimeSpan? _total;
    public event Action? SkipClicked, NowClicked;

    public AlertWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            int round = 2; // DWMWCP_ROUND: Windows 11 draws the rounded corners and shadow
            Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
        };
        SizeChanged += (_, _) => Place();
        Loaded += (_, _) => { Place(); SlideIn(); };
        Closed += (_, _) => { _cancel?.Cancel(); _cancel = null; }; // closing while working means cancel
    }

    private void Place()
    {
        Left = SystemParameters.WorkArea.Right - ActualWidth - 12;
        Top = SystemParameters.WorkArea.Bottom - ActualHeight - 12;
    }

    private void SlideIn()
    {
        if (!SystemParameters.ClientAreaAnimation) return; // animations are turned off in Windows
        BeginAnimation(LeftProperty, new DoubleAnimation(SystemParameters.WorkArea.Right, Left, TimeSpan.FromMilliseconds(260))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    public void Countdown(Outage o, DateTime? actAt, AppSettings s, DateTime now)
    {
        Heading.Text = $"Power goes off in {Span(o.Start - now)}" + (o.Place is { } place ? $" in {place}" : "");
        string verb = s.Mode == PowerMode.Shutdown ? "shutting down" : "hibernating";
        Body.Text = actAt is { } at
            ? $"Saving your work and {verb} in {Span(at - now)}" + (s.PracticeMode ? " (practice)" : "")
            : (s.AutoPowerOff && !o.MayPowerOff ? "These synced times only warn." : "Automatic power-off is off.") + " Save your work and shut down yourself.";
        Skip.Content = actAt is null ? "Dismiss" : "Skip this time";

        var left = (actAt ?? o.Start) - now;
        if (_total is not { } total || left > total) _total = total = left;
        Bar.IsIndeterminate = false;
        Bar.Value = total > TimeSpan.Zero ? Math.Clamp(left / total, 0, 1) : 0;
        Show(bar: true, Skip, Now);
    }

    public void Working(CancellationTokenSource cancel)
    {
        _cancel = cancel;
        Heading.Text = "Saving your work";
        Body.Text = "Please don't type or click until this finishes.";
        Bar.IsIndeterminate = true;
        Dismiss.Visibility = Visibility.Collapsed;
        Show(bar: true, Cancel);
    }

    public void Status(string text) => Body.Text = text;

    public void Message(string heading, string text, TimeSpan? closeAfter = null)
    {
        _cancel = null;
        Heading.Text = heading;
        Body.Text = text;
        Dismiss.Visibility = Visibility.Visible;
        Show(bar: false);
        if (closeAfter is not { } delay) return;
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) => { if (IsMouseOver) return; timer.Stop(); Close(); };
        timer.Start();
    }

    private void Show(bool bar, params UIElement[] buttons)
    {
        Bar.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;
        Buttons.Visibility = buttons.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (UIElement b in Buttons.Children) b.Visibility = buttons.Contains(b) ? Visibility.Visible : Visibility.Collapsed;
    }

    public static string Span(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h" : t.TotalHours >= 1 ? $"{t.Hours}h {t.Minutes}m" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private void OnSkip(object s, RoutedEventArgs e) => SkipClicked?.Invoke();
    private void OnNow(object s, RoutedEventArgs e) => NowClicked?.Invoke();
    private void OnCancel(object s, RoutedEventArgs e) => _cancel?.Cancel();
    private void OnDismiss(object s, RoutedEventArgs e) => Close();
}
