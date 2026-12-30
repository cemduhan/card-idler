using System;
using System.Collections.Generic;
using System.Linq;

namespace CardIdler.Core
{
    public enum QueueState { Stopped, Running, Paused }

    /// <summary>
    /// Decides which games should be idling: one at a time to collect cards or, in warm-up,
    /// a group at once to build up hours. Has no UI, network or process code.
    /// </summary>
    public sealed class IdleQueue
    {
        private readonly List<CardGame> games = new List<CardGame>();
        private readonly HashSet<uint> skipped = new HashSet<uint>();
        private readonly HashSet<uint> excluded = new HashSet<uint>();
        private readonly HashSet<uint> allowed = new HashSet<uint>();
        private readonly HashSet<uint> passedOver = new HashSet<uint>();
        private readonly List<uint> postponed = new List<uint>(); // oldest first
        private List<CardGame> active = new List<CardGame>();
        private List<uint> ownOrder = new List<uint>(); // only kept while the list is sorted another way
        private GameOrder sort;
        private bool holdRefundable;
        private bool warmUp;
        private double warmUpHours;
        private int warmUpGames;

        /// <summary>Steam normally refuses refunds at this much playtime.</summary>
        public const double RefundLimitHours = 2;

        /// <summary>The price of one of a game's cards, 0 when unknown. Call Configure after prices change.</summary>
        public Func<uint, double> PriceOf { get; set; } = _ => 0;

        public QueueState State { get; private set; }
        public bool IsWarmingUp { get; private set; }

        /// <summary>The games to idle now, or to resume when paused.</summary>
        public IList<CardGame> Active { get { return active.AsReadOnly(); } }

        /// <summary>The one game being idled for cards; null during warm-up.</summary>
        public CardGame Current { get { return IsWarmingUp ? null : active.FirstOrDefault(); } }

        public IList<CardGame> Games { get { return games.AsReadOnly(); } }

        /// <summary>The user's own order, also while the list is sorted another way.</summary>
        public List<uint> OwnOrder
        {
            get { return sort == GameOrder.Own ? games.Select(g => g.AppId).ToList() : ownOrder.ToList(); }
        }

        public bool HasWork { get { return games.Any(CanIdle); } }

        /// <summary>Cards left in the games that will get a turn.</summary>
        public int CardsToCollect { get { return games.Where(g => !IsExcluded(g) && !IsHeld(g)).Sum(g => g.DropsRemaining); } }

        /// <summary>Hours until every game in the current group is warmed up.</summary>
        public double WarmUpHoursLeft
        {
            get { return IsWarmingUp ? active.Max(g => Math.Max(0, warmUpHours - g.HoursPlayed)) : 0; }
        }

        public bool IsActive(CardGame game) { return active.Contains(game); }
        public bool IsSkipped(CardGame game) { return skipped.Contains(game.AppId); }
        public bool IsExcluded(CardGame game) { return excluded.Contains(game.AppId); }
        public bool IsAllowed(CardGame game) { return allowed.Contains(game.AppId); }

        /// <summary>True for a game left out because it might still be refundable.</summary>
        public bool IsHeld(CardGame game)
        {
            return holdRefundable && game.HoursPlayed < RefundLimitHours && !allowed.Contains(game.AppId);
        }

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
            allowed.Clear();
            allowed.UnionWith(preferences.Allowed);
            passedOver.Clear();
            active.Clear();
            IsWarmingUp = false;
            State = QueueState.Stopped;
            sort = GameOrder.Own; // the games are in that order now; Configure sorts them if needed
            Configure(preferences);
        }

