using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LoadShedding.Core;

namespace LoadShedding;

public partial class MainWindow : Window
{
    private readonly App _app;
    private bool _toldAboutTray;

    public MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        foreach (var d in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            DayPanel.Children.Add(new CheckBox { Content = d.ToString()[..3], Tag = d, IsChecked = true, MinWidth = 66 });
        OnceDate.SelectedDate = DateTime.Today;

        var s = app.Settings;
        NotifyBox.Text = s.NotifyMinutes.ToString();
        ShutdownBox.Text = s.ShutdownMinutes.ToString();
        ShutdownMode.IsChecked = s.Mode == PowerMode.Shutdown;
        HibernateMode.IsChecked = s.Mode == PowerMode.Hibernate;
        Clock12.IsChecked = Clock.Use12;
        Clock24.IsChecked = !Clock.Use12;
        (StartBox.Text, EndBox.Text) = (Clock.Show(new TimeOnly(14, 0)), Clock.Show(new TimeOnly(15, 0)));
        SyncToggles();
        RefreshSlots();
        RefreshSync();
    }

    /// <summary>Shows the settings that can also be changed from the tray menu.</summary>
    public void SyncToggles()
    {
        AutoBox.IsChecked = _app.Settings.AutoPowerOff;
        PracticeBox.IsChecked = _app.Settings.PracticeMode;
        StartupBox.IsChecked = Startup.Enabled;
        UpdatesBox.IsChecked = _app.Settings.CheckForUpdates;
    }

    public void ShowNext(Outage? next, DateTime now, bool handled)
    {
        if (next is not { } o)
        {
            NextHeading.Text = "No outages scheduled";
            NextDetail.Text = "Sign in to sync your area's times, or add them below.";
            return;
        }
        var s = _app.Settings;
        NextHeading.Text = $"Next outage in {AlertWindow.Span(o.Start - now)}";
        NextDetail.Text = $"{o.Start:dddd} {Clock.Show(o.Start)} to {Clock.Show(o.End)}{(o.Place is null ? "" : ", " + o.Place)}. " + (handled ? "Already handled or skipped; no further action."
            : $"Warning at {Clock.Show(o.Start.AddMinutes(-s.NotifyMinutes))}" + (s.AutoPowerOff && o.MayPowerOff ? $", power-off at {Clock.Show(o.Start.AddMinutes(-s.ShutdownMinutes))}." : s.AutoPowerOff ? ". These synced times only warn." : "."))
            + (s.PracticeMode ? " Practice mode is on." : "");
    }

    /// <summary>Shows the account, the synced places and what each may do.</summary>
    public void RefreshSync()
    {
        bool on = _app.SignedIn;
        var sync = _app.Sync;
        var places = sync.Places;
        SyncIntro.Visibility = Seen(!on && places.Count == 0);
        SignInButton.Visibility = Seen(!on);
        SignInButton.Content = _app.SigningIn ? "Cancel sign-in" : "Sign in";
        PlacesButton.Visibility = SyncButton.Visibility = Seen(on);
        SignOutButton.Visibility = Seen(on || places.Count > 0);
        SignOutButton.Content = on ? "Sign out" : "Remove synced times";
        SyncedPowerBox.Visibility = SyncedPowerNote.Visibility = Seen(places.Count > 0);
        SyncedPowerBox.IsChecked = _app.Settings.SyncedPowerOff;

        string text = _app.SyncStatus;
        if (sync.SyncedAt is { } at && DateTime.UtcNow - at > SyncState.Outdated) text = $"These times were last updated on {at.ToLocalTime():d MMMM}. They may be out of date. " + text;
        if (on && places.Count == 0 && sync.SyncedAt is not null) text = "You have no saved places yet. Choose them on the website, then sync. " + text;
        SyncText.Text = text;
        SyncText.Visibility = Seen(text != "");

        PlacePanel.Children.Clear();
        foreach (var p in places) PlacePanel.Children.Add(PlaceRow(p));
    }

