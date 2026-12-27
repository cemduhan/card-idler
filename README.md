# Card Idler

A small Windows app that idles your Steam games one at a time until their trading cards have dropped.
Written from scratch; it contains no code from Idle Master or Idle Master Extended.

**[Download the latest version](https://github.com/cemduhan/card-idler/releases/latest)** (64-bit Windows)

## Use

1. Open Steam and sign in.
2. Start Card Idler and sign in on the Steam page it shows, with the same account.
3. Press **Start**. It checks drops every 10 minutes and moves on when a game is done.

**Skip** leaves a game out until you press **Refresh**.
Select a game to **Move up**, **Move down** or **Exclude** it. The order and excludes are remembered.

**Settings** has two options:

- **Warm-up** (off by default) is for accounts that get no cards until a game has a few hours of playtime.
  It idles up to 32 games together until each reaches the hours you choose, then collects cards one game at a time.
- **Pause while I play** stops idling when you start a real Steam game and resumes after you close it.
  It can't detect you playing the same game that is being idled, so pause by hand for that one.

Closing the window keeps the app running in the tray. To quit, right-click the tray icon and choose **Exit**.
It notifies you when a game is done or idling stops.

## Good to know

- Idling adds playtime, which can make a game ineligible for a Steam refund.
- Valve does not endorse idlers. Use it at your own risk, and pause it before playing online games.
- Your Steam session is kept in an embedded Edge browser profile in `%LOCALAPPDATA%\CardIdler`.
  The app never reads your password or cookies. **Sign out** deletes the cookies.

## Build

Needs the .NET 10 SDK, 64-bit Windows and the WebView2 runtime (included in Windows 11).

    dotnet run --project tests/CardIdler.Tests
    dotnet run --project src/CardIdler

## Release

1. Set `Version` in `src/CardIdler/CardIdler.csproj` and add a section for it to `CHANGELOG.md`.
2. Commit, then push a matching tag, for example `v0.2.0`.

GitHub Actions then tests the app and publishes a zip on the Releases page. The exe isn't code-signed,
so Windows SmartScreen may warn about it. Each release includes a SHA-256 checksum.

## License

[MIT](LICENSE)