        /// <summary>
        /// Takes in a fresh list without interrupting: the order, state and active games stay,
        /// unless an active game has no drops left. Clears skips.
        /// </summary>
        public void Update(IEnumerable<CardGame> newGames, Preferences preferences)
        {
            List<CardGame> old = games.ToList();
            List<uint> activeIds = active.Select(g => g.AppId).ToList();
            QueueState state = State;
            bool warming = IsWarmingUp;
            var ordered = new Preferences
            {
                Order = OwnOrder.Concat(preferences.Order).Distinct().ToList(),
                Excluded = preferences.Excluded,
                Allowed = preferences.Allowed
            };
            Load(newGames, ordered);

            foreach (CardGame game in games)
            {
                CardGame before = old.FirstOrDefault(g => g.AppId == game.AppId);
                if (before == null) continue;
                // Steam's page can lag behind the time counted here.
                game.HoursPlayed = Math.Max(game.HoursPlayed, before.HoursPlayed);
                if (game.DropsRemaining >= before.DropsRemaining) game.HoursWithoutDrop = before.HoursWithoutDrop;
            }

            Configure(preferences);
            if (state == QueueState.Stopped) return;
            active = activeIds.Select(id => games.FirstOrDefault(g => g.AppId == id)).Where(g => g != null).ToList();
            IsWarmingUp = warming;
            State = state;
            Choose();
        }

        public void Clear()
        {
            postponed.Clear();
            Load(Enumerable.Empty<CardGame>(), new Preferences());
        }

        /// <summary>Applies changed settings and sorting, choosing games again if started.</summary>
        public void Configure(Preferences preferences)
        {
            bool warmUpChanged = warmUp != preferences.WarmUp || warmUpHours != preferences.WarmUpHours ||
                                 warmUpGames != preferences.WarmUpGames;
            holdRefundable = preferences.HoldRefundable;
            warmUp = preferences.WarmUp;
            warmUpHours = preferences.WarmUpHours;
            warmUpGames = preferences.WarmUpGames;
            if (sort != preferences.Sort)
            {
                ownOrder = OwnOrder;
                sort = preferences.Sort;
                if (sort == GameOrder.Own) SortBy(g => 0);
            }
            SortAutomatically();
            if (State == QueueState.Stopped) return;
            if (warmUpChanged) active.Clear();
            Choose();
        }

        /// <summary>Starts, or resumes the paused games.</summary>
        public void Start()
        {
            if (active.Count == 0) Choose();
            if (active.Count > 0) State = QueueState.Running;
        }

        public void Pause()
        {
            if (State == QueueState.Running) State = QueueState.Paused;
        }

        /// <summary>Skips an active game until the list is reloaded. Stays paused if paused.</summary>
        public void Skip(CardGame game)
        {
            if (!active.Contains(game)) return;
            skipped.Add(game.AppId);
            Choose();
        }

        /// <summary>Excludes or re-includes a game. Excluding an active game replaces it.</summary>
        public void SetExcluded(CardGame game, bool exclude)
        {
            if (exclude)
            {
                excluded.Add(game.AppId);
                allowed.Remove(game.AppId);
            }
            else excluded.Remove(game.AppId);
            if (exclude && active.Contains(game)) Choose();
        }

        /// <summary>Lets a held game be idled although it might still be refundable.</summary>
        public void Allow(CardGame game) { allowed.Add(game.AppId); }

        public bool CanSwitchTo(CardGame game)
        {
            return game.DropsRemaining > 0 && !IsExcluded(game) && !IsHeld(game) && (IsWarmingUp || !active.Contains(game));
        }

        /// <summary>
        /// Idles this game alone, right away, also when stopped or paused. The order stays, so the
        /// game it replaces gets its turn again later.
        /// </summary>
        public void SwitchTo(CardGame game)
        {
            if (!CanSwitchTo(game)) return;
            skipped.Remove(game.AppId);
            passedOver.Remove(game.AppId);
            active = new List<CardGame> { game };
            IsWarmingUp = false;
            State = QueueState.Running;
        }

        /// <summary>Puts games first in line in their current order, without interrupting active games.</summary>
        public void MoveToTop(ICollection<CardGame> chosen)
        {
            List<CardGame> group = games.Where(chosen.Contains).ToList();
            games.RemoveAll(group.Contains);
            games.InsertRange(0, group);
        }

        /// <summary>Moves several games one place up (-1) or down (+1), keeping their order at the ends.</summary>
        public void Move(ICollection<CardGame> chosen, int offset)
        {
            List<CardGame> group = games.Where(chosen.Contains).ToList();
            if (offset > 0) group.Reverse();
            for (int i = 0; i < group.Count; i++)
            {
                // Games already packed against the end stay there, so the group can't reshuffle itself.
                int end = offset < 0 ? i : games.Count - 1 - i;
                if (games.IndexOf(group[i]) != end) Move(group[i], offset);
            }
        }

