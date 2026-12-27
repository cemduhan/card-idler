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

    public static bool IsRunning
    {
        get
        {
            Process[] found = Process.GetProcessesByName("steam");
            foreach (Process process in found) process.Dispose();
            return found.Length > 0;
        }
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

/// <summary>Starts and stops the idle process from the main window.</summary>
public sealed class IdleRunner : IDisposable
{
    private Process process;

    public bool IsAlive => process is { HasExited: false };

    /// <summary>Starts idling; throws with a readable message if Steam refuses.</summary>
    public async Task StartAsync(uint appId)
    {
        Stop();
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
        process = started;
        string line;
        try
        {
            line = await started.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (TimeoutException)
        {
            Stop();
            throw new InvalidOperationException("Steam did not respond.");
        }

        if (line != IdleProcess.Ready)
        {
            Stop();
            throw new InvalidOperationException(line ?? "The idle process closed unexpectedly.");
        }
    }

    public void Stop()
    {
        if (process == null) return;
        try
        {
            process.Kill();
            process.WaitForExit(3000);
        }
        catch (InvalidOperationException) { /* already exited */ }
        process.Dispose();
        process = null;
    }

    public void Dispose() => Stop();
}
