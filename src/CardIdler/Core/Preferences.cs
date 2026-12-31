using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CardIdler.Core
{
    public enum GameOrder { Own, FewestDrops, MostHours, MostValuable }

    public enum AppTheme { System, Light, Dark }

    /// <summary>The user's saved choices. Contains app ids only, nothing about the account.</summary>
    public sealed class Preferences
    {
        public List<uint> Order { get; set; } = new List<uint>();
        public List<uint> Excluded { get; set; } = new List<uint>();
        public bool TrayNoticeShown { get; set; }

        /// <summary>How the list is sorted. Order keeps the user's own order meanwhile.</summary>
        public GameOrder Sort { get; set; }

        /// <summary>Whether it was idling when last open, and which game (0 for none), to carry on after Windows starts.</summary>
        public bool WasIdling { get; set; }
        public uint LastGame { get; set; }

        /// <summary>When Windows starts the app, idle even if it was paused before. Otherwise only carry on.</summary>
        public bool AlwaysStartIdling { get; set; } = true;

        /// <summary>Games the user allowed although they are under the refund limit.</summary>
        public List<uint> Allowed { get; set; } = new List<uint>();
        public AppTheme Theme { get; set; }
        /// <summary>Closing the window ends the app instead of leaving it in the tray.</summary>
        public bool ExitOnClose { get; set; }
        public bool HoldRefundable { get; set; }
        public bool KeepAwake { get; set; }

        /// <summary>Off by default, because it downloads prices from a website that isn't Steam's.</summary>
        public bool ShowCardValues { get; set; }

        public bool CheckForUpdates { get; set; } = true;
        public DateTimeOffset LastUpdateCheck { get; set; }
        /// <summary>The newest release when last checked, such as "0.8.0".</summary>
        public string LatestVersion { get; set; }

        /// <summary>The currency code for card values, or empty to use Steam's.</summary>
        public string Currency { get; set; } = "";

        /// <summary>Hours without a drop before a game moves to the end of the list.</summary>
        public double StallHours { get; set; } = 4;
        public const double MinStallHours = 1, MaxStallHours = 24;

        /// <summary>
        /// Never saved, so it is off at every start: many accounts don't need it, and it takes
        /// many games past Steam's refund limit at once.
        /// </summary>
        [JsonIgnore]
        public bool WarmUp { get; set; }
        public double WarmUpHours { get; set; } = 3;
        public int WarmUpGames { get; set; } = MaxGames - 2;
        public bool PauseWhilePlaying { get; set; } = true;

        /// <summary>The most games Steam counts as running at once.</summary>
        public const int MaxGames = 32;
        public const double MinHours = 0.5, MaxHours = 10;

        public static Preferences Load(string path)
        {
            if (!File.Exists(path)) return new Preferences();
            try
            {
                Preferences loaded = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new Preferences();
                loaded.Order ??= new List<uint>();
                loaded.Excluded ??= new List<uint>();
                loaded.Allowed ??= new List<uint>();
                if (!Enum.IsDefined(loaded.Sort)) loaded.Sort = GameOrder.Own;
                if (!Enum.IsDefined(loaded.Theme)) loaded.Theme = AppTheme.System;
                loaded.DropValueOrder();
                if (Core.Currency.Find(loaded.Currency) == null) loaded.Currency = "";
                loaded.StallHours = Math.Clamp(loaded.StallHours, MinStallHours, MaxStallHours);
                loaded.WarmUpHours = Math.Clamp(loaded.WarmUpHours, MinHours, MaxHours);
                loaded.WarmUpGames = Math.Clamp(loaded.WarmUpGames, 1, MaxGames);
                return loaded;
            }
            catch (JsonException)
            {
                // Keep the unreadable file so the next save doesn't destroy it.
                File.Move(path, path + ".bad", true);
                return new Preferences();
            }
        }

        /// <summary>Without card values there is nothing to sort by.</summary>
        public void DropValueOrder()
        {
            if (Sort == GameOrder.MostValuable && !ShowCardValues) Sort = GameOrder.Own;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // Write then swap, so a crash mid-write can't leave half a file.
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".tmp", path, true);
        }

        /// <summary>Copies the queue's choices, keeping those for games not currently listed.</summary>
        public void UpdateFrom(IdleQueue queue)
        {
            List<uint> listed = queue.OwnOrder;
            Order = listed.Concat(Order.Except(listed)).ToList();
            Excluded = queue.Games.Where(queue.IsExcluded).Select(g => g.AppId).Concat(Excluded.Except(listed)).ToList();
            Allowed = queue.Games.Where(queue.IsAllowed).Select(g => g.AppId).Concat(Allowed.Except(listed)).ToList();
        }
    }
}
