// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.0 slow-motion sound (setting "Slow-motion sound"; off by default since 0.5.3): while slow motion, the kill cam or another mod's hold runs the game
// below 1x, game sounds are pitched down and muffled (SlowSoundCore). Meitou has no public way to change how its sounds play, so this is a
// Harmony postfix on its internal per-sound block step, WwisePlayer.SoundInstance.Prepare(float), which has just set the sound's playback
// rate (_rate) and one-pole low-pass coefficient (_lowPassCoefficient); the postfix scales the first and strengthens the second. Same
// members in Meitou 0.20.1, 0.21.0 and 0.22.1. Music (IsMusic) and the interface object (AudioSystem.GuiObject 110) are left alone.
// 0.5.1 (the user, 2026-11-21: "doesn't always trigger"): the biome ambience, wind and rain play on AudioSystem.MusicObject 100 too
// (AmbienceDirector), and 0.5.0 skipped that whole object; a slow moment with no new sword or footstep sound then sounded unchanged. Now
// only IsMusic decides music, so the ambience slows with everything else. A missing member keeps the feature off with a line naming it; a throw on the audio thread switches it off for the session.
//   HostTick (control tick, host thread): eases the effect toward the target for the clock's speed and publishes it.
//   PreparePostfix (audio thread): reads the published effect; does nothing while it is zero.
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Meitou.Game.Host;
using Meitou.Simulation.Session;

namespace PZA.SlowMotion.Meitou;

public static class SlowSound
{
    const ulong GuiObject = 110;   // 0.5.1: MusicObject (100) is no longer skipped: it also carries the ambience, wind and rain

    static AccessTools.FieldRef<object, double>? s_rate;
    static AccessTools.FieldRef<object, float>? s_lowPass;
    static AccessTools.FieldRef<object, ulong>? s_gameObject;
    static Func<object, bool>? s_isMusic;
    /// <summary>0.5.4: IsMusic read through its auto-property's backing field (no reflection call and no boxed bool per sound per block on
    /// the audio thread, review 2026-11-22); the getter call stays as the fallback.</summary>
    static AccessTools.FieldRef<object, bool>? s_isMusicField;
    /// <summary>0.5.4: when the control tick last published the effect (Stopwatch ticks); the audio thread ignores an older one.</summary>
    static long s_published;
    static FieldInfo? s_player, s_outputRate;
    static int s_outputRateValue;

    static volatile bool s_live, s_faulted;
    // the published effect: the rate factor (1 = none) and our low-pass coefficient (1 = none), written by the host, read by the audio thread
    static double s_factor = 1;
    static float s_coefficient = 1;
    static double s_cents, s_lowPassPoints;
    static long s_last;
    static bool s_active;
    static long s_touched;

    /// <summary>The feature's members were all found and its patch is in (for the offline check).</summary>
    public static bool Live => s_live;

    /// <summary>Finds the members and patches Prepare. Returns the log line; never throws.</summary>
    public static string Install(Harmony harmony)
    {
        try
        {
            var game = typeof(WorldSession).Assembly;
            var player = game.GetType("Meitou.Game.Audio.WwisePlayer");
            var sound = player?.GetNestedType("SoundInstance", BindingFlags.NonPublic | BindingFlags.Public);
            var instance = player?.GetNestedType("Instance", BindingFlags.NonPublic | BindingFlags.Public);
            var prepare = sound is null ? null : AccessTools.Method(sound, "Prepare", [typeof(float)]);
            var missing = new List<string>();
            if (sound is null) missing.Add("type WwisePlayer.SoundInstance");
            if (prepare is null || prepare.ReturnType != typeof(float)) missing.Add("method SoundInstance.Prepare(float)");
            if (sound is not null)
            {
                if (AccessTools.Field(sound, "_rate")?.FieldType == typeof(double)) s_rate = AccessTools.FieldRefAccess<double>(sound, "_rate"); else missing.Add("field SoundInstance._rate");
                if (AccessTools.Field(sound, "_lowPassCoefficient")?.FieldType == typeof(float)) s_lowPass = AccessTools.FieldRefAccess<float>(sound, "_lowPassCoefficient"); else missing.Add("field SoundInstance._lowPassCoefficient");
                var isMusic = AccessTools.PropertyGetter(sound, "IsMusic");
                if (isMusic?.ReturnType == typeof(bool)) s_isMusic = o => (bool)isMusic.Invoke(o, null)!; else missing.Add("property SoundInstance.IsMusic");
                if (AccessTools.Field(sound, "<IsMusic>k__BackingField")?.FieldType == typeof(bool))
                    s_isMusicField = AccessTools.FieldRefAccess<bool>(sound, "<IsMusic>k__BackingField");
                s_player = AccessTools.Field(sound, "_player");
                s_outputRate = player is null ? null : AccessTools.Field(player, "_outputRate");
                if (s_player is null || s_outputRate is null || s_outputRate.FieldType != typeof(int)) missing.Add("fields SoundInstance._player / WwisePlayer._outputRate");
            }
            var go = instance is null ? null : AccessTools.Field(instance, "GameObject");
            if (go?.FieldType == typeof(ulong)) s_gameObject = AccessTools.FieldRefAccess<ulong>(instance!, "GameObject"); else missing.Add("field Instance.GameObject");
            if (missing.Count > 0) return "slow-motion sound unavailable: the game lacks " + string.Join("; ", missing);
            harmony.Patch(prepare, postfix: new HarmonyMethod(AccessTools.Method(typeof(SlowSound), nameof(PreparePostfix))));
            s_live = true;
            return "patched WwisePlayer.SoundInstance.Prepare postfix (slow-motion sound: game sounds pitched down and muffled below 1x; music and interface left alone)";
        }
        catch (Exception e)
        {
            s_live = false;
            return "slow-motion sound unavailable: patching failed (" + e.GetType().Name + ": " + e.Message + ")";
        }
    }

