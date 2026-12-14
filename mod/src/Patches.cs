// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// The Harmony patches. Each body is wrapped: a throw is logged (at most once a second) and never reaches the game. All four run on the host
// thread (frame, input resolve, control tick, key events), one after another, so the Driver's plain statics are safe.
using HarmonyLib;
using Meitou.Game.Host;
using Meitou.Game.Host.Input;

namespace PZA.SlowMotion.Meitou;

public static class Patches
{
    /// <summary>Applies all of them or none; returns one line per patch.</summary>
    public static List<string> Apply(Harmony h)
    {
        var lines = new List<string>();
        try
        {
            h.Patch(Access.Steer, prefix: Hook(nameof(SteerPrefix)));
            lines.Add("patched PlayerInterface.Steer prefix");
            // First: PZA's WASD Control clears the walking actions in its own Resolve postfix; this one only reads, so it goes before it
            h.Patch(Access.Resolve, postfix: new HarmonyMethod(AccessTools.Method(typeof(Patches), nameof(ResolvePostfix))) { priority = Priority.First });
            lines.Add("patched InputBindings.Resolve postfix");
            h.Patch(Access.SessionTick, postfix: Hook(nameof(TickPostfix)));
            lines.Add("patched WorldSession.Tick postfix");
            h.Patch(Access.HotkeyKey, prefix: Hook(nameof(HotkeyPrefix)));
            lines.Add("patched GameHotkeys.Key prefix (Shift+L no longer also rests the selection)");
        }
        catch
        {
            h.UnpatchAll(h.Id);
            throw;
        }
        // 0.5.7, optional: Esc leaves a kill cam moment (before any window or mod sees it)
        try
        {
            var uiKey = AccessTools.TypeByName("Meitou.Game.PlayerInterface") is { } pi ? AccessTools.Method(pi, "UiKey") : null;
            if (uiKey is not null && uiKey.ReturnType == typeof(bool))
            {
                h.Patch(uiKey, prefix: Hook(nameof(UiKeyPrefix)));
                lines.Add("kill cam exit: patched PlayerInterface.UiKey prefix (Esc leaves a moment)");
            }
            else lines.Add("kill cam exit: PlayerInterface.UiKey not found: a right click, the walking keys and a controller still leave a moment");
        }
        catch (Exception e) { lines.Add("kill cam exit: Esc not patched: " + e.GetType().Name + ": " + e.Message); }
        return lines;
    }

    static HarmonyMethod Hook(string name) => new(AccessTools.Method(typeof(Patches), name));

    static void SteerPrefix(object __instance)
    {
        try { Driver.Player = __instance; Driver.CheckJoined(); }
        catch (Exception e) { Log.Exception("Steer prefix", e); }
    }

    static void ResolvePostfix(TickInput input, ActionState __result)
    {
        try { Driver.OnResolve(input); CamExit.OnResolve(input, __result); }
        catch (Exception e) { Log.Exception("Resolve postfix", e); }
    }

    /// <summary>false = Esc left a kill cam moment: the game does nothing more with it.</summary>
    static bool UiKeyPrefix(Key key, bool ctrl, ref bool __result)
    {
        try
        {
            if (!CamExit.OnUiKey(key, ctrl)) return true;
            __result = true;
            return false;
        }
        catch (Exception e) { Log.Exception("UiKey prefix", e); return true; }
    }

    // object: on Meitou 0.27.1 nightlies Tick is ClientSession's (a WorldSession-typed __instance makes Harmony refuse the patch), and a joined
    // server's replica is no WorldSession: nothing to slow there.
    static void TickPostfix(object __instance)
    {
        try { if (__instance is WorldSession session) Driver.OnTick(session); }
        catch (Exception e) { Log.Exception("Tick postfix", e); }
    }

    /// <summary>false = skip the game's handler: only for our hotkey's letter with Shift held (Meitou's Rest is plain L).</summary>
    static bool HotkeyPrefix(Key key, bool shift)
    {
        try
        {
            if (!Driver.OwnsKey(key, shift))
            {
                if (Driver.Joined && shift && key == Driver.Letter) Counters.Add("mp.rest_passed");
                return true;
            }
            Counters.Add("rest.blocked_shift_l");
            return false;
        }
        catch (Exception e)
        {
            Log.Exception("GameHotkeys prefix", e);
            return true;
        }
    }
}
