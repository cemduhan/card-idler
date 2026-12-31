using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Threading;
using CardIdler.Steam;

namespace CardIdler;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Up to 32 of these run at once, so they shouldn't load anything of the window.
        if (args.Length == 3 && args[0] == "--idle") return IdleProcess.Run(args);
        return RunWindow(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunWindow(string[] args)
    {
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

        RegisteredWaitHandle showWait = null, exitWait = null;
        App.StartInTray = startInTray;
        App.Started = app =>
        {
            showWait = WhenSet(showRequest, app.ShowWindow);
            exitWait = WhenSet(exitRequest, app.ExitApp);
        };
        int code = AppBuilder.Configure<App>().UseWin32().UseSkia().UseHarfBuzz().StartWithClassicDesktopLifetime(args);
        showWait?.Unregister(null);
        exitWait?.Unregister(null);
        return code;

        static RegisteredWaitHandle WhenSet(EventWaitHandle request, Action action) =>
            ThreadPool.RegisterWaitForSingleObject(request, (_, _) => Dispatcher.UIThread.Post(action), null, -1, false);
    }
}
