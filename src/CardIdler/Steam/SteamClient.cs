using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CardIdler.Steam;

/// <summary>What the locally installed Steam client reports about itself.</summary>
public static class SteamClient
{
    private const ulong SteamId64Base = 76561197960265728;

    public static string InstallPath =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;

    /// <summary>The Steam client's process id, or null when it isn't running.</summary>
    public static int? ProcessId
    {
        get
        {
            Process[] found = Process.GetProcessesByName("steam");
            int? id = found.Length > 0 ? found[0].Id : null;
            foreach (Process process in found) process.Dispose();
            return id;
        }
    }

    // Steam apps that people leave running in the background; they aren't games being played.
    private static readonly HashSet<uint> BackgroundApps =
    [
        431960, // Wallpaper Engine
        388080, // Borderless Gaming
        629520, // Soundpad
    ];

    /// <summary>
    /// Apps Steam says are running, including the ones idled here. Steam flags every running
    /// installed app, and separately records the most recently started one, installed or not.
    /// </summary>
    public static List<(uint AppId, string Name)> GetRunningGames()
    {
        var running = new List<(uint, string)>();
        using RegistryKey steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        using RegistryKey apps = steam?.OpenSubKey("Apps");
        if (apps == null) return running;

        uint latest = steam.GetValue("RunningAppID") is int id ? unchecked((uint)id) : 0;
        var appIds = apps.GetSubKeyNames().Select(name => uint.TryParse(name, out uint appId) ? appId : 0).Append(latest);
        foreach (uint appId in appIds.Where(a => a != 0 && !BackgroundApps.Contains(a)).Distinct())
        {
            using RegistryKey app = apps.OpenSubKey(appId.ToString());
            if (appId == latest || app?.GetValue("Running") is 1)
                running.Add((appId, app?.GetValue("Name") as string ?? "another game"));
        }
        return running;
    }
    /// <summary>SteamID64 signed in to the desktop client, or null.</summary>
    public static ulong? ActiveSteamId =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0) is int id && id != 0
            ? SteamId64Base + unchecked((uint)id)
            : null;
}

/// <summary>
/// Runs in a separate copy of this program (CardIdler.exe --idle appid parentPid).
/// Connecting to Steam with SteamAppId set makes Steam treat that app as running;
/// when the process ends, Steam sees the game as closed.
/// </summary>
public static unsafe class IdleProcess
{
    public const string Ready = "READY";

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string path);

    public static int Run(string[] args)
    {
        try
        {
            uint appId = uint.Parse(args[1]);
            using Process parent = Process.GetProcessById(int.Parse(args[2]));

            // Set before steamclient64.dll loads; it reads these when connecting.
            Environment.SetEnvironmentVariable("SteamAppId", appId.ToString());
            Environment.SetEnvironmentVariable("SteamGameId", appId.ToString());

            Connect();
            Console.Out.WriteLine(Ready);
            Console.Out.Flush();

            // Never keep idling after the main window has gone, even if it crashed.
            parent.WaitForExit();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Out.WriteLine(ex.Message.ReplaceLineEndings(" "));
            return 1;
        }
    }

    private static void Connect()
    {
        string path = SteamClient.InstallPath ?? throw new InvalidOperationException("Steam is not installed.");
        path = Path.GetFullPath(path);
        SetDllDirectory(path);

        IntPtr library = NativeLibrary.Load(Path.Combine(path, "steamclient64.dll"));
        var createInterface = (delegate* unmanaged[Cdecl]<byte*, int*, IntPtr>)NativeLibrary.GetExport(library, "CreateInterface");

        IntPtr client;
        fixed (byte* version = "SteamClient020\0"u8)
            client = createInterface(version, null);
        if (client == IntPtr.Zero) throw new InvalidOperationException("This Steam version is not supported.");

        // ISteamClient: slot 0 is CreateSteamPipe, slot 2 is ConnectToGlobalUser.
        IntPtr* methods = *(IntPtr**)client;
        int pipe = ((delegate* unmanaged[Thiscall]<IntPtr, int>)methods[0])(client);
        if (pipe == 0) throw new InvalidOperationException("Could not connect to Steam. Is it running?");

        int user = ((delegate* unmanaged[Thiscall]<IntPtr, int, int>)methods[2])(client, pipe);
        if (user == 0) throw new InvalidOperationException("Steam is running but not signed in.");
    }
}

/// <summary>A game's idle process didn't start. Refused means Steam answered with an error, rather than not at all.</summary>
public sealed class GameStartException(uint appId, string message, bool refused) : InvalidOperationException(message)
{
    public uint AppId => appId;
    public bool Refused => refused;
}

/// <summary>Starts and stops idle processes, one per game, from the main window.</summary>
public sealed class IdleRunner : IDisposable
{
    private readonly Dictionary<uint, Process> processes = [];
    private readonly Dictionary<uint, DateTime> stopped = [];

    public bool AllAlive => processes.Values.All(p => !p.HasExited);

    /// <summary>True for games idled here, including ones Steam may still be closing.</summary>
    public bool IsOurs(uint appId) =>
        processes.ContainsKey(appId) ||
        (stopped.TryGetValue(appId, out DateTime at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(15));

    /// <summary>
    /// Idles exactly these games, leaving ones already running alone. Returns the games that were
    /// refused although others are running. Otherwise a failure is taken to be Steam's: everything
    /// stops and a readable message is thrown.
    /// </summary>
    public async Task<List<uint>> SetGamesAsync(IReadOnlyCollection<uint> appIds, IProgress<int> progress)
    {
        foreach (uint appId in processes.Keys.Except(appIds).ToList()) Stop(appId);
        foreach (uint appId in processes.Where(p => p.Value.HasExited).Select(p => p.Key).ToList()) Stop(appId);
        var refused = new List<uint>();
        try
        {
            // One after another, so Steam isn't hit with 30 connections at once.
            foreach (uint appId in appIds.Where(id => !processes.ContainsKey(id)).ToList())
            {
                try
                {
                    await StartAsync(appId);
                }
                catch (GameStartException ex) when (ex.Refused && processes.Any(p => p.Key != appId && !p.Value.HasExited) && SteamClient.ActiveSteamId != null)
                {
                    Stop(appId);
                    refused.Add(appId);
                }
                progress.Report(processes.Count);
            }
            return refused;
        }
        catch
        {
            StopAll();
            throw;
        }
    }

    private async Task StartAsync(uint appId)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        info.ArgumentList.Add("--idle");
        info.ArgumentList.Add(appId.ToString());
        info.ArgumentList.Add(Environment.ProcessId.ToString());

        Process started = Process.Start(info);
        processes[appId] = started;
        string line;
        try
        {
            line = await started.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (TimeoutException)
        {
            throw new GameStartException(appId, "Steam did not respond.", refused: false);
        }
        if (line != IdleProcess.Ready)
            throw new GameStartException(appId, line ?? "The idle process closed unexpectedly.", refused: true);
    }

    private void Stop(uint appId)
    {
        if (!processes.Remove(appId, out Process process)) return;
        stopped[appId] = DateTime.UtcNow;
        try
        {
            process.Kill();
            process.WaitForExit(3000);
        }
        catch (InvalidOperationException) { /* already exited */ }
        process.Dispose();
    }

    public void StopAll()
    {
        foreach (uint appId in processes.Keys.ToList()) Stop(appId);
    }

    public void Dispose() => StopAll();
}
