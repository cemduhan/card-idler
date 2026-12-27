using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CardIdler.Core
{
    /// <summary>The user's saved choices. Contains app ids only, nothing about the account.</summary>
    public sealed class Preferences
    {
        public List<uint> Order { get; set; } = new List<uint>();
        public List<uint> Excluded { get; set; } = new List<uint>();
        public bool TrayNoticeShown { get; set; }

        public static Preferences Load(string path)
        {
            if (!File.Exists(path)) return new Preferences();
            try
            {
                Preferences loaded = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new Preferences();
                loaded.Order ??= new List<uint>();
                loaded.Excluded ??= new List<uint>();
                return loaded;
            }
            catch (JsonException)
            {
                // Keep the unreadable file so the next save doesn't destroy it.
                File.Move(path, path + ".bad", true);
                return new Preferences();
            }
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
            List<uint> listed = queue.Games.Select(g => g.AppId).ToList();
            Order = listed.Concat(Order.Except(listed)).ToList();
            Excluded = queue.Games.Where(queue.IsExcluded).Select(g => g.AppId).Concat(Excluded.Except(listed)).ToList();
        }
    }
}
