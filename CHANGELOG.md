# Changelog

Versions follow [Semantic Versioning](https://semver.org).

## 1.0.1

- Sign out now also deletes the saved pages, history and other data that Steam's website left in the app's browser, not only the cookies.
- The app's browser no longer sends crash reports to Microsoft, and pages in it can't download files, open other apps or ask for your camera or location.
- The window opens in about half the time, and the browser gives memory back between checks.
- New setting: always start idling when Windows starts the app, even if you had paused it. On by default. It only matters if the app starts with Windows.
- The app remembers which game it was on when you pause it, also after a restart.
- While paused for a game, the app now says that idling resumes by itself within 15 seconds after the game has fully closed.
- Each release now has signed proof that GitHub built it from this code. The README explains how to check it.

## 1.0.0

- New look, with each game's picture in the list and the current game across the top. The pictures come from Steam's own folder on your PC.
- New Stats page: cards per day for the last 14 days, the last 7 days in total and the latest cards.
- The bottom row shows the time since the last card.
- Drag a game by the dots at its left to change the order. This replaces the Move up and Move down buttons; Alt+Up and Alt+Down work too.
- Settings are now a page in the window and are used right away. Sign out moved there.
- New setting: closing the window can exit the app instead of leaving it in the tray.
- Light or dark, following Windows unless you pick one.
- Your sign-in, settings and history from earlier versions are kept.

## 0.8.0

- Shows a link when there is a new version. It asks GitHub once a day, and you can turn that off in Settings.
- New order: most valuable first, by price per card. Needs card values to be on.
- Right-click links to a game's store page, its card page and your inventory. They open in Steam.
- The app no longer reads the pages where you sign in to Steam, only the one that comes after.

## 0.7.1

- Settings has an About link with the version, the license and credits.
- The download includes the licenses of the Microsoft components inside the exe.

## 0.7.0

- New setting: show what your cards are worth, per game and in total, after Steam's fees. Off by default.
  Shown in the currency Steam uses for you, or one you pick. Average prices come from Steam Card Exchange, a fan site, and
  exchange rates from ExchangeRate-API, at most once a day. Your games and account aren't sent.

## 0.6.1

- The text at the bottom no longer repeats what the window already shows. It only appears for progress, problems and hints.
- The idling code is now separate from the window and has its own tests.

## 0.6.0

- New panel above the list: the current game, its cards left and the time until the next check.
  It also shows warm-up progress, pauses and waiting for Steam.
- Fixed: the status text left out "&" in game names.

## 0.5.0

- Statistics: cards left, cards today, in the last 7 days and in total, average time per card, and estimated time left.
  The average and time left appear after 5 cards have been timed. Cards from before 0.4.3 weren't recorded.
- Game icons in the list. They come from Steam's own files on your PC, so nothing is downloaded.

## 0.4.4

- New setting: start with Windows, in the tray, and carry on idling where it stopped. Off by default.
- The list can sort itself by fewest drops left or most hours played. Your own order is kept.
- Search box to find games in the list (Ctrl+F).
- If Steam's website can't be reached when the app starts, it now keeps trying.

## 0.4.3

- "Idle now" switches to the selected game right away. The list order stays the same.
- If a different version is still running, Card Idler says so and offers to switch.
- The status text counts down to the next check instead of showing a clock time.
- Card drops are now saved in a history file on your PC, ready for statistics in a later version.
  Cards that dropped while the app was closed are added the next time it loads your games.

## 0.4.2

- Drag over games to select several, with or without Ctrl.
- Right-click games to exclude, include, allow or idle them next.
- Columns now fill the window when you resize it.

## 0.4.1

- Fixed: drop checks, Steam recovery and pausing while you play stopped while the Settings window was open.
- Fixed: a game with no cards never moved on while a "Sign in again" page was open.
- Fixed: the list order could change by itself when games kept failing to start.
- Fixed: in warm-up, one game that would not start held up the whole group.

## 0.4.0

- Idling recovers by itself when Steam closes, restarts, signs out or stops responding.
- Refresh no longer interrupts idling, and a failed refresh keeps the current list.
- An expired Steam sign-in can be renewed without losing the list, with an hourly reminder until then.
- A game with no cards for 4 hours (adjustable) moves to the end of the list.
- "Idle next" puts games first in line.
- Select several games with Ctrl, Shift or Ctrl+A.
- New settings: keep the PC awake while idling, and leave out games under 2 hours until you allow them.
- The status line shows the total number of card drops left.
- Fixed: the list jumped back to the selected game every few seconds.
- Warm-up is now off each time the app starts. Its hours and group size are still remembered.

## 0.3.0

- Warm-up: build up hours for up to 32 games together before collecting cards one game at a time. Off by default.
- Idling pauses while you play a real game and resumes afterwards.
- Settings window.

## 0.2.0

- Tray icon: closing the window keeps the app running.
- Notifications when a game is done, Steam closes or drops can't be checked.
- Choose the game order and permanently exclude games.
- The window title shows the version.

## 0.1.0

- Sign in on Steam's own page, list games with card drops left, and idle them one at a time.
- Pause, resume and skip.
