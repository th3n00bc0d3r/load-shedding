using LoadShedding.Core;
using Microsoft.Win32;

namespace LoadShedding;

/// <summary>Windows 11 hides new tray icons behind the ^ arrow. This shows ours next to the clock.</summary>
internal static class TrayVisibility
{
    /// <summary>Does nothing if the user has already chosen to show or hide the icon.</summary>
    public static async Task ShowByClockAsync()
    {
        try
        {
            // Windows creates the entry shortly after the icon first appears.
            for (int i = 0; i < 10; i++)
            {
                await Task.Delay(1000);
                if (TryPromote()) return;
            }
        }
        catch (Exception e) { Log.Write("Could not show the icon by the clock: " + e.Message); }
    }

    private static bool TryPromote()
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        if (root is null) return true; // not Windows 11
        foreach (string name in root.GetSubKeyNames())
        {
            using var entry = root.OpenSubKey(name, writable: true);
            if (!string.Equals(entry?.GetValue("ExecutablePath") as string, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) continue;
            if (entry!.GetValue("IsPromoted") is null) entry.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
            return true;
        }
        return false;
    }
}
