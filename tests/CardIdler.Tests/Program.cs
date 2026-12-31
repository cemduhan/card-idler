using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardIdler.Core;

internal static class Tests
{
    private static int failures;

    // Hand-written to follow the badges page's structure; not a capture of a real account.
    private const string BadgesPage = @"
<script>g_steamID = ""76561197960265729"";</script>
<a class=""pagelink"" href=""?p=2"">2</a> <a class=""pagelink"" href=""?l=english&amp;p=11"">11</a>
<a href=""/other?p=99"">not pagination</a>
<div class=""badge_row is_link"">
  <a class=""badge_row_overlay"" href=""https://steamcommunity.com/id/x/gamecards/220/""></a>
  <div class=""badge_title_stats_playtime"">1,234.5 hrs on record</div>
  <span class=""progress_info_bold"">3 card drops remaining</span>
  <div class=""badge_title"">
     Tom &amp; Jerry&nbsp;<span class=""badge_view_details"">View details</span></div>
</div>
<div class=""badge_row is_link"">
  <a class=""badge_row_overlay"" href=""https://steamcommunity.com/id/x/gamecards/400/""></a>
  <span class=""progress_info_bold"">No card drops remaining</span>
  <div class=""badge_title"">Finished</div>
</div>
<div class=""badge_row is_link"">
  <a class=""badge_row_overlay"" href=""https://steamcommunity.com/id/x/badges/13""></a>
  <div class=""badge_title"">Years of Service</div>
</div>
<div class=""badge_row is_link"">
  <a class=""badge_row_overlay"" href=""https://steamcommunity.com/id/x/gamecards/620/""></a>
  <span class=""progress_info_bold"">1 card drop remaining</span>
  <div class=""badge_title"">Never Played</div>
</div>";

    private static int Main()
    {
        IdlerTests.Run();
        CardPricesTests.Run();
        UpdateCheckTests.Run();
        List<CardGame> games = BadgeParser.ParseGames(BadgesPage);
        Equal("only games with drops", 2, games.Count);
        Equal("app id", 220u, games[0].AppId);
        Equal("name decoded", "Tom & Jerry", games[0].Name);
        Equal("drops", 3, games[0].DropsRemaining);
        Equal("hours", 1234.5, games[0].HoursPlayed);
        Equal("singular drop", 1, games[1].DropsRemaining);
        Equal("no playtime", 0.0, games[1].HoursPlayed);
        Equal("page count", 11, BadgeParser.ParsePageCount(BadgesPage));
        Equal("single page", 1, BadgeParser.ParsePageCount(""));
        Equal("signed in", (ulong?)76561197960265729, BadgeParser.GetSignedInSteamId(BadgesPage));
        Equal("signed out", (ulong?)null, BadgeParser.GetSignedInSteamId("g_steamID = false;"));
        Equal("clearly signed out", true, BadgeParser.IsSignedOut("g_steamID = false;"));
        Equal("error page is not signed out", false, BadgeParser.IsSignedOut("<h1>Sorry!</h1>"));
        Equal("zero drops", (int?)0, BadgeParser.ParseDropsRemaining(@"<span class=""progress_info_bold"">No card drops remaining</span>"));
        Equal("error page is unknown, not zero", (int?)null, BadgeParser.ParseDropsRemaining("<h1>Sorry!</h1>"));

        IdleQueue queue = NewQueue();
        Equal("starts stopped", QueueState.Stopped, queue.State);
        queue.Start();
        Equal("starts first game", 1u, queue.Current.AppId);
        queue.UpdateDrops(1, null);
        Equal("unknown keeps game", 1u, queue.Current.AppId);
        queue.UpdateDrops(1, 1);
        Equal("still has drops", 1u, queue.Current.AppId);
        queue.Pause();
        Equal("paused", QueueState.Paused, queue.State);
        queue.Start();
        Equal("resumes same game", 1u, queue.Current.AppId);
        queue.UpdateDrops(1, 0);
        Equal("moves on when done", 2u, queue.Current.AppId);
        queue.Pause();
        queue.Skip(queue.Current);
        Equal("skip moves on", 3u, queue.Current.AppId);
        Equal("skip stays paused", QueueState.Paused, queue.State);
        queue.Start();
        queue.UpdateDrops(3, 0);
        Equal("skipped game is not revisited", (CardGame)null, queue.Current);
        Equal("stops at end", QueueState.Stopped, queue.State);

        TestOrderAndExcludes();
        TestPreferencesFile();
        TestWarmUp();
        TestUpdateKeepsIdling();
        TestPostponeAndTop();
        TestRefundHold();
        TestGroupMoves();
        TestPassOver();
        TestDropHistory();
        TestSwitchTo();
        TestCountdown();
        TestAutomaticOrder();
        TestValueOrder();
        TestSteamPages();
        TestGameSearch();
        TestDropStats();
        TestDropRecords();
        TestIconFiles();

        Console.WriteLine(failures == 0 ? "All tests passed." : failures + " test(s) failed.");
        return failures == 0 ? 0 : 1;
    }

