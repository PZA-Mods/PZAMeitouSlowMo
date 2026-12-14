// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.7 (the user, 2026-12-13: "there's no way to like 'get out' of the killcam moment... should be a way to exit out of it"): the pure rules of
// the player's way out of a kill cam moment (the same readings as PZA's Camera's ExitCore): a controller stick or B / Back / Start only when new
// since the last look of the same moment, a walking key only as it goes down.
namespace PZA.SlowMotion.Meitou;

public static class ExitCore
{
    /// <summary>Real seconds no new kill cam moment starts after the player left one.</summary>
    public const double MuteSeconds = 5;
    /// <summary>A stick pushed past this share of its travel counts as input.</summary>
    public const float StickPush = 0.5f;
    public const ushort PadStart = 0x0010, PadBack = 0x0020, PadB = 0x2000;

    public static bool Pushed(short x, short y)
    {
        float fx = x / 32767f, fy = y / 32767f;
        return fx * fx + fy * fy > StickPush * StickPush;
    }

    /// <summary>What was held at the last look at the controllers, and whether there was one in this run.</summary>
    public struct PadState
    {
        public bool Looking, Pushed;
        public ushort Buttons;
    }

    /// <summary>One look at the controllers while <paramref name="active"/>: the reason to leave, or null. The first look of a run only notes
    /// what is already held, so a stick or a button held when the camera took the view never leaves it.</summary>
    public static string? Pad(ref PadState s, bool active, ushort buttons, bool pushed)
    {
        if (!active) { s = default; return null; }
        bool first = !s.Looking;
        ushort fresh = (ushort)(buttons & ~s.Buttons);
        bool push = pushed && !s.Pushed;
        (s.Looking, s.Buttons, s.Pushed) = (true, buttons, pushed);
        if (first) return null;
        if ((fresh & (PadB | PadBack | PadStart)) != 0) return "controller button";
        return push ? "controller stick" : null;
    }

    /// <summary>A walking key pressed anew (<paramref name="was"/>: whether one was held last tick; updated every tick, shot or not).</summary>
    public static bool Walk(ref bool was, bool walking)
    {
        bool fresh = walking && !was;
        was = walking;
        return fresh;
    }
}
