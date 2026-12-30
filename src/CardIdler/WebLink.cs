using System.Diagnostics;

namespace CardIdler;

/// <summary>Opens fixed addresses in the user's browser, or in the Steam client for steam:// ones.</summary>
public static class WebLink
{
    public static void Open(IWin32Window owner, string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            MessageBox.Show(owner, $"Windows couldn't open {url}: {ex.Message}", "Card Idler");
        }
    }
}
