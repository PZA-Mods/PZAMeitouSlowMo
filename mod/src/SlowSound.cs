// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.6.0: slow-motion sound via Meitou 0.33+'s public ModContext.SetAudioModulation(AudioModulation) API (zero Harmony/reflection on WwisePlayer).
// World and ambience sounds are pitched down and low-pass filtered below 1x; music and UI stay untouched and compose automatically with other mods.
using System.Diagnostics;
using Meitou.Modding;
using Meitou.Simulation.Session;

namespace PZA.SlowMotion.Meitou;

public static class SlowSound
{
    static ModContext? s_ctx;
    static volatile bool s_live;

    static double s_factor = 1;
    static float s_coefficient = 1;
    static double s_cents, s_lowPassPoints;
    static long s_last, s_published;
    static bool s_active, s_pushed;

    /// <summary>Slow-motion sound is armed through Meitou's public SetAudioModulation API.</summary>
    public static bool Live => s_live;

    /// <summary>True: music exclusion is handled natively by Meitou's AudioModulation(AffectMusic: false).</summary>
    public static bool FastMusicCheck => true;

    /// <summary>Current eased effect (rate factor, low-pass coefficient), for offline checks.</summary>
    public static (double Factor, float Coefficient) Current => (Volatile.Read(ref s_factor), s_coefficient);

    /// <summary>The effect that would apply at <paramref name="nowTicks"/> (1 once stale), for offline checks.</summary>
    public static double AppliedFactor(long nowTicks) =>
        SlowSoundCore.Fresh(nowTicks, Volatile.Read(ref s_published), Stopwatch.Frequency) ? Volatile.Read(ref s_factor) : 1;

    /// <summary>Binds to Meitou's public SetAudioModulation API (context may be null in offline unit checks).</summary>
    public static string Install(ModContext? context)
    {
        s_ctx = context;
        s_live = true;
        return "slow-motion sound: bound public ModContext.SetAudioModulation (world + ambience pitched/filtered below 1x; music and UI left alone)";
    }

    /// <summary>Control tick (host thread): eases the effect toward the target for the clock's speed and pushes to Meitou.</summary>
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

        double factor = SlowSoundCore.RateFactor(s_cents);
        float coeff = SlowSoundCore.LowPassCoefficient(s_lowPassPoints, 48000);
        Volatile.Write(ref s_factor, factor);
        Volatile.Write(ref s_published, now);
        s_coefficient = coeff;

        bool active = s_cents < -0.5;
        if (active)
        {
            s_ctx?.SetAudioModulation(new AudioModulation(
                Rate: Math.Clamp((float)factor, AudioModulation.MinRate, AudioModulation.MaxRate),
                LowPass: Math.Clamp(coeff, AudioModulation.MinLowPass, 1f),
                Gain: 1f,
                AffectMusic: false,
                AffectUi: false));
            s_pushed = true;
        }
        else if (s_pushed)
        {
            s_ctx?.ClearAudioModulation();
            s_pushed = false;
        }

        if (active != s_active)
        {
            s_active = active;
            Counters.Add(active ? "sound.on" : "sound.off");
            Log.Line(active
                ? $"slow-motion sound ON (game speed {clock.Speed:0.##}: target {cents:0} cents, low-pass {lp:0})"
                : "slow-motion sound OFF");
        }
    }
}
