using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CardIdler.Core
{
    /// <summary>One line of drops.jsonl: cards that dropped from a game since it was last looked at.</summary>
    public sealed class DropRecord
    {
        /// <summary>When the drop was noticed, up to one check later than the drop itself.</summary>
        public DateTimeOffset Time { get; set; }
        public uint AppId { get; set; }
        public string Name { get; set; }
        public int Cards { get; set; }
        public int Left { get; set; }

        /// <summary>Minutes the game idled alone since its previous line.</summary>
        public double Minutes { get; set; }

        /// <summary>
        /// False when the drop was only noticed later, for example after a restart. It may not come
        /// from idling, so it counts for totals but not for the average time per card.
        /// </summary>
        public bool Timed { get; set; }
    }

    /// <summary>
    /// Keeps a local history of card drops. drops.jsonl only ever grows; counts.json holds each game's
    /// last known drops left and its idle minutes since, so nothing is missed between runs.
    /// Neither says whose account it is.
    /// </summary>
    public sealed class DropHistory
    {
        public sealed class Count
        {
            public string Name { get; set; }
            public int Left { get; set; }
            public double Minutes { get; set; }
        }

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        private readonly string historyPath;
        private readonly string countsPath;
        private Dictionary<uint, Count> counts = new Dictionary<uint, Count>();
        private readonly List<DropRecord> records = new List<DropRecord>();

        public DropHistory(string folder)
        {
            historyPath = Path.Combine(folder, "drops.jsonl");
            countsPath = Path.Combine(folder, "counts.json");
            try
            {
                if (File.Exists(countsPath))
                    counts = JsonSerializer.Deserialize<Dictionary<uint, Count>>(File.ReadAllText(countsPath)) ?? counts;
                foreach (uint broken in counts.Where(c => c.Value == null).Select(c => c.Key).ToList()) counts.Remove(broken);
            }
            catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException)
            {
                // Without counts, the next look at each game is simply a new starting point.
            }
            ReadRecords();
        }

        private void ReadRecords()
        {
            try
            {
                if (!File.Exists(historyPath)) return;
                foreach (string line in File.ReadLines(historyPath))
                {
                    try
                    {
                        DropRecord record = string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<DropRecord>(line);
                        if (record != null) records.Add(record);
                    }
                    catch (JsonException)
                    {
                        // A crash can cut a line short; the others are still good.
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Statistics start from here; the file itself is left alone.
            }
        }

        public IReadOnlyList<DropRecord> Records { get { return records; } }

        /// <summary>Minutes that games have idled alone since their last card.</summary>
        public double WaitingMinutes { get { return counts.Values.Sum(c => c.Minutes); } }

        /// <summary>Games that had drops left when last seen.</summary>
        public List<uint> KnownGames { get { return counts.Keys.ToList(); } }

        /// <summary>Adds time a game spent idling alone. Warm-up doesn't count: games drop almost nothing then.</summary>
        public void AddIdleTime(uint appId, TimeSpan time)
        {
            Count count;
            if (counts.TryGetValue(appId, out count)) count.Minutes += time.TotalMinutes;
        }

        /// <summary>
        /// Takes in a game's current drops left and writes a line if cards have dropped.
        /// Timed is true only while this game is being idled and watched. The name may be null for a known game.
        /// </summary>
        public void Update(uint appId, string name, int left, bool timed, DateTimeOffset now)
        {
            Count count;
            if (!counts.TryGetValue(appId, out count))
            {
                if (left > 0) counts[appId] = new Count { Name = name, Left = left };
                return;
            }
            count.Name = name ?? count.Name;
            if (left < count.Left)
            {
                // Written first: if that fails, the count stays and the drop is noticed again next time.
                Append(new DropRecord
                {
                    Time = now, AppId = appId, Name = count.Name, Cards = count.Left - left, Left = left,
                    Minutes = Math.Round(count.Minutes, 1), Timed = timed
                });
                count.Minutes = 0;
            }
            count.Left = left; // can also go up, when a free-to-play game earns new drops
            if (left == 0) counts.Remove(appId);
        }

        /// <summary>Stops following a game without recording anything, for example after a refund.</summary>
        public void Forget(uint appId) { counts.Remove(appId); }

        /// <summary>Forgets all counts, so another account's games can't look like drops. The history stays.</summary>
        public void ForgetAll()
        {
            counts.Clear();
            Save();
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(countsPath));
            File.WriteAllText(countsPath + ".tmp", JsonSerializer.Serialize(counts));
            File.Move(countsPath + ".tmp", countsPath, true);
        }

        private void Append(DropRecord record)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(historyPath));
            using (var file = new FileStream(historyPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
            {
                // A crash may have cut off the last line; don't add to it.
                bool cutOff = false;
                if (file.Length > 0)
                {
                    file.Seek(-1, SeekOrigin.End);
                    cutOff = file.ReadByte() != '\n';
                }
                file.Seek(0, SeekOrigin.End);
                byte[] line = JsonSerializer.SerializeToUtf8Bytes(record, Json);
                if (cutOff) file.WriteByte((byte)'\n');
                file.Write(line, 0, line.Length);
                file.WriteByte((byte)'\n');
            }
            records.Add(record);
        }
    }
}
