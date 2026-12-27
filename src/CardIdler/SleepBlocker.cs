using System.Runtime.InteropServices;

namespace CardIdler;

/// <summary>Asks Windows not to sleep. The screen may still turn off. Ends with the program.</summary>
public static class SleepBlocker
{
    private const uint Continuous = 0x80000000, SystemRequired = 0x00000001;
    private static bool blocking;

    [DllImport("kernel32")]
    private static extern uint SetThreadExecutionState(uint flags);

    /// <summary>Call from the UI thread only: Windows ties the request to the calling thread.</summary>
    public static void Set(bool block)
    {
        if (block == blocking) return;
        if (SetThreadExecutionState(block ? Continuous | SystemRequired : Continuous) != 0) blocking = block;
    }
}
