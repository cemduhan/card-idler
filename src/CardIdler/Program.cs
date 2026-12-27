using CardIdler.Steam;

namespace CardIdler;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--idle") return IdleProcess.Run(args);

        // A second launch just brings back the first one's window, which may be in the tray.
        using var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "CardIdler.Show", out bool isFirst);
        if (!isFirst)
        {
            showRequest.Set();
            return 0;
        }

        ApplicationConfiguration.Initialize();
        var form = new MainForm();
        RegisteredWaitHandle wait = null;
        form.HandleCreated += (_, _) => wait ??= ThreadPool.RegisterWaitForSingleObject(
            showRequest, (_, _) => { if (form.IsHandleCreated) form.BeginInvoke(form.ShowFromTray); }, null, -1, false);
        Application.Run(form);
        wait?.Unregister(null);
        return 0;
    }
}
