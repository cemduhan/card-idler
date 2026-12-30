using System;

namespace CardIdler.Core;

/// <summary>Addresses of Steam's pages. The links open in the Steam client, where the user is already signed in.</summary>
public static class SteamPages
{
    private const string OpenInSteam = "steam://openurl/";

    public const string Inventory = OpenInSteam + "https://steamcommunity.com/my/inventory/#753_6"; // Steam's own items, such as cards
    public static string Store(uint appId) => $"{OpenInSteam}https://store.steampowered.com/app/{appId}";
    public static string Cards(uint appId) => $"{OpenInSteam}https://steamcommunity.com/my/gamecards/{appId}/";

    /// <summary>Whether the app may read this page in its browser. Never true for pages where the user signs in.</summary>
    public static bool MayRead(Uri page) =>
        page != null && page.Scheme == Uri.UriSchemeHttps && page.Host == "steamcommunity.com" &&
        !page.AbsolutePath.StartsWith("/login", StringComparison.OrdinalIgnoreCase) &&
        !page.AbsolutePath.StartsWith("/openid", StringComparison.OrdinalIgnoreCase);
}
