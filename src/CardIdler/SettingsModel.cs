using System.Runtime.CompilerServices;
using CardIdler.Core;

namespace CardIdler;

/// <summary>The settings as shown, before they are used.</summary>
public sealed class SettingsModel : Observable
{
    private bool reading;

    /// <summary>The user changed something.</summary>
    public event Action Edited;

    public static IReadOnlyList<string> Currencies { get; } =
        Core.Currency.All.Select(c => $"{c.Name} ({c.Code})").Prepend("Automatic (same as Steam)").ToList();

    public bool PauseWhilePlaying { get; set => Set(ref field, value); }
    public bool KeepAwake { get; set => Set(ref field, value); }
    public bool HoldRefundable { get; set => Set(ref field, value); }
    public bool WarmUp { get; set => Set(ref field, value); }
    public bool ShowCardValues { get; set => Set(ref field, value); }
    public bool StartWithWindows { get; set => Set(ref field, value); }
    public bool AlwaysStartIdling { get; set => Set(ref field, value); }
    public bool CheckForUpdates { get; set => Set(ref field, value); }

    // A number is null while its box is empty, and a choice -1 while its list is being filled.
    public decimal? StallHours { get; set => Set(ref field, value, value != null); }
    public decimal? WarmUpHours { get; set => Set(ref field, value, value != null); }
    public decimal? WarmUpGames { get; set => Set(ref field, value, value != null); }
    public int Currency { get; set => Set(ref field, value, value >= 0); }
    public int Theme { get; set => Set(ref field, value, value >= 0); }
    public int CloseAction { get; set => Set(ref field, value, value >= 0); }
    public bool ExitOnClose => CloseAction == 1;

    private void Set<T>(ref T field, T value, bool usable = true, [CallerMemberName] string property = null)
    {
        if (!usable || EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Refresh(property);
        if (!reading) Edited?.Invoke();
    }

    public void Read(Preferences preferences, bool startWithWindows)
    {
        reading = true;
        PauseWhilePlaying = preferences.PauseWhilePlaying;
        KeepAwake = preferences.KeepAwake;
        HoldRefundable = preferences.HoldRefundable;
        StallHours = (decimal)preferences.StallHours;
        WarmUp = preferences.WarmUp;
        WarmUpHours = (decimal)preferences.WarmUpHours;
        WarmUpGames = preferences.WarmUpGames;
        ShowCardValues = preferences.ShowCardValues;
        Currency = 1 + Core.Currency.All.ToList().FindIndex(c => c.Code == preferences.Currency); // not found is -1
        Theme = (int)preferences.Theme;
        CloseAction = preferences.ExitOnClose ? 1 : 0;
        StartWithWindows = startWithWindows;
        AlwaysStartIdling = preferences.AlwaysStartIdling;
        CheckForUpdates = preferences.CheckForUpdates;
        reading = false;
    }

    public void ApplyTo(Preferences preferences)
    {
        preferences.PauseWhilePlaying = PauseWhilePlaying;
        preferences.KeepAwake = KeepAwake;
        preferences.HoldRefundable = HoldRefundable;
        preferences.StallHours = Math.Clamp((double)StallHours, Preferences.MinStallHours, Preferences.MaxStallHours);
        preferences.WarmUp = WarmUp;
        preferences.WarmUpHours = Math.Clamp((double)WarmUpHours, Preferences.MinHours, Preferences.MaxHours);
        preferences.WarmUpGames = Math.Clamp((int)WarmUpGames, 1, Preferences.MaxGames);
        preferences.ShowCardValues = ShowCardValues;
        preferences.DropValueOrder();
        preferences.Currency = Currency > 0 ? Core.Currency.All[Currency - 1].Code : "";
        preferences.Theme = (AppTheme)Theme;
        preferences.ExitOnClose = ExitOnClose;
        preferences.AlwaysStartIdling = AlwaysStartIdling;
        preferences.CheckForUpdates = CheckForUpdates;
    }
}
