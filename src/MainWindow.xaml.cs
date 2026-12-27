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
        SyncToggles();
        RefreshSlots();
    }

    /// <summary>Shows the settings that can also be changed from the tray menu.</summary>
    public void SyncToggles()
    {
        AutoBox.IsChecked = _app.Settings.AutoPowerOff;
        PracticeBox.IsChecked = _app.Settings.PracticeMode;
        StartupBox.IsChecked = Startup.Enabled;
    }

    public void ShowNext(Outage? next, DateTime now, bool handled)
    {
        if (next is not { } o)
        {
            NextHeading.Text = "No outages scheduled";
            NextDetail.Text = "Add your area's outage times below.";
            return;
        }
        var s = _app.Settings;
        NextHeading.Text = $"Next outage in {AlertWindow.Span(o.Start - now)}";
        NextDetail.Text = $"{o.Start:dddd HH:mm} to {o.End:HH:mm}. " + (handled ? "Already handled or skipped; no further action."
            : $"Warning at {o.Start.AddMinutes(-s.NotifyMinutes):HH:mm}" + (s.AutoPowerOff ? $", power-off at {o.Start.AddMinutes(-s.ShutdownMinutes):HH:mm}." : "."))
            + (s.PracticeMode ? " Practice mode is on." : "");
    }

    private void RefreshSlots()
    {
        SlotList.Items.Clear();
        foreach (var slot in _app.Settings.Slots.OrderBy(x => x.Start)) SlotList.Items.Add(slot);
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (!TimeOnly.TryParse(StartBox.Text, out var start) || !TimeOnly.TryParse(EndBox.Text, out var end) || start == end)
        { Say("Enter two different times, such as 14:00 and 15:00."); return; }

        var slot = new OutageSlot { Start = start, DurationMinutes = (int)(end - start).TotalMinutes }; // TimeOnly wraps past midnight
        if (Once.IsChecked == true)
        {
            if (OnceDate.SelectedDate is not { } date || date.Date + start.ToTimeSpan() <= DateTime.Now)
            { Say("Pick a date and time in the future."); return; }
            slot.Date = DateOnly.FromDateTime(date);
        }
        else
        {
            slot.Days = DayPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (DayOfWeek)c.Tag).ToList();
            if (slot.Days.Count == 0) { Say("Pick at least one day."); return; }
        }
        _app.Settings.Slots.RemoveAll(x => x.Date is { } d && d < DateOnly.FromDateTime(DateTime.Today)); // tidy up past one-offs
        _app.Settings.Slots.Add(slot);
        Persist("Outage added.");
        RefreshSlots();
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (SlotList.SelectedItem is not OutageSlot slot) { Say("Select an outage to remove."); return; }
        _app.Settings.Slots.Remove(slot);
        Persist("Outage removed.");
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
        Persist("Settings saved.");
    }

    private void Persist(string done)
    {
        try { _app.Settings.Save(); Say(done); }
        catch (Exception e) { Say("Could not save: " + e.Message); }
    }

    private void Say(string text) => Feedback.Text = text;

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
