using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms;

namespace CardIdler;

/// <summary>
/// Handles starting one version while another is running, usually unseen in the tray after an update.
/// </summary>
public static class RunningCopy
{
    public const string ExitEvent = "CardIdler.Exit";

    /// <summary>
    /// If the running copy is a different version, offers to close it. True when it has closed and
    /// this copy should start.
    /// </summary>
    public static bool OfferToReplace()
    {
        using Process other = Find();
        string theirs = GetVersion(other), ours = GetVersion(Process.GetCurrentProcess());
        if (theirs == null || theirs == ours) return false;

        var replace = new TaskDialogButton("Switch to " + ours);
        var page = new TaskDialogPage
        {
            Caption = "Card Idler",
            Heading = $"Card Idler {theirs} is still running",
            Text = "It may be in the tray, next to the clock. Only one version can run at a time.\n\n" +
                   $"Switching closes {theirs} and opens {ours}. Idling stops until you press Start.",
            Icon = TaskDialogIcon.Information,
            Buttons = { replace, new TaskDialogButton("Keep " + theirs) },
            DefaultButton = replace,
            AllowCancel = true,
        };
        return TaskDialog.ShowDialog(page) == replace && Close(other);
    }

    private static Process Find()
    {
        using Process self = Process.GetCurrentProcess();
        // The main window's process starts before its idle processes, which have the same name.
        return Process.GetProcessesByName(self.ProcessName)
            .Where(p => p.Id != self.Id && p.SessionId == self.SessionId)
            .OrderBy(p => { try { return p.StartTime; } catch (Exception ex) when (IsGone(ex)) { return DateTime.MaxValue; } })
            .FirstOrDefault();
    }

    /// <summary>The version of a running copy, or null when Windows won't tell.</summary>
    private static string GetVersion(Process process)
    {
        try
        {
            return process?.MainModule?.FileVersionInfo.ProductVersion?.Split('+')[0]; // drop the commit id
        }
        catch (Exception ex) when (IsGone(ex))
        {
            return null;
        }
    }

    private static bool Close(Process other)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ExitEvent, out EventWaitHandle exitRequest))
            {
                using (exitRequest) exitRequest.Set();
                if (other.WaitForExit(5000)) return true;
            }
            // Versions before 0.4.3 can't be asked. Nothing is lost: settings are saved when they
            // change, and idle processes end by themselves once this one is gone.
            other.Kill();
            if (other.WaitForExit(5000)) return true;
        }
        catch (InvalidOperationException)
        {
            return true; // it had already closed
        }
        catch (Win32Exception) { /* not allowed, for example when it runs as administrator */ }
        MessageBox.Show("The other version could not be closed. Right-click its tray icon and choose Exit, then try again.", "Card Idler");
        return false;
    }

    private static bool IsGone(Exception ex) => ex is InvalidOperationException or Win32Exception;
}
