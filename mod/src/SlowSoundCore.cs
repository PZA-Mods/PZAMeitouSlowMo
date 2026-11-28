// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.0 slow-motion sound (the user, 2026-11-21: "go ahead"): the pure rules, shared by SlowSound.cs and the fuzz harness.
// Meitou's sound ignores the game speed, so slow motion had full-speed swords and footsteps. While the game runs slower than 1x because of
// slow motion, the kill cam or another mod's hold, every game sound (not music, not the interface) is pitched down and muffled:
//   Target   the effect for a game speed: pitch -600 cents per halving of the speed, capped at -700 (a little over half an octave; a true
//            0.25x tape slowdown would be two octaves down and turn everything to mud), and a low-pass of 15 Wwise points per halving,
//            capped at 30 (0.5.1: 10 per halving, capped at 20, a 5 kHz cutoff instead of 2.5 kHz: near sounds lost much more loudness than
//            far ones, which distance had muffled already; the user heard the volume change from moment to moment). Paused (0), 1x and
//            faster: no effect.
//   Smooth   the effect eases toward its target with a 0.15 s time constant of real time, so turning slow motion on or off is no jump.
namespace PZA.SlowMotion.Meitou;

public static class SlowSoundCore
{
    public const double MaxDropCents = 700, CentsPerHalving = 600, MaxLowPass = 20, LowPassPerHalving = 10, EaseSeconds = 0.15;

    /// <summary>The effect's target for a game speed while one of ours slows the game (<paramref name="ours"/>): (cents, low-pass).
    /// Cents are 0 or negative, the low-pass 0 .. <see cref="MaxLowPass"/> (Wwise points).</summary>
    public static (double Cents, double LowPass) Target(double speed, bool ours)
    {
        if (!ours || !double.IsFinite(speed) || speed <= 0 || speed >= 1) return (0, 0);
        double halvings = Math.Log2(1 / Math.Max(speed, 0.01));
        return (-Math.Min(MaxDropCents, halvings * CentsPerHalving), Math.Min(MaxLowPass, halvings * LowPassPerHalving));
    }

    /// <summary>One easing step of <paramref name="dt"/> real seconds from <paramref name="now"/> toward <paramref name="target"/>; never overshoots.</summary>
    public static double Smooth(double now, double target, double dt)
    {
        if (!double.IsFinite(target)) return double.IsFinite(now) ? now : 0;   // a broken target never reaches the audio thread
        if (!double.IsFinite(now)) return target;
        if (!double.IsFinite(dt) || dt <= 0) return now;
        double k = 1 - Math.Exp(-Math.Min(dt, 10) / EaseSeconds);
        double v = now * (1 - k) + target * k;   // a blend, not now + (target - now) * k: no overflow at the extremes (fuzz, 2026-11-21)
        return Math.Abs(v - target) < 2 ? target : v;   // within 2 cents (inaudible) / 2 low-pass points: arrived, about 0.9 s after a full drop
    }

    /// <summary>0.5.4 (review, 2026-11-22): the effect is published by the control tick, which only runs while a world exists. Quitting to
    /// the title screen during a slow moment left it frozen pitched down and muffled. The audio thread applies it only while it is fresh:
    /// published within <see cref="StaleSeconds"/> of real time.</summary>
    public const double StaleSeconds = 0.25;

    public static bool Fresh(long nowTicks, long publishedTicks, long frequency) =>
        publishedTicks > 0 && frequency > 0 && nowTicks >= publishedTicks && nowTicks - publishedTicks <= (long)(StaleSeconds * frequency);

    /// <summary>The playback-rate factor for a pitch in cents (1 = unchanged, below 1 = slower and lower).</summary>
    public static double RateFactor(double cents) => double.IsFinite(cents) ? Math.Pow(2, Math.Clamp(cents, -MaxDropCents, 0) / 1200) : 1;

    /// <summary>Meitou's own mapping of a Wwise low-pass value to a one-pole coefficient (WwisePlayer.SoundInstance.LowPassCoefficient: halves
    /// the cutoff every 10 points from 20 kHz); 1 = no filter.</summary>
    public static float LowPassCoefficient(double value, int outputRate)
    {
        if (!double.IsFinite(value) || value <= 0.5 || outputRate <= 0) return 1;
        double cutoff = 20000 * Math.Pow(2, -Math.Clamp(value, 0, 100) / 10);
        return (float)(1 - Math.Exp(-2 * Math.PI * cutoff / outputRate));
    }

    /// <summary>The sound's coefficient with ours added: the stronger of the two one-pole filters (a smaller coefficient filters more).</summary>
    public static float Combine(float soundCoefficient, float ours) =>
        float.IsFinite(soundCoefficient) && soundCoefficient > 0 ? Math.Min(soundCoefficient, Math.Clamp(ours, 0, 1)) : Math.Clamp(ours, 0, 1);
}
