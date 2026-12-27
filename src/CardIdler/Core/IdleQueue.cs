using System.Collections.Generic;
using System.Linq;

namespace CardIdler.Core
{
    public enum QueueState { Stopped, Running, Paused }

    /// <summary>Decides which game should be idling. Has no UI, network or process code.</summary>
    public sealed class IdleQueue
    {
        private readonly List<CardGame> games = new List<CardGame>();
        private readonly HashSet<uint> skipped = new HashSet<uint>();
        private readonly HashSet<uint> excluded = new HashSet<uint>();

        public QueueState State { get; private set; }
        public CardGame Current { get; private set; }
        public IList<CardGame> Games { get { return games.AsReadOnly(); } }
        public bool HasWork { get { return games.Any(CanIdle); } }

        public bool IsSkipped(CardGame game) { return skipped.Contains(game.AppId); }
        public bool IsExcluded(CardGame game) { return excluded.Contains(game.AppId); }

        /// <summary>
        /// Replaces the list, clears skips and stops. Games in the saved order come first;
        /// new ones follow in the order Steam lists them.
        /// </summary>
        public void Load(IEnumerable<CardGame> newGames, Preferences preferences)
        {
            games.Clear();
            games.AddRange(newGames.Where(g => g.DropsRemaining > 0).OrderBy(g =>
            {
                int index = preferences.Order.IndexOf(g.AppId);
                return index < 0 ? int.MaxValue : index;
            }));
            skipped.Clear();
            excluded.Clear();
            excluded.UnionWith(preferences.Excluded);
            Current = null;
            State = QueueState.Stopped;
        }

        public void Clear() { Load(Enumerable.Empty<CardGame>(), new Preferences()); }

        /// <summary>Starts, or resumes the paused game.</summary>
        public void Start()
        {
            if (Current == null) MoveNext();
            else State = QueueState.Running;
        }

        public void Pause()
        {
            if (State == QueueState.Running) State = QueueState.Paused;
        }

        /// <summary>Skips the current game until the list is reloaded. Stays paused if paused.</summary>
        public void Skip()
        {
            if (Current == null) return;
            skipped.Add(Current.AppId);
            MoveNextKeepingPause();
        }

        /// <summary>Excludes or re-includes a game. Excluding the current game moves on.</summary>
        public void SetExcluded(CardGame game, bool exclude)
        {
            if (exclude) excluded.Add(game.AppId);
            else excluded.Remove(game.AppId);
            if (exclude && game == Current) MoveNextKeepingPause();
        }

        /// <summary>Moves a game up (-1) or down (+1). Never interrupts the current game.</summary>
        public void Move(CardGame game, int offset)
        {
            int from = games.IndexOf(game);
            int to = from + offset;
            if (from < 0 || to < 0 || to >= games.Count) return;
            games.RemoveAt(from);
            games.Insert(to, game);
        }

        /// <summary>Records a drop count. Null means unknown and changes nothing.</summary>
        public void UpdateDrops(uint appId, int? drops)
        {
            CardGame game = games.FirstOrDefault(g => g.AppId == appId);
            if (game == null || drops == null) return;
            game.DropsRemaining = drops.Value;
            if (game == Current && drops.Value == 0) MoveNextKeepingPause();
        }

        private bool CanIdle(CardGame game)
        {
            return game.DropsRemaining > 0 && !skipped.Contains(game.AppId) && !excluded.Contains(game.AppId);
        }

        private void MoveNextKeepingPause()
        {
            bool wasPaused = State == QueueState.Paused;
            MoveNext();
            if (wasPaused && Current != null) State = QueueState.Paused;
        }

        private void MoveNext()
        {
            Current = games.FirstOrDefault(CanIdle);
            State = Current == null ? QueueState.Stopped : QueueState.Running;
        }
    }
}
