// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.3.0: the hold door for other mods (contract version 1, rules in Driver.cs). 0.4.3: version 2 adds SetOn (PZA's WASD & Controller
// Support's D-pad); version 1 members are unchanged. Neither mod references the other; a caller finds
// this type by name and calls it through reflection:
//   var api = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("PZA.SlowMotion.Meitou.SlowMoApi")).FirstOrDefault(t => t is not null);
// Call on the host thread (an input resolve or a control tick); a hold takes effect at the next control tick.
namespace PZA.SlowMotion.Meitou;

public static class SlowMoApi
{
    /// <summary>Bumped when a member changes meaning; a caller checks it is at least the version it was written for.</summary>
    public const int Version = 2;

    /// <summary>Asks for time to run at <paramref name="speed"/> (clamped 0.05 - 1) while <paramref name="holder"/> holds. True = accepted (from
    /// the next control tick). Again for the same holder: only its speed changes. False while the mod is off (the game lacks what it needs).</summary>
    public static bool Hold(string holder, double speed) => Driver.Hold(holder, speed);

    /// <summary>0.5.7 (an addition): the player left a kill cam shot another mod drew (PZA's Camera): the kill cam moment ends too, and no new
    /// one starts for a few seconds. Nothing when the mod is off.</summary>
    public static void EndKillCam() => KillCam.PlayerExit("another mod's exit");

    /// <summary>Ends that hold; an unknown holder changes nothing.</summary>
    public static void Release(string holder) => Driver.Release(holder);

    /// <summary>Any hold is active.</summary>
    public static bool Held => Driver.Held;

    /// <summary>The player's own slow motion is on (Shift+L / the window).</summary>
    public static bool On => Driver.On;

    /// <summary>The player's slow speed (the setting).</summary>
    public static double SlowSpeed => Driver.SpeedH / 100.0;

    /// <summary>Version 2: switches the player's own slow motion on or off exactly as Shift+L / the tiny button do (the pop-up, the window,
    /// the speed it returns to), from the next control tick. Asking for the state it is already in changes nothing. True = accepted; false
    /// while the mod is off. Read <see cref="On"/> after the next control tick for the result.</summary>
    public static bool SetOn(bool on) => Driver.SetOn(on, "another mod (SlowMoApi.SetOn)");
}
