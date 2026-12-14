// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.8 multiplayer: the server's clock is everyone's, so slow motion is the player's own speed vote there (Meitou's SetTimeScale, the same
// the speed buttons send): the server runs at the slowest speed any present player asks for, 0.1x at the lowest. Read and asked through the
// replica session by name (its type does not exist on the Meitou this mod is built against). Switching off asks for the speed from before
// instead of taking the vote back: in co-op the server keeps the last speed when nobody asks for one.
using System.Reflection;
using HarmonyLib;
using Meitou.Simulation.Session;

namespace PZA.SlowMotion.Meitou;

/// <summary>A replica session's clock: what it shows, what this player last asked for, and asking.</summary>
public sealed class ReplicaClock
{
    readonly object _session;
    readonly MethodInfo _ask, _own;
    readonly PropertyInfo _clock;

    ReplicaClock(object session, MethodInfo ask, MethodInfo own, PropertyInfo clock) => (_session, _ask, _own, _clock) = (session, ask, own, clock);

    static object? s_last;
    static ReplicaClock? s_clock;

    /// <summary>The clock of a session object; null when it lacks one of the three members. The last one is kept.</summary>
    public static ReplicaClock? Of(object? session)
    {
        if (session is null) return null;
        if (ReferenceEquals(session, s_last)) return s_clock;
        s_last = session;
        s_clock = null;
        try
        {
            var t = session.GetType();
            var ask = AccessTools.Method(t, "RequestSpeed", [typeof(double)]);
            var own = AccessTools.Method(t, "OwnVote", Type.EmptyTypes);
            var clock = AccessTools.Property(t, "Simulation");
            if (ask is not null && own is not null && clock is not null && typeof(SimulationClock).IsAssignableFrom(clock.PropertyType))
                s_clock = new ReplicaClock(session, ask, own, clock);
        }
        catch (Exception e) { Log.Exception("ReplicaClock", e); }
        if (s_clock is null) Log.Line($"multiplayer: no speed vote found on {session.GetType().Name}: slow motion stays off in this game");
        return s_clock;
    }

    public SimulationClock? Clock => _clock.GetValue(_session) as SimulationClock;

    /// <summary>What this player asks the server's clock for; null when nothing.</summary>
    public (bool Paused, double Speed)? Own
    {
        get
        {
            if (_own.Invoke(_session, null) is not { } v) return null;
            var t = v.GetType();
            return t.GetProperty("Paused")?.GetValue(v) is bool p && t.GetProperty("Speed")?.GetValue(v) is double s ? (p, s) : null;
        }
    }

    /// <summary>Asks for <paramref name="speed"/>. Never sent when the vote already is that: Meitou's button rule would take the vote back.</summary>
    public bool Ask(double speed)
    {
        if (Own is { Paused: false } v && v.Speed == speed) return false;
        _ask.Invoke(_session, [speed]);
        return true;
    }

    /// <summary>Takes the vote back, by Meitou's button rule: the speed already asked for, asked again.</summary>
    public void TakeBack(double speed)
    {
        if (Own is { Paused: false } v && v.Speed == speed) _ask.Invoke(_session, [speed]);
    }
}
