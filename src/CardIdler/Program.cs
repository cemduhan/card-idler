using CardIdler.Steam;

namespace CardIdler;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--idle") return IdleProcess.Run(args);

        // A second launch brings back the first one's window, which may be in the tray, or replaces another version.
        using var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "CardIdler.Show", out bool isFirst);
        ApplicationConfiguration.Initialize();
        bool startInTray = args.Contains(StartupEntry.TrayArgument);
        if (!isFirst && startInTray) return 0; // Windows started it, so don't ask or show anything
        if (!isFirst && !RunningCopy.OfferToReplace())
        {
            showRequest.Set();
            return 0;
        }

        using var exitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, RunningCopy.ExitEvent);
        try
        {
            StartupEntry.UpdatePath();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // It keeps starting the previous copy; Settings can still change it.
        }
        var form = new MainForm { StartInTray = startInTray };
        RegisteredWaitHandle showWait = null, exitWait = null;
        form.HandleCreated += (_, _) =>
        {
            showWait ??= WhenSet(showRequest, form.ShowFromTray);
            exitWait ??= WhenSet(exitRequest, form.ExitApp);
        };
        Application.Run(form);
        showWait?.Unregister(null);
        exitWait?.Unregister(null);
        return 0;

        RegisteredWaitHandle WhenSet(EventWaitHandle request, Action action) => ThreadPool.RegisterWaitForSingleObject(
            request, (_, _) => { if (form.IsHandleCreated) form.BeginInvoke(action); }, null, -1, false);
    }
}
