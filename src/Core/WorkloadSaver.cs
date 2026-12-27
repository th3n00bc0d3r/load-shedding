using System.Diagnostics;
using System.Text;
using static LoadShedding.Core.Native;

namespace LoadShedding.Core;

public sealed record AppWindow(IntPtr Handle, int Pid, string Process, string Title);

/// <summary>Saves and closes open apps. Never terminates a process.</summary>
public sealed class WorkloadSaver(AppSettings settings, Func<AppWindow, bool>? filter = null)
{
    public List<AppWindow> OpenWindows()
    {
        var found = new List<AppWindow>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            if ((GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true;
            var text = new StringBuilder(512);
            if (GetWindowText(h, text, text.Capacity) == 0) return true;
            string title = text.ToString();

            // Cloaked store apps are suspended and hold nothing. Other cloaked windows sit on another virtual desktop.
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                GetClassName(h, text, text.Capacity);
                if (text.ToString() is "ApplicationFrameWindow" or "Windows.UI.Core.CoreWindow") return true;
            }

            GetWindowThreadProcessId(h, out uint pid);
            if (pid == Environment.ProcessId) return true;
            string name;
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; } // just exited
            if (settings.IgnoredProcesses.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;

            var w = new AppWindow(h, (int)pid, name, title);
            if (filter?.Invoke(w) ?? true) found.Add(w);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Presses each known app's own save shortcut.</summary>
    public async Task SaveAsync(IProgress<string>? progress, CancellationToken ct)
    {
        bool any = false;
        foreach (var w in OpenWindows())
        {
            string? keys = settings.SaveShortcuts.FirstOrDefault(k => k.Key.Equals(w.Process, StringComparison.OrdinalIgnoreCase)).Value;
            // A new, unnamed file would only open "Save As"; leave it to the app's own prompt on closing.
            if (keys is null || !IsWindowEnabled(w.Handle) || w.Title.Contains("untitled", StringComparison.OrdinalIgnoreCase)) continue;

            progress?.Report($"Saving {w.Title}");
            Focus(w.Handle);
            await Task.Delay(400, ct);
            // Never type into a window other than the intended one.
            if (GetForegroundWindow() != w.Handle) { Log.Write($"Could not focus {w.Process}; save shortcut not sent."); continue; }
            System.Windows.Forms.SendKeys.SendWait(keys);
            Log.Write($"Sent save shortcut to {w.Process}.");
            any = true;
            await Task.Delay(800, ct);
        }
        if (any) await Task.Delay(4000, ct);
    }

    /// <summary>Asks every app to close, as if its X was clicked, and returns those still open at the timeout.</summary>
    public async Task<List<AppWindow>> CloseAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var asked = new HashSet<IntPtr>();
        var clock = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var open = OpenWindows();
            if (open.Count == 0) return open;
            // A disabled window is waiting on a dialog of its own; closing it underneath could lose work.
            foreach (var w in open)
                if (IsWindowEnabled(w.Handle) && asked.Add(w.Handle)) PostMessage(w.Handle, WM_CLOSE, 0, 0);
            if (clock.Elapsed.TotalSeconds >= settings.CloseTimeoutSeconds) return open;
            progress?.Report("Waiting for: " + string.Join(", ", open.Select(w => w.Process).Distinct()));
            await Task.Delay(500, ct);
        }
    }

    private static void Focus(IntPtr h)
    {
        if (IsIconic(h)) ShowWindowAsync(h, SW_RESTORE);
        // Windows only lets the active app hand over focus, so briefly share its input queue.
        uint me = GetCurrentThreadId(), front = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        bool attached = front != 0 && front != me && AttachThreadInput(me, front, true);
        BringWindowToTop(h);
        SetForegroundWindow(h);
        if (attached) AttachThreadInput(me, front, false);
    }
}

public static class Power
{
    public static bool CanHibernate => IsPwrHibernateAllowed();

    /// <summary>Returns once the PC has resumed, or false if Windows refused.</summary>
    public static bool Hibernate() =>
        System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Hibernate, false, false);

    /// <summary>Normal shutdown. No /f, and /t 0 because any longer delay makes Windows imply /f.</summary>
    public static bool Shutdown()
    {
        using var p = Process.Start(new ProcessStartInfo(
            System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /t 0") { CreateNoWindow = true, UseShellExecute = false })!;
        p.WaitForExit();
        return p.ExitCode == 0;
    }
}