    private static void TestValueOrder()
    {
        IdleQueue queue = NewQueue();
        var byValue = new Preferences { Sort = GameOrder.MostValuable, ShowCardValues = true };
        queue.Configure(byValue);
        Equal("value: own order without prices", "1,2,3", Ids(queue));
        var prices = new Dictionary<uint, double> { [2] = 9, [3] = 5 };
        queue.PriceOf = id => prices.GetValueOrDefault(id);
        queue.Configure(byValue);
        Equal("value: highest price per card first, unknown last", "2,3,1", Ids(queue));
        queue.Start();
        prices[3] = 20;
        queue.Configure(byValue);
        Equal("value: new prices sort again", "3,2,1", Ids(queue));
        Equal("value: without interrupting", 2u, queue.Current.AppId);
        queue.Configure(new Preferences());
        Equal("value: own order comes back", "1,2,3", Ids(queue));

        string path = Path.GetTempFileName();
        try
        {
            byValue.Save(path);
            Equal("value: order is remembered", GameOrder.MostValuable, Preferences.Load(path).Sort);
            byValue.ShowCardValues = false;
            byValue.Save(path);
            Equal("value: but not without card values", GameOrder.Own, Preferences.Load(path).Sort);
        }
        finally { File.Delete(path); }
    }

    private static void TestSteamPages()
    {
        foreach (string url in new[] { "https://steamcommunity.com/id/x/badges/", "https://steamcommunity.com/profiles/7/gamecards/220/?l=english", "https://steamcommunity.com/market/?l=english" })
            Equal("may read " + url, true, SteamPages.MayRead(new Uri(url)));
        foreach (string url in new[] { "https://steamcommunity.com/login/home/?goto=my%2Fbadges%2F", "https://steamcommunity.com/Login", "https://steamcommunity.com/openid/login",
            "https://login.steampowered.com/", "https://store.steampowered.com/login/", "https://help.steampowered.com/wizard", "http://steamcommunity.com/my/badges", "about:blank" })
            Equal("may not read " + url, false, SteamPages.MayRead(new Uri(url)));
        Equal("may not read nothing", false, SteamPages.MayRead(null));
        Equal("store page", "steam://openurl/https://store.steampowered.com/app/220", SteamPages.Store(220));
        Equal("card page", "steam://openurl/https://steamcommunity.com/my/gamecards/220/", SteamPages.Cards(220));
    }

    private static void TestOrderAndExcludes()
    {
        var saved = new Preferences { Order = { 99, 3 }, Excluded = { 1, 98 } };
        IdleQueue queue = NewQueue(saved);
        Equal("saved order first, new games after", "3,1,2", Ids(queue));

        queue.Start();
        Equal("starts top of saved order", 3u, queue.Current.AppId);
        queue.Move(queue.Games[2], -1);
        Equal("move up", "3,2,1", Ids(queue));
        queue.Move(queue.Games[0], -1);
        queue.Move(queue.Games[2], 1);
        Equal("moves past the ends do nothing", "3,2,1", Ids(queue));
        queue.Move(queue.Games[0], 1);
        Equal("moving doesn't interrupt", 3u, queue.Current.AppId);

        queue.SetExcluded(queue.Current, true);
        Equal("excluding current moves on", 2u, queue.Current.AppId);
        queue.Pause();
        queue.SetExcluded(queue.Current, true);
        Equal("excluded games never idle", (CardGame)null, queue.Current);
        Equal("nothing to do", false, queue.HasWork);
        queue.SetExcluded(queue.Games[0], false);
        Equal("included again", true, queue.HasWork);

        saved.UpdateFrom(queue);
        Equal("saves order, keeps unlisted", "2,3,1,99", string.Join(",", saved.Order));
        Equal("saves excludes, keeps unlisted", "3,1,98", string.Join(",", saved.Excluded));
        Equal("survives reload", 2u, StartedGame(NewQueue(saved)));
    }

