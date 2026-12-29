using Microsoft.Win32;

namespace CardIdler;

/// <summary>The Windows setting that starts this app, in the tray, when the user signs in to Windows.</summary>
public static class StartupEntry
{
    private const string Name = "CardIdler";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public const string TrayArgument = "--tray";

    private static string Command => $"\"{Environment.ProcessPath}\" {TrayArgument}";

    public static bool IsEnabled
    {
        get
        {
            using RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue(Name) == null) return false;
            // Task Manager keeps the entry and marks it as off with an odd first byte.
            using RegistryKey approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return approved?.GetValue(Name) is not byte[] { Length: > 0 } mark || mark[0] % 2 == 0;
        }
    }

    public static void Set(bool enabled)
    {
        using RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) run.SetValue(Name, Command);
        else run.DeleteValue(Name, false);
        using RegistryKey approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
        approved?.DeleteValue(Name, false);
    }

    /// <summary>Points an existing entry at this copy, because a new version usually sits in another folder.</summary>
    public static void UpdatePath()
    {
        using RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (run?.GetValue(Name) is string saved && saved != Command) run.SetValue(Name, Command);
    }
}