    private static Visibility Seen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private StackPanel PlaceRow(SyncedPlace p)
    {
        var sync = _app.Sync;
        var choice = sync.Choice(p);
        var row = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var use = new CheckBox { Content = new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, IsChecked = choice.Use };
        use.Click += (_, _) => Choose(p, use.IsChecked == true, choice.Level);
        row.Children.Add(use);

        void Line(string text, double opacity = 0.75) => row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = opacity, Margin = new Thickness(28, 0, 0, 2) });
        Line(p.Trust switch
        {
            "official" => $"Official timetable: {p.Source}, {p.Edition:MMMM yyyy}.",
            "old" => $"Official timetable: {p.Source}, {p.Edition:MMMM yyyy}. It is old, so it only warns.",
            "verified" => "Checked by a moderator.",
            "confirmed" => "Confirmed by people nearby.",
            _ => "Not confirmed yet, so it only warns.",
        });

        if (p.Levels is { } levels)
        {
            var line = new WrapPanel { Margin = new Thickness(28, 4, 0, 4) };
            line.Children.Add(new TextBlock { Text = "Hours cut a day where you live", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            var box = new ComboBox { MinWidth = 110 };
            System.Windows.Automation.AutomationProperties.SetName(box, "Hours cut a day in " + p.Name);
            box.Items.Add(new ComboBoxItem { Content = "Choose" });
            foreach (var key in levels.Keys.OrderBy(int.Parse)) box.Items.Add(new ComboBoxItem { Content = key + " hours", Tag = key });
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (string?)i.Tag == choice.Level);
            box.SelectionChanged += (_, _) => Choose(p, choice.Use, (string?)((ComboBoxItem)box.SelectedItem).Tag);
            line.Children.Add(box);
            row.Children.Add(line);
        }
        if (!choice.Use) return row;

        if (sync.CutsOf(p) is not { } cuts) { Line("Choose the hours above to get warnings.", 1); return row; }
        var today = DateTime.Today;
        var list = sync.Outages(DateTime.Now, false, p).Where(o => o.End > today && o.Start < today.AddDays(1)).OrderBy(o => o.Start).Select(o => $"{Clock.Show(o.Start)}–{Clock.Show(o.End)}").ToList();
        Line(cuts.Length == 0 ? "No cut times are known yet." : list.Count == 0 ? "No cuts today." : "Today: " + string.Join(", ", list));
        if (_app.Settings.SyncedPowerOff && p.IsTrusted && sync.IsSettling(p, DateTime.UtcNow))
        {
            var settled = (choice.TimesSince + SyncState.Settling).ToLocalTime();
            var line = new WrapPanel { Margin = new Thickness(28, 4, 0, 0) };
            line.Children.Add(new TextBlock { Text = $"New times. They only warn until {settled:ddd} {Clock.Show(settled)}.", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            var accept = new Button { Content = "Accept now" };
            accept.Click += (_, _) => Choose(p, true, choice.Level);
            line.Children.Add(accept);
            row.Children.Add(line);
        }
        return row;
    }

    private void Choose(SyncedPlace p, bool use, string? level)
    {
        _app.Sync.Choose(p, use, level, DateTime.UtcNow);
        _app.SaveSync();
        RefreshSync();
    }

    private void OnSyncedPower(object sender, RoutedEventArgs e)
    {
        _app.Change(() => _app.Settings.SyncedPowerOff = SyncedPowerBox.IsChecked == true);
        RefreshSync();
    }
    private void OnSignIn(object sender, RoutedEventArgs e) => _ = _app.SignInAsync();
    private void OnSync(object sender, RoutedEventArgs e) => _ = _app.SyncNowAsync();
    private void OnSignOut(object sender, RoutedEventArgs e) => _ = _app.SignOutAsync();
    private void OnPlaces(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SyncClient.Server + "/account") { UseShellExecute = true });

    private void RefreshSlots()
    {
        SlotList.Items.Clear();
        foreach (var slot in _app.Settings.Slots.OrderBy(x => x.Start)) SlotList.Items.Add(slot);
    }

    private void OnClock(object sender, RoutedEventArgs e)
    {
        bool twelve = Clock12.IsChecked == true;
        if (twelve == Clock.Use12) return;
        TimeOnly? start = Clock.TryRead(StartBox.Text, out var a) ? a : null, end = Clock.TryRead(EndBox.Text, out var b) ? b : null; // read before the change
        Clock.Use12 = twelve;
        if (start is { } from) StartBox.Text = Clock.Show(from);
        if (end is { } to) EndBox.Text = Clock.Show(to);
        _app.Change(() => _app.Settings.TwelveHourClock = twelve);
        RefreshSlots();
        RefreshSync();
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (!Clock.TryRead(StartBox.Text, out var start) || !Clock.TryRead(EndBox.Text, out var end) || start == end)
        { Say(Clock.Use12 ? "Enter two different times with AM or PM, such as 2:00 PM and 3:00 PM." : "Enter two different times, such as 14:00 and 15:00.", AddFeedback); return; }

        var slot = new OutageSlot { Start = start, DurationMinutes = (int)(end - start).TotalMinutes }; // TimeOnly wraps past midnight
        if (Once.IsChecked == true)
        {
            if (OnceDate.SelectedDate is not { } date || date.Date + start.ToTimeSpan() <= DateTime.Now)
            { Say("Pick a date and time in the future.", AddFeedback); return; }
            slot.Date = DateOnly.FromDateTime(date);
        }
        else
        {
            slot.Days = DayPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (DayOfWeek)c.Tag).ToList();
            if (slot.Days.Count == 0) { Say("Pick at least one day.", AddFeedback); return; }
        }
        _app.Settings.Slots.RemoveAll(x => x.Date is { } d && d < DateOnly.FromDateTime(DateTime.Today)); // tidy up past one-offs
        _app.Settings.Slots.Add(slot);
        Persist("Outage added.", AddFeedback);
        RefreshSlots();
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (SlotList.SelectedItem is not OutageSlot slot) { Say("Select an outage to remove.", AddFeedback); return; }
        _app.Settings.Slots.Remove(slot);
        Persist("Outage removed.", AddFeedback);
        RefreshSlots();
    }

    private void OnSaveSettings(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(NotifyBox.Text, out int notify) || !int.TryParse(ShutdownBox.Text, out int off) || off < 3 || notify <= off || notify > 240)
        { Say("The warning must come before the power-off, and power-off must be at least 3 minutes before the outage."); return; }
        var s = _app.Settings;
        (s.NotifyMinutes, s.ShutdownMinutes) = (notify, off);
        s.AutoPowerOff = AutoBox.IsChecked == true;
        s.Mode = HibernateMode.IsChecked == true ? PowerMode.Hibernate : PowerMode.Shutdown;
        s.PracticeMode = PracticeBox.IsChecked == true;
        Startup.Enabled = StartupBox.IsChecked == true;
        s.CheckForUpdates = UpdatesBox.IsChecked == true;
        Persist("Settings saved.");
    }

    private void Persist(string done, TextBlock? where = null)
    {
        try { _app.Settings.Save(); Say(done, where); }
        catch (Exception e) { Say("Could not save: " + e.Message, where); }
    }

    /// <summary>Shows a message next to the button that caused it.</summary>
    private void Say(string text, TextBlock? where = null)
    {
        Feedback.Text = AddFeedback.Text = "";
        (where ?? Feedback).Text = text;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_app.Exiting)
        {
            e.Cancel = true;
            Hide();
            if (!_toldAboutTray) _app.Toast("Still watching your schedule", "Load Shedding is by the clock, or behind the ^ arrow. To stop it, right-click its icon and choose Quit.");
            _toldAboutTray = true;
        }
        base.OnClosing(e);
    }
}
