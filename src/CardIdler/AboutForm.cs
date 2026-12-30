using System.Diagnostics;

namespace CardIdler;

/// <summary>The version, who made it, the license and who the prices come from.</summary>
public sealed class AboutForm : Form
{
    public AboutForm()
    {
        Text = "About";
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 32), Margin = new Padding(3, 12, 3, 3) };
        AcceptButton = CancelButton = close;

        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        layout.Controls.AddRange([
            new Label { Text = "Card Idler " + Application.ProductVersion.Split('+')[0], AutoSize = true, Font = new Font("Segoe UI", 13, FontStyle.Bold), Margin = new Padding(0, 0, 3, 6) },
            MakeLink("Made by Cem Karagoz", "https://github.com/cemduhan"),
            MakeText("Free and open source, under the MIT License."),
            MakeLink("Card Idler on GitHub", "https://github.com/cemduhan/card-idler"),
            MakeText("Card values, if you turn them on:"),
            MakeLink("Card prices from Steam Card Exchange", "https://www.steamcardexchange.net"),
            MakeLink("Rates by Exchange Rate API", "https://www.exchangerate-api.com"),
            MakeText("Contains Microsoft's .NET and WebView2. Their licenses are in THIRD-PARTY-NOTICES.txt, in the app's download."),
            MakeText("Not affiliated with Valve. Steam is a trademark of Valve Corporation."),
            close,
        ]);
        Controls.Add(layout);
    }

    private static Label MakeText(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(380, 0), Margin = new Padding(3, 10, 3, 3) };

    private static LinkLabel MakeLink(string text, string url)
    {
        var link = new LinkLabel { Text = text, Tag = url, AutoSize = true, Margin = new Padding(3) };
        link.LinkClicked += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                MessageBox.Show(link.FindForm(), $"Windows couldn't open {url}: {ex.Message}", "Card Idler");
            }
        };
        return link;
    }
}
