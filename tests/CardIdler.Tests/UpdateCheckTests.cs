using System;
using System.Net.Http;
using System.Threading.Tasks;
using CardIdler.Core;

internal static class UpdateCheckTests
{
    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static void Equal<T>(string name, T expected, T actual) => Tests.Equal("updates: " + name, expected, actual);

    public static void Run()
    {
        var time = new FakeTime();
        var preferences = new Preferences();
        int downloads = 0;
        Func<Task<string>> answer = () => Task.FromResult(@"{""tag_name"":""v0.10.0"",""html_url"":""https://example.com""}");
        UpdateCheck Open(string version = "0.9.0") => new(version, preferences, () => { downloads++; return answer(); }, time);
        bool Check(UpdateCheck c) => c.CheckAsync().GetAwaiter().GetResult();

        UpdateCheck updates = Open();
        Equal("due at first", true, updates.IsDue);
        Equal("nothing known at first", (string)null, updates.NewVersion);
        Equal("checked", true, Check(updates));
        Equal("newer, compared as numbers", "0.10.0", updates.NewVersion);
        Equal("not due again the same day", false, updates.IsDue);
        Equal("remembered after a restart", "False 0.10.0", Open().IsDue + " " + Open().NewVersion);
        Equal("gone after updating", (string)null, Open("0.10.0").NewVersion);
        Equal("an older release is no news", (string)null, Open("0.11.0").NewVersion);

        preferences.CheckForUpdates = false;
        Equal("no notice when turned off", (string)null, updates.NewVersion);
        time.Now = time.Now.AddDays(1);
        Equal("not due when turned off", false, updates.IsDue);
        preferences.CheckForUpdates = true;
        Equal("due after a day", true, updates.IsDue);

        foreach (Func<Task<string>> bad in new Func<Task<string>>[]
        {
            () => throw new HttpRequestException("down"), () => throw new TaskCanceledException("slow"), () => Task.FromResult("<html>"),
            () => Task.FromResult("{}"), () => Task.FromResult("[]"), () => Task.FromResult(@"{""tag_name"":""nightly""}"), () => Task.FromResult(@"{""tag_name"":5}"),
        })
        {
            answer = bad;
            Equal("failed", false, Check(updates));
            Equal("the last answer stays", "0.10.0", updates.NewVersion);
            Equal("not again right away", false, updates.IsDue);
            time.Now = time.Now.AddHours(1);
            Equal("again in an hour", true, updates.IsDue);
        }

        var slow = new TaskCompletionSource<string>();
        answer = () => slow.Task;
        downloads = 0;
        Task<bool> first = updates.CheckAsync();
        Equal("only one check at a time", "False False", updates.IsDue + " " + Check(updates));
        slow.SetResult(@"{""tag_name"":""v1.0.0""}");
        Equal("the first one finishes", "True 1 1.0.0", first.GetAwaiter().GetResult() + " " + downloads + " " + updates.NewVersion);
        time.Now = time.Now.AddDays(-30);
        Equal("a clock set back doesn't block it", true, Open().IsDue);
    }
}
