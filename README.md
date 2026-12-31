# Card Idler

Card Idler idles your Steam games one at a time until their trading cards have dropped. It is a free Windows app.
It was written from scratch and has no code from Idle Master or Idle Master Extended.

**[Download the latest version](https://github.com/cemduhan/card-idler/releases/latest)** (64-bit Windows).
Windows may show a warning. [Is this safe?](#is-this-safe) explains why.

**Idling is against Steam's rules and could cost you your account.** [Read more](#faq)

![Card Idler's window with the current game at the top and a list of games with their pictures, cards left and hours](docs/screenshot.png)

*These games and pictures are made up.*

## Use

1. Open Steam and sign in.
2. Unzip the download, start Card Idler and sign in on the Steam page it shows, with the same account.
3. Press **Start**. It checks drops every 10 minutes and moves on when a game is done.

Your games are not opened or installed. If you close the window, the app keeps running in the tray, unless you choose otherwise in Settings.
To quit, right-click the tray icon and choose **Exit**. You get a notification when a game is done or idling stops.

**Skip** leaves a game out until you press **Refresh**, which reloads the list without interrupting idling.
**Idle now** switches to the selected game right away, and the game it replaces gets its turn again later.
Select a game to **Idle next** or **Exclude** it. Drag a game by the dots at its left to change the order, or press Alt+Up and Alt+Down.
The order and excludes are remembered.
**Order** sorts the list by fewest drops left, most hours played or, with card values on, the highest price per card. **My order** brings back your own order, and only that one
can be changed by hand. The search box finds games by name (Ctrl+F).
To select several, drag over them or use Ctrl+click, Shift+click or Ctrl+A. You can also right-click games,
which has links to a game's store page, its card page and your inventory. They open in Steam.

The top of the window shows the current game, its cards left and the time until the next check.
The numbers at the bottom show the cards left in all listed games, the cards recorded today and the time since the last card.
Cards are recorded since version 0.4.3. The average time per card only uses cards that dropped while
the app was watching one game, and appears after 5 of them. Time left assumes nonstop idling at that average.
**Stats** shows your cards per day for the last 14 days, the last 7 days in total and the latest cards.

If Steam closes, restarts or signs out, the app waits and continues by itself.

### Settings

- **Start with Windows** opens the app in the tray when you sign in to Windows. If you start the app yourself, it waits until you
  press **Start**.
- **Always start idling with Windows** is on by default and appears once the setting above is on. Windows then starts idling too,
  even if you had paused it, with the same game as before when possible. Turn it off to carry on only if it was idling when it last closed.
- **Pause while I play a game** stops idling when you start a real Steam game and resumes after you close it.
  It can't detect you playing the same game that is being idled, so pause by hand for that one.
- **Keep the PC awake** while idling. The screen can still turn off. Nothing idles while the PC is asleep.
- **Leave out games under 2 hours** protects possible refunds until you press **Allow** on a game. The app can't see
  purchase dates, so it also leaves out older unplayed games.
- **Show what my cards are worth** (off by default) adds a value for each game and in total, after Steam's fees.
  These are estimates from average prices, and games without a full set of prices show "-". The currency is the one Steam
  shows you, or one you pick.
- **Move on after** sends a game to the end of the list after a number of hours without a card.
- **Warm-up** (off each time the app starts) is for accounts that get no cards until a game has a few hours of playtime.
  It idles up to 32 games together until each reaches the hours you choose, then collects cards one game at a time.
- **When I close the window** keeps the app running in the tray, or exits it, which also stops idling.
- **Appearance** follows Windows, or is always light or dark.
- **Tell me about new versions** (on by default) shows a link at the bottom. The app never downloads or installs an update itself.
- **Sign out** is here too.

## Is this safe?

Be careful with any app that asks for your Steam login, including this one.

### The Windows warning

The exe isn't code-signed because a certificate costs money, so SmartScreen may say the publisher is unknown.
If that bothers you, read the code and [build it yourself](#build).

### What it reads

- Steam's own web pages, in an embedded Edge browser that only opens Steam's sites. The app reads the pages to find
  your games, hours and card drops. It doesn't read the pages where you sign in, only the one that comes after,
  because that is how it knows you are done.
- Steam's entries in the Windows registry, to see which account is signed in and which games are running.
- Game pictures that Steam has already saved in its own folder.
- Only if you turn on card values: one price list for all games from [Steam Card Exchange](https://www.steamcardexchange.net),
  a fan site, at most once a day. If your currency isn't the US dollar, also a list of exchange rates.
  [Rates by Exchange Rate API](https://www.exchangerate-api.com). Both sites see your IP address, like any website, but not
  your games or account. To find your currency, the app opens Steam's market page once a day.
- The number of the latest version, from GitHub, once a day. GitHub sees your IP address. You can turn this off in Settings.

It never reads your password, Steam Guard codes or cookies. There are no analytics and nothing is sent to me.
The embedded browser is made by Microsoft and may contact Microsoft, for example to check addresses against its list of
dangerous sites. Its crash reports are turned off, and pages can't download files, open other apps or use your camera or location.
It doesn't trade, sell or buy anything, or unlock achievements.

### What it stores

Everything is in `%LOCALAPPDATA%\CardIdler` on your PC:

- Your settings, the latest version it knows of, whether it was idling, and your order, excludes and last idled game as Steam app numbers.
- Your card drop history in `drops.jsonl`: time, game, number of cards and minutes idled. `counts.json` holds each game's
  last known drops left. Neither file contains your account.
- The last prices, exchange rates and your Steam currency in `prices.json`, if you turned on card values.
- The embedded browser's profile, which keeps you signed in. **Sign out** deletes its cookies, saved pages and history.

**Start with Windows** also adds one entry to your Windows startup apps, which you can see in Task Manager.

The browser code is in [CommunityBrowser.cs](src/CardIdler/Steam/CommunityBrowser.cs) and the idling code is in
[SteamClient.cs](src/CardIdler/Steam/SteamClient.cs).

### Checking the download

GitHub builds each release from this code and adds a SHA-256 checksum. Run this in PowerShell and compare the two.
If they match, the download isn't damaged.

    Get-FileHash CardIdler-*.zip

From version 1.0.1, GitHub also signs proof that it built the zip from this code. With the [GitHub CLI](https://cli.github.com) you can check it:

    gh attestation verify CardIdler-v1.0.1-win-x64.zip --repo cemduhan/card-idler

## FAQ

**Can my Steam account be banned for this?**
Yes, it could be. Idling for cards is against Steam's current rules. Section 4C of the
[Steam Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) bans automation, including faking playtime
and earning rewards "without genuine user input". Valve says it can restrict or close accounts for this without notice.
I don't know how often that happens. If you can't afford to lose your account, don't use this app.
Pause it before you play online games.

**Can my friends see it?**
Yes. Steam thinks the game is running, so friends see you playing it unless you appear offline or your profile hides it.

**Why is a game missing from the list?**
Only games with card drops left are listed. A game drops about half of its card set, and free-to-play games usually drop
cards only after you spend money in them. See [Steam's trading card FAQ](https://steamcommunity.com/tradingcards/faq).
After buying a game, press **Refresh**.

**Why no cards yet?**
It can take a few hours. Some accounts get no cards until a game has a few hours of playtime. If yours is like that, try **Warm-up**.

**Why only one game at a time?**
If several games run at once, you get almost no cards. Running many together only adds hours.

**Can it affect refunds?**
Yes. Idling adds playtime, and Steam normally refuses refunds from 2 hours. Turn on **Leave out games under 2 hours**
or exclude games you might return.

**Does it work on a Mac, Linux or a server?**
No. Use [ArchiSteamFarm](https://github.com/JustArchiNET/ArchiSteamFarm) for that. It also runs without the Steam client and handles several accounts.

**How do I remove it?**
Turn off **Start with Windows** in Settings, press **Sign out** there, exit from the tray icon, then delete the app and the folder `%LOCALAPPDATA%\CardIdler`.

**Where do I report a problem?**
[Open an issue](https://github.com/cemduhan/card-idler/issues) and include the app's version and any message it shows above the numbers at the bottom.
Don't post your account name. I work on this in my spare time, so a reply can take a while.

## Build

Needs the .NET 10 SDK, 64-bit Windows and the WebView2 runtime (included in Windows 11).

    dotnet run --project tests/CardIdler.Tests
    dotnet run --project tests/CardIdler.WindowTests
    dotnet run --project src/CardIdler

## Release

1. Set `Version` in `src/CardIdler/CardIdler.csproj` and add a section for it to `CHANGELOG.md`.
2. Commit, then push a matching tag, for example `v0.2.0`.

GitHub Actions then tests the app and publishes a zip with its checksum on the Releases page.

## License

[MIT](LICENSE). The exe also contains Microsoft's .NET and WebView2, [Avalonia](https://avaloniaui.net) and Skia. Their licenses are in `THIRD-PARTY-NOTICES.txt` in the download.

Not affiliated with Valve. Steam is a trademark of Valve Corporation.