    private static void TestPreferencesFile()
    {
        string folder = Path.Combine(Path.GetTempPath(), "CardIdlerTests-" + Guid.NewGuid());
        string path = Path.Combine(folder, "settings.json");
        try
        {
            Equal("missing file gives defaults", 0, Preferences.Load(path).Excluded.Count);
            new Preferences { Order = { 5, 6 }, Excluded = { 7 }, TrayNoticeShown = true, WarmUp = true, WarmUpGames = 12 }.Save(path);
            Preferences loaded = Preferences.Load(path);
            Equal("order round trip", "5,6", string.Join(",", loaded.Order));
            Equal("exclude round trip", "7", string.Join(",", loaded.Excluded));
            Equal("flag round trip", true, loaded.TrayNoticeShown);
            Equal("own order by default", GameOrder.Own, loaded.Sort);
            Equal("warm-up is off after a restart", false, loaded.WarmUp);
            Equal("warm-up size is remembered", 12, loaded.WarmUpGames);
            File.WriteAllText(path, "{\"Order\":[4],\"WarmUpGames\":500,\"WarmUpHours\":-1}");
            loaded = Preferences.Load(path);
            Equal("limits group size", 32, loaded.WarmUpGames);
            Equal("limits hours", 0.5, loaded.WarmUpHours);
            Equal("old file gets defaults", true, loaded.PauseWhilePlaying && loaded.AlwaysStartIdling);
            Equal("warm-up is off by default", false, loaded.WarmUp);
            new Preferences { Sort = GameOrder.MostHours, WasIdling = true, LastGame = 5 }.Save(path);
            loaded = Preferences.Load(path);
            Equal("sorting round trip", GameOrder.MostHours, loaded.Sort);
            Equal("last game round trip", "True 5", loaded.WasIdling + " " + loaded.LastGame);
            File.WriteAllText(path, "{\"Sort\":9}");
            Equal("unknown sorting gives own order", GameOrder.Own, Preferences.Load(path).Sort);
        File.WriteAllText(path, "{\"Theme\":9}");
        Equal("unknown theme follows Windows", AppTheme.System, Preferences.Load(path).Theme);
        new Preferences { Theme = AppTheme.Dark }.Save(path);
        Equal("theme is remembered", AppTheme.Dark, Preferences.Load(path).Theme);
            File.WriteAllText(path, "{ broken");
            Equal("broken file gives defaults", 0, Preferences.Load(path).Order.Count);
            Equal("broken file is kept", true, File.Exists(path + ".bad"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void TestWarmUp()
    {
        var settings = new Preferences { WarmUp = true, WarmUpHours = 3, WarmUpGames = 2 };
        var queue = new IdleQueue();
        queue.Load(new[]
        {
            new CardGame { AppId = 1, DropsRemaining = 1, HoursPlayed = 5 },
            new CardGame { AppId = 2, DropsRemaining = 1, HoursPlayed = 2 },
            new CardGame { AppId = 3, DropsRemaining = 1 },
            new CardGame { AppId = 4, DropsRemaining = 1 },
            new CardGame { AppId = 5, DropsRemaining = 1 }
        }, settings);
        queue.Start();
        Equal("warms up cold games up to the limit", "2,3", ActiveIds(queue));
        Equal("no single game in warm-up", (CardGame)null, queue.Current);
        Equal("time left is the slowest game", 3.0, queue.WarmUpHoursLeft);

        Equal("nothing changes early", false, queue.AddPlaytime(TimeSpan.FromMinutes(30)));
        Equal("warm game is replaced", true, queue.AddPlaytime(TimeSpan.FromMinutes(30)));
        Equal("others stay in the group", "3,4", ActiveIds(queue));

        queue.Pause();
        Equal("paused time doesn't count", false, queue.AddPlaytime(TimeSpan.FromHours(9)));
        queue.SetExcluded(queue.Games[3], true);
        Equal("excluded game is replaced", "3,5", ActiveIds(queue));
        Equal("stays paused", QueueState.Paused, queue.State);
        queue.Start();
        queue.Skip(queue.Games[4]);
        Equal("skip one of the group", "3", ActiveIds(queue));

        queue.AddPlaytime(TimeSpan.FromHours(2));
        Equal("then one at a time in list order", 1u, queue.Current.AppId);
        Equal("warm-up is over", false, queue.IsWarmingUp);
        queue.UpdateDrops(1, 0);
        Equal("next single game", 2u, queue.Current.AppId);

        queue.SetExcluded(queue.Games[3], false);
        Equal("including a cold game doesn't interrupt", 2u, queue.Current.AppId);
        queue.UpdateDrops(2, 0);
        Equal("cold game is warmed up next", "4", ActiveIds(queue));
        settings.WarmUp = false;
        queue.Configure(settings);
        Equal("turning it off returns to single", 3u, queue.Current.AppId);
        Equal("and keeps running", QueueState.Running, queue.State);
    }

    private static CardGame Game(uint id, int drops, double hours = 5)
    {
        return new CardGame { AppId = id, DropsRemaining = drops, HoursPlayed = hours };
    }

    private static void TestUpdateKeepsIdling()
    {
        var settings = new Preferences();
        IdleQueue queue = NewQueue(settings);
        queue.Move(queue.Games[2], -1); // 1,3,2
        queue.Start();
        queue.AddPlaytime(TimeSpan.FromHours(6));
        queue.Update(new[] { Game(4, 1), Game(2, 1), Game(1, 2), Game(3, 1) }, settings);
        Equal("update keeps order, adds new last", "1,3,2,4", Ids(queue));
        Equal("update keeps idling", "1 Running", queue.Current.AppId + " " + queue.State);
        Equal("update keeps counted hours", 6.0, queue.Current.HoursPlayed);
        Equal("update keeps time without drop", 6.0, queue.Current.HoursWithoutDrop);
        queue.Update(new[] { Game(1, 1), Game(2, 1), Game(3, 1) }, settings);
        Equal("a drop resets the time", 0.0, queue.Current.HoursWithoutDrop);
        queue.Pause();
        queue.Update(new[] { Game(2, 1), Game(3, 1) }, settings);
        Equal("finished game is replaced, stays paused", "3 Paused", queue.Current.AppId + " " + queue.State);
        queue.Update(new CardGame[0], settings);
        Equal("empty update stops", QueueState.Stopped, queue.State);

        settings.WarmUp = true;
        settings.WarmUpGames = 2;
        queue = new IdleQueue();
        queue.Load(new[] { Game(1, 1, 0), Game(2, 1, 0), Game(3, 1, 0) }, settings);
        queue.Start();
        queue.Update(new[] { Game(3, 1, 0), Game(2, 1, 0), Game(1, 1, 0) }, settings);
        Equal("update keeps the warm-up group", "1,2", ActiveIds(queue));
    }

    private static void TestPostponeAndTop()
    {
        IdleQueue queue = NewQueue();
        queue.Start();
        queue.MoveToTop(new[] { queue.Games[2] });
        Equal("idle next goes first", "3,1,2", Ids(queue));
        Equal("without interrupting", 1u, queue.Current.AppId);
        queue.Postpone();
        Equal("postponed game goes last", "3,2,1", Ids(queue));
        Equal("top game is next", 3u, queue.Current.AppId);

        queue = new IdleQueue();
        queue.Load(new[] { Game(1, 1) }, new Preferences());
        queue.Start();
        queue.AddPlaytime(TimeSpan.FromHours(5));
        queue.Postpone();
        Equal("the only game carries on", "1 Running", queue.Current.AppId + " " + queue.State);
        Equal("with a new count", 0.0, queue.Current.HoursWithoutDrop);
    }

    private static void TestGroupMoves()
    {
        var queue = new IdleQueue();
        queue.Load(Enumerable.Range(1, 5).Select(i => Game((uint)i, 1)), new Preferences());
        CardGame[] chosen = { queue.Games[3], queue.Games[1] }; // 4 and 2, selected out of order
        queue.Move(chosen, -1);
        Equal("group moves up", "2,1,4,3,5", Ids(queue));
        queue.Move(chosen, -1);
        Equal("group closes up at the top", "2,4,1,3,5", Ids(queue));
        queue.Move(chosen, -1);
        Equal("and keeps its order there", "2,4,1,3,5", Ids(queue));
        for (int i = 0; i < 6; i++) queue.Move(chosen, 1);
        Equal("same at the bottom", "1,3,5,2,4", Ids(queue));
        queue.MoveToTop(chosen);
        Equal("group goes to the top in order", "2,4,1,3,5", Ids(queue));
    }

    private static void TestPassOver()
    {
        IdleQueue queue = NewQueue();
        queue.Start();
        queue.PassOver(1);
        Equal("a game that won't start lets the next one try", "2 Running", queue.Current.AppId + " " + queue.State);
        Equal("without changing the order", "1,2,3", Ids(queue));
        queue.PassOver(2);
        queue.PassOver(3);
        Equal("after all failed, starts again at the top", "1 Running", queue.Current.AppId + " " + queue.State);
        queue.PassOver(1);
        queue.ClearPassedOver();
        Equal("clearing doesn't interrupt", 2u, queue.Current.AppId);
        queue.UpdateDrops(2, 0);
        Equal("then the game gets another try", 1u, queue.Current.AppId);

        var settings = new Preferences { WarmUp = true, WarmUpGames = 2 };
        queue = new IdleQueue();
        queue.Load(new[] { Game(1, 1, 0), Game(2, 1, 0), Game(3, 1, 0), Game(4, 1) }, settings);
        queue.Start();
        queue.PassOver(1);
        Equal("one bad game doesn't block warm-up", "2,3", ActiveIds(queue));
        queue.PassOver(2);
        queue.PassOver(3);
        Equal("no cold game left to try", "4", ActiveIds(queue));
        Equal("so warm-up gives way", false, queue.IsWarmingUp);

        queue = new IdleQueue();
        queue.Load(new[] { Game(1, 1) }, new Preferences());
        queue.Start();
        queue.PassOver(1);
        Equal("the only game is tried again", "1 Running", queue.Current.AppId + " " + queue.State);
    }

    private static void TestSwitchTo()
    {
        IdleQueue queue = NewQueue();
        queue.SwitchTo(queue.Games[2]);
        Equal("switching starts when stopped", "3 Running", queue.Current.AppId + " " + queue.State);
        queue.Pause();
        queue.SwitchTo(queue.Games[1]);
        Equal("and when paused", "2 Running", queue.Current.AppId + " " + queue.State);
        Equal("order stays", "1,2,3", Ids(queue));
        Equal("not to the current game", false, queue.CanSwitchTo(queue.Games[1]));
        queue.UpdateDrops(2, 0);
        Equal("then back to the list order", 1u, queue.Current.AppId);
        queue.Skip(queue.Games[0]);
        queue.SwitchTo(queue.Games[0]);
        Equal("a skipped game can be chosen", "1 False", queue.Current.AppId + " " + queue.IsSkipped(queue.Games[0]));
        queue.SetExcluded(queue.Games[2], true);
        queue.SwitchTo(queue.Games[2]);
        Equal("an excluded game can't", 1u, queue.Current.AppId);
        queue.Update(new[] { Game(2, 1), Game(1, 2) }, new Preferences());
        Equal("Refresh keeps the chosen game", 1u, queue.Current.AppId);

        queue = new IdleQueue();
        queue.Load(new[] { Game(1, 1, 0), Game(2, 1, 0), Game(3, 1, 0) }, new Preferences { WarmUp = true, WarmUpGames = 2 });
        queue.Start();
        queue.SwitchTo(queue.Games[1]);
        Equal("leaves warm-up for one game", "2 False", ActiveIds(queue) + " " + queue.IsWarmingUp);
        queue.AddPlaytime(TimeSpan.FromHours(1));
        Equal("and stays on it", "2", ActiveIds(queue));
        queue.UpdateDrops(2, 0);
        Equal("then warm-up goes on", "1,3", ActiveIds(queue));
    }

    private static CardGame[] SortGames()
    {
        return new[]
        {
            new CardGame { AppId = 1, Name = "A", DropsRemaining = 3, HoursPlayed = 1 },
            new CardGame { AppId = 2, Name = "B", DropsRemaining = 1, HoursPlayed = 5 },
            new CardGame { AppId = 3, Name = "C", DropsRemaining = 3, HoursPlayed = 9 },
            new CardGame { AppId = 4, Name = "D", DropsRemaining = 2, HoursPlayed = 5 }
        };
    }

    private static void TestAutomaticOrder()
    {
        var settings = new Preferences { Order = { 3, 1, 4, 2 }, Sort = GameOrder.FewestDrops };
        var queue = new IdleQueue();
        queue.Load(SortGames(), settings);
        Equal("fewest drops first, ties in own order", "2,4,3,1", Ids(queue));
        settings.UpdateFrom(queue);
        Equal("own order is kept", "3,1,4,2", string.Join(",", settings.Order));

        queue.Start();
        settings.Sort = GameOrder.MostHours;
        queue.Configure(settings);
        Equal("most hours first, ties in own order", "3,4,2,1", Ids(queue));
        Equal("sorting doesn't interrupt", 2u, queue.Current.AppId);
        settings.Sort = GameOrder.Own;
        queue.Configure(settings);
        Equal("back to own order", "3,1,4,2", Ids(queue));
        queue.Move(queue.Games[3], -1);
        settings.Sort = GameOrder.FewestDrops;
        queue.Configure(settings);
        settings.UpdateFrom(queue);
        Equal("own order includes later moves", "3,1,2,4", string.Join(",", settings.Order));

        queue.UpdateDrops(3, 1);
        Equal("a drop sorts again", "3,2,4,1", Ids(queue));
        queue.UpdateDrops(2, 0);
        Equal("a finished game hands over to the first", 3u, queue.Current.AppId);
        Equal("and goes last", "3,4,1,2", Ids(queue));

        queue.Postpone();
        Equal("a game without cards goes behind the others", "4,1,3,2", Ids(queue));
        Equal("and the next one takes over", 4u, queue.Current.AppId);
        CardGame[] fresh = SortGames();
        fresh[2].DropsRemaining = 1;
        queue.Update(fresh.Where(g => g.AppId != 2), settings);
        Equal("it stays there after a refresh", "4,1,3", Ids(queue));
        Equal("a refresh doesn't interrupt", 4u, queue.Current.AppId);
        settings.UpdateFrom(queue);
        Equal("own order survives all of it", "3,1,4,2", string.Join(",", settings.Order));
        queue.Postpone();
        queue.Postpone();
        Equal("with all postponed, the first gets another turn", 3u, queue.Current.AppId);
    }

    private static void TestGameSearch()
    {
        Equal("part of a name", true, GameSearch.Matches("Escape From Duckov", "duck"));
        Equal("no match", false, GameSearch.Matches("Escape From Duckov", "tank"));
        Equal("empty search shows all", true, GameSearch.Matches("Mini Metro", "  "));
        Equal("words in any order", true, GameSearch.Matches("Wall World 2", "2 wall"));
        Equal("every word must match", false, GameSearch.Matches("Wall World", "wall 2"));
        Equal("dots don't matter", true, GameSearch.Matches("Worms W.M.D", "wmd"));
        Equal("accents don't matter", true, GameSearch.Matches("Pok\u00e9mon", "pokemon"));
        Equal("apostrophes don't matter", true, GameSearch.Matches("Sister\u2019s Secrecy", "sisters"));
        Equal("missing name", false, GameSearch.Matches(null, "a"));
    }

    private static DropRecord Drop(string time, int cards, double minutes, bool timed)
    {
        return new DropRecord { Time = DateTimeOffset.Parse(time), Cards = cards, Minutes = minutes, Timed = timed };
    }

    private static void TestDropStats()
    {
        DateTimeOffset now = DateTimeOffset.Parse("2026-12-29T01:00:00+02:00");
        var records = new List<DropRecord>
        {
            Drop("2026-12-20T12:00:00+02:00", 1, 100, true),
            Drop("2026-12-22T23:59:00+02:00", 1, 0, false), // eight days ago by date
            Drop("2026-12-23T00:01:00+02:00", 2, 60, true),
            Drop("2026-12-28T23:59:00+02:00", 1, 999, false),
            Drop("2026-12-28T22:30:00+00:00", 3, 0, false) // already the 29th here
        };
        var stats = new DropStats(records, 40, now);
        Equal("cards today, by local date", 3, stats.Today);
        Equal("cards in the last 7 days", 6, stats.LastWeek);
        Equal("cards in total", 8, stats.Total);
        Equal("only watched drops are timed", 3, stats.TimedCards);
        Equal("too few timed cards for an average", (double?)null, stats.MinutesPerCard);
        Equal("recording since", records[0].Time, stats.Since.Value);

        records.Add(Drop("2026-12-28T12:00:00+02:00", 2, 50, true));
        stats = new DropStats(records, 40, now);
        Equal("average counts time still waiting for a card", (double?)50, stats.MinutesPerCard);

        stats = new DropStats(new List<DropRecord>(), 0, now);
        Equal("nothing recorded", "0 0 0 False", stats.Today + " " + stats.LastWeek + " " + stats.Total + " " + stats.Since.HasValue);

        var perDay = new List<DropRecord>
        {
            new DropRecord { Time = new DateTimeOffset(2026, 3, 10, 23, 30, 0, TimeSpan.Zero), Cards = 2 }, // the 11th at UTC+1
            new DropRecord { Time = new DateTimeOffset(2026, 3, 9, 12, 0, 0, TimeSpan.Zero), Cards = 1 },
            new DropRecord { Time = new DateTimeOffset(2026, 3, 9, 13, 0, 0, TimeSpan.Zero), Cards = 1 },
            new DropRecord { Time = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero), Cards = 5 }, // too old
            new DropRecord { Time = new DateTimeOffset(2026, 3, 13, 12, 0, 0, TimeSpan.Zero), Cards = 7 } // the clock was wrong
        };
        Equal("cards per day, oldest first", "2,0,2,0",
            string.Join(",", DropStats.CardsPerDay(perDay, 4, new DateTimeOffset(2026, 3, 12, 0, 10, 0, TimeSpan.FromHours(1)))));
        Equal("minutes", "50 min", DropStats.FormatTime(50));
        Equal("long minutes", "119 min", DropStats.FormatTime(119));
        Equal("hours", "2 h", DropStats.FormatTime(120));
        Equal("many hours", "47 h", DropStats.FormatTime(47 * 60));
        Equal("days", "10 days", DropStats.FormatTime(302 * 50));
    }

    private static void TestDropRecords()
    {
        string folder = Path.Combine(Path.GetTempPath(), "CardIdlerTests-" + Guid.NewGuid());
        try
        {
            DateTimeOffset now = DateTimeOffset.Parse("2026-12-29T12:00:00+00:00");
            var history = new DropHistory(folder);
            Equal("no records yet", 0, history.Records.Count);
            history.Update(1, "A", 3, false, now);
            history.Update(2, "B", 3, false, now);
            history.AddIdleTime(1, TimeSpan.FromMinutes(30));
            history.Update(1, "A", 2, true, now);
            history.AddIdleTime(1, TimeSpan.FromMinutes(5));
            history.AddIdleTime(2, TimeSpan.FromMinutes(7));
            Equal("a drop is added to the records", "1 30", history.Records.Count + " " + history.Records[0].Minutes);
            Equal("minutes waiting for a card", 12.0, Math.Round(history.WaitingMinutes, 3));
            history.Save();
            File.AppendAllText(Path.Combine(folder, "drops.jsonl"), "\n{ cut o\nnull\n{\"Cards\":2,\"AppId\":2}\n");
            history = new DropHistory(folder);
            Equal("records are read back, broken lines left out", "1,2", string.Join(",", history.Records.Select(r => r.Cards)));
            Equal("waiting minutes are read back", 12.0, Math.Round(history.WaitingMinutes, 3));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void TestIconFiles()
    {
        string steam = Path.Combine(Path.GetTempPath(), "CardIdlerTests-" + Guid.NewGuid());
        string cache = Path.Combine(steam, "appcache", "librarycache");
        try
        {
            Equal("no Steam folder", (string)null, IconFiles.Find(null, 10));
            Equal("no cache folder", (string)null, IconFiles.Find(steam, 10));
            string hash = new string('a', 40);
            Directory.CreateDirectory(Path.Combine(cache, "10", hash));
            File.WriteAllText(Path.Combine(cache, "10", "header.jpg"), "");
            File.WriteAllText(Path.Combine(cache, "10", hash, "library_hero.jpg"), "");
            Equal("other pictures aren't icons", (string)null, IconFiles.Find(steam, 10));
            string icon = Path.Combine(cache, "10", hash + ".jpg");
            File.WriteAllText(icon, "");
            Equal("icon", icon, IconFiles.Find(steam, 10));
            string old = Path.Combine(cache, "20_icon.jpg");
            File.WriteAllText(old, "");
            Equal("icon from an older Steam", old, IconFiles.Find(steam, 20));

            Equal("no large picture", (string)null, IconFiles.FindPicture(steam, 30, "header.jpg"));
            string game = Path.Combine(steam, "appcache", "librarycache", "30"), newer = Path.Combine(game, "abc");
            Directory.CreateDirectory(newer);
            string second = Path.Combine(game, "library_header.jpg"), first = Path.Combine(game, "header.jpg"), inside = Path.Combine(newer, "header.jpg");
            File.WriteAllText(second, "");
            Equal("another name", second, IconFiles.FindPicture(steam, 30, "header.jpg", "library_header.jpg"));
            File.WriteAllText(first, "");
            Equal("the first name wins", first, IconFiles.FindPicture(steam, 30, "header.jpg", "library_header.jpg"));
            File.WriteAllText(inside, "");
            File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddDays(-1));
            Equal("the newest of the same name", inside, IconFiles.FindPicture(steam, 30, "header.jpg"));
            Equal("no Steam folder, no picture", (string)null, IconFiles.FindPicture(null, 30, "header.jpg"));
        }
        finally
        {
            if (Directory.Exists(steam)) Directory.Delete(steam, true);
        }
    }

    private static void TestCountdown()
    {
        Equal("countdown starts at the full time", "10 min", Countdown.Format(TimeSpan.FromSeconds(599.9)));
        Equal("countdown goes to the nearest minute", "8 min", Countdown.Format(TimeSpan.FromSeconds(8 * 60 + 20)));
        Equal("countdown at one minute", "1 min", Countdown.Format(TimeSpan.FromSeconds(60)));
        Equal("countdown in the last minute", "less than a minute", Countdown.Format(TimeSpan.FromSeconds(59)));
        Equal("countdown when overdue", "less than a minute", Countdown.Format(TimeSpan.FromMinutes(-5)));
    }

    private static void TestDropHistory()
    {
        string folder = Path.Combine(Path.GetTempPath(), "CardIdlerTests-" + Guid.NewGuid());
        string log = Path.Combine(folder, "drops.jsonl");
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(1));
        try
        {
            var history = new DropHistory(folder);
            history.Update(1, "A & B", 3, true, now);
            history.Update(2, "C", 0, true, now);
            Equal("first sight is not a drop", false, File.Exists(log));
            Equal("finished games aren't followed", "1", string.Join(",", history.KnownGames));
            history.AddIdleTime(1, TimeSpan.FromMinutes(12.34));
            history.AddIdleTime(9, TimeSpan.FromMinutes(5));
            history.Save();

            history = new DropHistory(folder);
            history.AddIdleTime(1, TimeSpan.FromMinutes(10));
            history.Update(1, null, 1, true, now);
            Equal("line with cards, idle time across restarts and known name",
                "{\"Time\":\"2026-01-02T03:04:05+01:00\",\"AppId\":1,\"Name\":\"A & B\",\"Cards\":2,\"Left\":1,\"Minutes\":22.3,\"Timed\":true}\n", File.ReadAllText(log));

            File.AppendAllText(log, "{\"cut off");
            history.Update(1, "A & B", 5, true, now);
            history.Update(1, "A & B", 4, false, now);
            string[] lines = File.ReadAllLines(log);
            Equal("more drops is not a line, and a cut-off line is left alone", 3, lines.Length);
            Equal("idle time starts again after a drop", true, lines[2].Contains("\"Cards\":1,\"Left\":4,\"Minutes\":0,\"Timed\":false"));

            history.ForgetAll();
            history.Update(1, "A & B", 1, true, now);
            Equal("forgotten counts start over", 3, File.ReadAllLines(log).Length);

            File.WriteAllText(Path.Combine(folder, "counts.json"), "{ broken");
            Equal("unreadable counts start over", 0, new DropHistory(folder).KnownGames.Count);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void TestRefundHold()
    {
        var settings = new Preferences { HoldRefundable = true };
        var queue = new IdleQueue();
        queue.Load(new[] { Game(1, 1, 0.5), Game(2, 1, 2), Game(3, 1, 0) }, settings);
        queue.Start();
        Equal("holds games under 2 hours", 2u, queue.Current.AppId);
        queue.Allow(queue.Games[2]);
        queue.UpdateDrops(2, 0);
        Equal("allowed game is idled", 3u, queue.Current.AppId);
        settings.UpdateFrom(queue);
        Equal("allowed is saved", "3", string.Join(",", settings.Allowed));
        queue.SetExcluded(queue.Games[2], true);
        Equal("excluding withdraws it", false, queue.IsAllowed(queue.Games[2]));
        Equal("only held games left", false, queue.HasWork);
        settings.HoldRefundable = false;
        queue.Configure(settings);
        queue.Start();
        Equal("turning it off releases them", 1u, queue.Current.AppId);
        settings.StallHours = 6;
        queue.Configure(settings);
        Equal("other settings don't interrupt", 1u, queue.Current.AppId);
        settings.HoldRefundable = true;
        queue.Configure(settings);
        Equal("turning it on stops a held game", (CardGame)null, queue.Current);
    }

    private static string ActiveIds(IdleQueue queue)
    {
        return string.Join(",", queue.Active.Select(g => g.AppId));
    }

    private static string Ids(IdleQueue queue)
    {
        return string.Join(",", queue.Games.Select(g => g.AppId));
    }

    private static uint StartedGame(IdleQueue queue)
    {
        queue.Start();
        return queue.Current.AppId;
    }

    private static IdleQueue NewQueue(Preferences preferences = null)
    {
        var queue = new IdleQueue();
        queue.Load(new[]
        {
            new CardGame { AppId = 1, Name = "A", DropsRemaining = 2 },
            new CardGame { AppId = 2, Name = "B", DropsRemaining = 1 },
            new CardGame { AppId = 3, Name = "C", DropsRemaining = 1 }
        }, preferences ?? new Preferences());
        return queue;
    }

    internal static void Equal<T>(string name, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual)) return;
        failures++;
        Console.WriteLine("FAIL " + name + ": expected " + expected + ", got " + actual);
    }
}
