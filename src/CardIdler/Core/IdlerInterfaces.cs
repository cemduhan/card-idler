using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CardIdler.Core;

/// <summary>What the Steam client on this PC reports about itself.</summary>
public interface ISteam
{
    /// <summary>The Steam client's process id, or null when it isn't running.</summary>
    int? ProcessId { get; }

    /// <summary>The account signed in to the Steam client, or null.</summary>
    ulong? ActiveSteamId { get; }

    /// <summary>Apps Steam says are running, including the ones idled here.</summary>
    List<(uint AppId, string Name)> GetRunningGames();
}

/// <summary>Steam's website. Trouble is thrown as an InvalidOperationException with a readable message.</summary>
public interface ICardSite
{
    /// <summary>The account signed in to Steam's website, or null when signed out.</summary>
    Task<ulong?> GetSignedInSteamIdAsync();

    Task<List<CardGame>> GetGamesAsync(IProgress<string> progress);

    /// <summary>A game's drops left, or null when its page doesn't say.</summary>
    Task<int?> GetDropsRemainingAsync(uint appId);

    /// <summary>Deletes the sign-in and everything else the website left on this PC.</summary>
    Task SignOutAsync();
}

/// <summary>Starts and stops idle processes, one per game.</summary>
public interface IIdleRunner : IDisposable
{
    bool AllAlive { get; }

    /// <summary>True for games idled here, including ones Steam may still be closing.</summary>
    bool IsOurs(uint appId);

    /// <summary>
    /// Idles exactly these games, leaving ones already running alone. Returns the games that were
    /// refused although others are running. Otherwise a failure is taken to be Steam's: everything
    /// stops and a readable message is thrown.
    /// </summary>
    Task<List<uint>> SetGamesAsync(IReadOnlyCollection<uint> appIds, IProgress<int> progress);

    void StopAll();
}

/// <summary>Steam's website says the session has ended.</summary>
public sealed class SignedOutException() : InvalidOperationException("Steam's website signed you out. Press Sign in again.");

/// <summary>A game's idle process didn't start. Refused means Steam answered with an error, rather than not at all.</summary>
public sealed class GameStartException(uint appId, string message, bool refused) : InvalidOperationException(message)
{
    public uint AppId => appId;
    public bool Refused => refused;
}

/// <summary>Something worth a notification.</summary>
public sealed record Notice(string Title, string Text, bool Warning = false, bool OnlyWhenHidden = false);
