# Card Idler

A small Windows app that idles your Steam games one at a time until their trading cards have dropped.
Written from scratch; it contains no code from Idle Master or Idle Master Extended.

**[Download the latest version](https://github.com/cemduhan/card-idler/releases/latest)** (64-bit Windows)

## Use

1. Open Steam and sign in.
2. Start Card Idler and sign in on the Steam page it shows, with the same account.
3. Press **Start**. It checks drops every 10 minutes and moves on when a game is done.

**Skip** leaves a game out until you press **Refresh**, which reloads the list without interrupting idling.
Select a game to **Idle next**, **Move up**, **Move down** or **Exclude** it. The order and excludes are remembered.
To select several, drag over them or use Ctrl+click, Shift+click or Ctrl+A. Right-clicking shows the same choices.

**Settings**:

- **Warm-up** (off each time the app starts) is for accounts that get no cards until a game has a few hours of playtime.
  It idles up to 32 games together until each reaches the hours you choose, then collects cards one game at a time.
- **Pause while I play** stops idling when you start a real Steam game and resumes after you close it.
  It can't detect you playing the same game that is being idled, so pause by hand for that one.

- **Keep the PC awake** while idling. The screen can still turn off.
- **Leave out games under 2 hours** protects possible refunds until you press **Allow** on a game. The app can't see
  purchase dates, so it also leaves out older unplayed games.
- **Move on** sends a game to the end of the list after a number of hours without a card.

If Steam closes, restarts or signs out, the app waits and continues by itself.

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