    /// <summary>The control tick (host thread): eases the effect toward the target for the clock's speed while one of ours runs it.</summary>
    public static void HostTick(SimulationClock clock)
    {
        if (!s_live) return;
        long now = Stopwatch.GetTimestamp();
        double dt = s_last == 0 ? 0 : (now - s_last) / (double)Stopwatch.Frequency;
        s_last = now;
        bool ours = Driver.Settings.SlowSound && !clock.IsPaused && (Driver.On || Driver.HoldRuns);
        var (cents, lp) = SlowSoundCore.Target(clock.Speed, ours);
        s_cents = SlowSoundCore.Smooth(s_cents, cents, dt);
        s_lowPassPoints = SlowSoundCore.Smooth(s_lowPassPoints, lp, dt);
        Volatile.Write(ref s_factor, SlowSoundCore.RateFactor(s_cents));
        Volatile.Write(ref s_published, now);
        int rate = Volatile.Read(ref s_outputRateValue);
        s_coefficient = SlowSoundCore.LowPassCoefficient(s_lowPassPoints, rate > 0 ? rate : 48000);
        bool active = s_cents < -0.5;
        if (active != s_active)
        {
            s_active = active;
            Counters.Add(active ? "sound.on" : "sound.off");
            Log.Line(active ? $"slow-motion sound ON (game speed {clock.Speed:0.##}: target {cents:0} cents, low-pass {lp:0})" : "slow-motion sound OFF");
        }
    }

    /// <summary>0.5.4: the effect the audio thread would apply at <paramref name="nowTicks"/> (none once stale), for the offline check.</summary>
    public static double AppliedFactor(long nowTicks) =>
        SlowSoundCore.Fresh(nowTicks, Volatile.Read(ref s_published), Stopwatch.Frequency) ? Volatile.Read(ref s_factor) : 1;

    /// <summary>IsMusic is read through its backing field on this Meitou (for the offline check).</summary>
    public static bool FastMusicCheck => s_isMusicField is not null;

    /// <summary>The effect being applied now, for the offline check: (rate factor, low-pass coefficient).</summary>
    public static (double Factor, float Coefficient) Current => (Volatile.Read(ref s_factor), s_coefficient);

    /// <summary>Audio thread, once per sound per block, after Meitou set the sound's rate and low-pass.</summary>
    static void PreparePostfix(object __instance)
    {
        double factor = Volatile.Read(ref s_factor);
        if (factor >= 1 || s_faulted) return;
        if (!SlowSoundCore.Fresh(Stopwatch.GetTimestamp(), Volatile.Read(ref s_published), Stopwatch.Frequency)) return;   // 0.5.4: the title screen
        try
        {
            if (s_isMusicField is not null ? s_isMusicField(__instance) : s_isMusic!(__instance)) return;
            ulong go = s_gameObject!(__instance);
            if (go == GuiObject) return;
            if (Volatile.Read(ref s_outputRateValue) == 0 && s_player!.GetValue(__instance) is { } p)
                Volatile.Write(ref s_outputRateValue, (int)s_outputRate!.GetValue(p)!);
            s_rate!(__instance) *= factor;
            ref float lp = ref s_lowPass!(__instance);
            lp = SlowSoundCore.Combine(lp, s_coefficient);
            if (Interlocked.Increment(ref s_touched) == 1) Log.Line($"slow-motion sound: first game sound slowed (rate x{factor:0.###})");
        }
        catch (Exception e)
        {
            s_faulted = true;   // the audio thread must never see a second throw
            Log.Exception("slow-motion sound (off for this session)", e);
        }
    }
}