        /// <summary>Sorts again after a change that matters to an automatic order. Never interrupts active games.</summary>
        private void SortAutomatically()
        {
            if (sort == GameOrder.FewestDrops) SortBy(g => g.DropsRemaining);
            else if (sort == GameOrder.MostHours) SortBy(g => -g.HoursPlayed);
            else if (sort == GameOrder.MostValuable) SortBy(g => -PriceOf(g.AppId));
        }

        /// <summary>Sorts by a key, then by the user's own order.</summary>
        private void SortBy(Func<CardGame, double> key)
        {
            bool automatic = sort != GameOrder.Own;
            List<CardGame> sorted = games
                .OrderBy(g => automatic && g.DropsRemaining == 0)
                .ThenBy(g => automatic ? postponed.IndexOf(g.AppId) : 0) // -1, so first, when not postponed
                .ThenBy(key)
                .ThenBy(g => ownOrder.IndexOf(g.AppId)).ToList();
            games.Clear();
            games.AddRange(sorted);
        }

        /// <summary>Moves the single current game behind the others and picks the next one.</summary>
        public void Postpone()
        {
            CardGame game = Current;
            if (game == null) return;
            game.HoursWithoutDrop = 0;
            postponed.Remove(game.AppId);
            postponed.Add(game.AppId);
            if (sort == GameOrder.Own)
            {
                games.Remove(game);
                games.Add(game);
            }
            SortAutomatically();
            active.Clear();
            Choose();
        }

        /// <summary>
        /// Gives other games a turn when this one won't start. Unlike Postpone it works in warm-up
        /// and leaves the order alone. Once every game has been passed over, all get another try.
        /// </summary>
        public void PassOver(uint appId)
        {
            passedOver.Add(appId);
            Choose();
        }

        /// <summary>Lets passed-over games be chosen again, without interrupting active ones.</summary>
        public void ClearPassedOver() { passedOver.Clear(); }

        /// <summary>Moves a game up (-1) or down (+1). Never interrupts active games.</summary>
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
            if (drops.Value < game.DropsRemaining)
            {
                game.HoursWithoutDrop = 0;
                postponed.Remove(appId);
            }
            game.DropsRemaining = drops.Value;
            SortAutomatically();
            if (drops.Value == 0 && active.Contains(game)) Choose();
        }

        /// <summary>
        /// Adds time that the active games just spent idling. Returns true when that
        /// changed which games should be active.
        /// </summary>
        public bool AddPlaytime(TimeSpan elapsed)
        {
            if (State != QueueState.Running) return false;
            foreach (CardGame game in active) game.HoursPlayed += elapsed.TotalHours;
            if (Current != null) Current.HoursWithoutDrop += elapsed.TotalHours;
            if (!IsWarmingUp || active.All(IsCold)) return false;
            Choose();
            return true;
        }

        private bool IsCold(CardGame game) { return game.HoursPlayed < warmUpHours; }

        private bool CanIdle(CardGame game)
        {
            return game.DropsRemaining > 0 && !skipped.Contains(game.AppId) && !excluded.Contains(game.AppId) && !IsHeld(game);
        }

        private bool CanChoose(CardGame game) { return CanIdle(game) && !passedOver.Contains(game.AppId); }

        /// <summary>Keeps active games that still qualify and fills the free places.</summary>
        private void Choose()
        {
            List<CardGame> keep = active.Where(CanChoose).ToList();
            if (IsWarmingUp || keep.Count == 0)
            {
                List<CardGame> group = warmUp
                    ? keep.Concat(games).Where(g => CanChoose(g) && IsCold(g)).Distinct().Take(warmUpGames).ToList()
                    : new List<CardGame>();
                IsWarmingUp = group.Count > 0;
                active = IsWarmingUp ? group : games.Where(CanChoose).Take(1).ToList();
            }
            if (active.Count == 0 && passedOver.Count > 0)
            {
                passedOver.Clear();
                Choose();
                return;
            }
            if (active.Count == 0) State = QueueState.Stopped;
        }
    }
}
