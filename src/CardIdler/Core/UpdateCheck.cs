using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace CardIdler.Core;

/// <summary>Asks once a day whether there is a newer release. Only tells the user; it never downloads one.</summary>
public sealed class UpdateCheck(string currentVersion, Preferences preferences, Func<Task<string>> download, TimeProvider time = null)
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1), RetryInterval = TimeSpan.FromHours(1);

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private DateTimeOffset lastTry;
    private bool checking;

    public bool IsDue => preferences.CheckForUpdates && !checking && HasPassed(preferences.LastUpdateCheck, CheckInterval) && HasPassed(lastTry, RetryInterval);

    /// <summary>The newer version's number, or null.</summary>
    public string NewVersion =>
        preferences.CheckForUpdates && Version.TryParse(preferences.LatestVersion, out Version latest) &&
        Version.TryParse(currentVersion, out Version current) && latest > current ? preferences.LatestVersion : null;

    /// <summary>Also true for a moment in the future, which means the PC's clock was wrong.</summary>
    private bool HasPassed(DateTimeOffset since, TimeSpan interval)
    {
        TimeSpan age = time.GetUtcNow() - since;
        return age >= interval || age < TimeSpan.Zero;
    }

    /// <summary>False when that failed; the last answer stays. The caller saves the preferences.</summary>
    public async Task<bool> CheckAsync()
    {
        if (checking) return false;
        checking = true;
        lastTry = time.GetUtcNow();
        try
        {
            string version = ParseVersion(await download());
            if (version == null) return false;
            preferences.LatestVersion = version;
            preferences.LastUpdateCheck = lastTry;
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return false; // not worth a message
        }
        finally
        {
            checking = false;
        }
    }

    /// <summary>Reads the tag, such as "v0.8.0", from GitHub's answer about the latest release.</summary>
    private static string ParseVersion(string json)
    {
        using JsonDocument release = JsonDocument.Parse(json);
        if (release.RootElement.ValueKind != JsonValueKind.Object || !release.RootElement.TryGetProperty("tag_name", out JsonElement tag) ||
            tag.ValueKind != JsonValueKind.String) return null;
        return Version.TryParse(tag.GetString().TrimStart('v'), out Version version) ? version.ToString() : null;
    }
}
