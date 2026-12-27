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

        Console.WriteLine(failures == 0 ? "All tests passed." : failures + " test(s) failed.");
        return failures == 0 ? 0 : 1;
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
            new Preferences { Order = { 5, 6 }, Excluded = { 7 }, TrayNoticeShown = true }.Save(path);
            Preferences loaded = Preferences.Load(path);
            Equal("order round trip", "5,6", string.Join(",", loaded.Order));
            Equal("exclude round trip", "7", string.Join(",", loaded.Excluded));
            Equal("flag round trip", true, loaded.TrayNoticeShown);
            File.WriteAllText(path, "{\"Order\":[4],\"WarmUpGames\":500,\"WarmUpHours\":-1}");
            loaded = Preferences.Load(path);
            Equal("limits group size", 32, loaded.WarmUpGames);
            Equal("limits hours", 0.5, loaded.WarmUpHours);
            Equal("old file gets defaults", true, loaded.PauseWhilePlaying);
            Equal("warm-up is off by default", false, loaded.WarmUp);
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

    private static void Equal<T>(string name, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual)) return;
        failures++;
        Console.WriteLine("FAIL " + name + ": expected " + expected + ", got " + actual);
    }
}
