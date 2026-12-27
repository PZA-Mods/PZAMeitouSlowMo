// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.4.0 kill cam (setting, off by default): when a SELECTED character kills, knocks out or severs a limb, time drops to the kill-cam speed for
// a moment of real time, through the same hold door other PZA mods use (SlowMoApi; holder "pza.slowmotion.killcam"), so every hold rule
// stands: a pause stays a pause, the player's speed buttons win, slow motion already slower than the kill cam is left alone.
//   HitResolved   Meitou's public ICombatHitObserver (tick thread, serial, read only): judges the hit (KillCamCore.Judge) when its attacker
//                 is selected and takes the hold. Every hit also notes its victim's severed limbs (the "before" of the next hit on it).
//   HostTick      the control tick (host thread): copies the selection for the tick thread, and releases the hold when the moment is over.
using System.Diagnostics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Session;

namespace PZA.SlowMotion.Meitou;

public sealed class KillCam : ICombatHitObserver
{
    public const string Holder = "pza.slowmotion.killcam";

    /// <summary>The selection, copied on the host thread each control tick (empty while the kill cam is off).</summary>
    static volatile CharacterId[] s_selected = [];
    /// <summary>0.6.0: the window the moments merge into (under <see cref="s_lock"/>), the speed written now, and whether the hold is taken.</summary>
    static readonly object s_lock = new();
    static KillCamCore.Window s_win;
    static double s_cur = 1, s_lastTick = double.NaN;
    static bool s_holding;
    /// <summary>0.5.7: no new moment before this (real seconds): the player just left one.</summary>
    static double s_mutedUntil = double.NegativeInfinity;
    /// <summary>Real seconds (the offline check sets its own) and the seconds the speed takes in and out (0 = at once, the check's old cases).</summary>
    public static Func<double> Now = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    public static double EaseSeconds = KillCamCore.EaseSeconds;
    /// <summary>Victim key -> severed arms / legs after the last hit on it (tick thread only). Capped: cleared when it grows past the cap.</summary>
    static readonly Dictionary<long, int> s_severed = new();
    const int SeveredCap = 4096;
    static World? s_world;
    /// <summary>0.5.2: victim key -> the tick it was last seen down after a hit (tick thread only; cleared with s_severed).</summary>
    static readonly Dictionary<long, long> s_downAt = new();
    const double TicksPerSecond = 30;
    /// <summary>0.4.2: each selected character's dodge count at the last look (tick thread only), and the world's combat system.</summary>
    static readonly Dictionary<long, int> s_dodges = new();
    static World? s_combatWorld;
    static CombatSystem? s_combat;
    static bool s_noCombatLogged;

    public void HitResolved(World world, in CombatHit hit)
    {
        if (!ReferenceEquals(world, s_world)) { s_world = world; s_severed.Clear(); s_downAt.Clear(); }
        var victim = Cold(world, hit.Victim);
        if (victim?.Medical is not { } m || m.Parts.Count <= 0) return;
        int n = Math.Min(m.Parts.Count, 16), sevNow = 0;
        for (int i = 0; i < n; i++)
            if (m.Parts[i].Limb is LimbState.Stump or LimbState.Crushed) sevNow++;
        long key = Key(hit.Victim);
        int sevBefore = s_severed.TryGetValue(key, out int b) ? b : -1;
        if (s_severed.Count >= SeveredCap && sevBefore < 0) { s_severed.Clear(); Counters.Add("killcam.severed_cap"); }
        s_severed[key] = sevNow;
        bool downNow = m.Unconscious || m.Dead;
        long seenDown = s_downAt.TryGetValue(key, out long d) ? d : -1;
        if (downNow) { if (s_downAt.Count >= SeveredCap && seenDown < 0) s_downAt.Clear(); s_downAt[key] = world.Tick; }
        else s_downAt.Remove(key);
        bool wasDown = KillCamCore.WasDown(hit.VictimWasIncapacitated, seenDown, world.Tick, TicksPerSecond);

        var st = Driver.Settings;
        if (!st.KillCam) return;
        bool byUs = IsSelected(hit.Attacker), onUs = IsSelected(hit.Victim);
        if (!KillCamCore.Counts(byUs, onUs, hit.Attacker == hit.Victim, st.KillCamOwn)) return;
        bool partSevered = hit.Part >= 0 && hit.Part < n && m.Parts[hit.Part].Limb is LimbState.Stump or LimbState.Crushed;
        var s = Driver.Settings;
        if (wasDown && !hit.VictimWasIncapacitated && downNow && !m.Dead && s.KillCamKnockouts) Counters.Add("killcam.repeat_ko_skipped");   // 0.5.2: logged by the counters line
        var kind = KillCamCore.Judge(hit.VictimWasAlive, wasDown, m.Dead, downNow, sevBefore, sevNow, partSevered,
            s.KillCamKills, s.KillCamKnockouts, s.KillCamLimbs);
        if (kind == KillCamCore.Kind.None) return;
        Trigger(kind, Cold(world, hit.Attacker)?.Name ?? "?", victim.Name ?? "?", sevBefore < 0, own: !byUs);
    }

    /// <summary>0.4.2 dodges: once per tick, after combat's own slow world (anchor End), each selected character's running count of dodges
    /// made (CombatSystem.StateOf, public); a rise is a dodge. Read only.</summary>
    public void SlowWorld(World world)
    {
        if (!Driver.Settings.KillCam || !Driver.Settings.KillCamDodges) { if (s_dodges.Count > 0) s_dodges.Clear(); return; }
        if (!ReferenceEquals(world, s_combatWorld)) { s_combatWorld = world; s_combat = world.Systems.OfType<CombatSystem>().FirstOrDefault(); s_dodges.Clear(); }
        if (s_combat is null) { if (!s_noCombatLogged) { s_noCombatLogged = true; Log.Line("kill cam dodges: this world has no combat system"); } return; }
        var sel = s_selected;
        foreach (var id in sel)
        {
            int now = s_combat.StateOf(id).Dodges;
            long key = Key(id);
            int before = s_dodges.TryGetValue(key, out int b) ? b : -1;
            s_dodges[key] = now;
            if (KillCamCore.Dodged(before, now))
                Trigger(KillCamCore.Kind.Dodge, Cold(world, id)?.Name ?? "?", "-");
        }
        if (s_dodges.Count > 64) s_dodges.Clear();   // the selection changed a lot: start again (a first look makes no moment)
    }

    /// <summary>Takes the moment into the window (starts one, or makes the running one last longer), or leaves it out (cooldown, a dodge in a
    /// window). The speed follows at the next control tick (HostTick). Public for the offline check.</summary>
    public static void Trigger(KillCamCore.Kind kind, string attacker, string victim, bool noBaseline = false, bool own = false)
    {
        double now = Now();
        string what = kind switch { KillCamCore.Kind.Kill => "kill", KillCamCore.Kind.Knockout => "knockout", KillCamCore.Kind.Dodge => "dodge", _ => "limb" };
        KillCamCore.Take take;
        string why;
        double length = Math.Clamp(double.IsFinite(Driver.Settings.KillCamSeconds) ? Driver.Settings.KillCamSeconds : 1, KillCamCore.MinSeconds, KillCamCore.MaxSeconds);
        lock (s_lock)
        {
            if (now < s_mutedUntil) { Counters.Add("killcam.player_left"); return; }
            take = KillCamCore.Moment(ref s_win, now, kind, length, Driver.Settings.KillCamCooldown, out why);
        }
        switch (take)
        {
            case KillCamCore.Take.Ignored:
                Counters.Add("killcam.skipped." + why.Replace(' ', '_'));
                return;
            case KillCamCore.Take.Extended:
                Counters.Add("killcam.merged");
                return;
        }
        Counters.Add("killcam." + what + (own ? ".own" : "") + (noBaseline && kind == KillCamCore.Kind.Limb ? ".no_baseline" : ""));
        double speed = KillCamCore.SpeedH(Driver.Settings.KillCamSpeed) / 100.0;
        Log.Line($"kill cam: {(kind == KillCamCore.Kind.Dodge ? attacker + " dodged" : attacker + " -> " + victim + ": " + what + (own ? " (our own character)" : ""))}; {speed:0.00}x for {length:0.##} s, more blows make it last longer (up to {KillCamCore.MaxWindowSeconds:0} s), then {Math.Clamp(Driver.Settings.KillCamCooldown, 0, 30):0.#} s before the next");
    }

    /// <summary>The control tick (host thread): the selection for the tick thread, and the speed: eased in toward the kill-cam speed while the
    /// window runs, eased back to 1x when it is over, then the hold is given back. <paramref name="clock"/>: where the speed starts from.</summary>
    public static void HostTick(object? player, SimulationClock? clock = null)
    {
        if (!Driver.Settings.KillCam)
        {
            if (s_selected.Length > 0) s_selected = [];
        }
        else if (player is not null && Access.HasSelection)
        {
            try { s_selected = [.. Access.SelectedIds(player)]; }
            catch (Exception e) { Access.DropSelection(); Log.Exception("kill cam selection (kill cam stays off)", e); s_selected = []; }
        }
        double now = Now();
        double dt = double.IsNaN(s_lastTick) ? 0 : Math.Clamp(now - s_lastTick, 0, 0.25);
        s_lastTick = now;
        lock (s_lock)
        {
            if (!s_win.Active) return;
            double slow = KillCamCore.SpeedH(Driver.Settings.KillCamSpeed) / 100.0;
            if (!s_holding)
            {   // the window just began: start from where the clock runs (never above 1x: a hold only slows)
                s_cur = clock is { Speed: > 0 } c ? Math.Clamp(c.Speed, 0.05, 1) : 1;
                dt = 0;
                // the window counts from here, not from the blow: a frame that took long between them must not eat it (headless run, 2026-12-15:
                // the hold began at 1.00 and ended with the speed barely below it)
                double late = now - s_win.Start;
                if (late > 0) { s_win.Start = now; s_win.End += late; }
            }
            bool over = now >= s_win.End;
            s_cur = KillCamCore.Slew(s_cur, over ? 1 : slow, slow, EaseSeconds, dt);
            if (over && s_cur >= 0.999)
            {
                KillCamCore.Finish(ref s_win, now);
                Driver.Release(Holder);
                if (s_holding) Counters.Add("killcam.end");
                s_holding = false;
                return;
            }
            if (!s_holding) { s_holding = true; Counters.Add("killcam.start"); }
            Driver.Hold(Holder, s_cur);
        }
    }

    /// <summary>0.5.7: the player's way out (CamExit, or PZA's Camera through SlowMoApi.EndKillCam): the moment's hold is given back now and
    /// no new moment starts for a few seconds. False when no moment ran (the pause on new ones still starts: the camera's was just left).</summary>
    public static bool PlayerExit(string why)
    {
        double now = Now();
        lock (s_lock)
        {
            s_mutedUntil = now + ExitCore.MuteSeconds;
            if (!s_win.Active) return false;
            KillCamCore.Finish(ref s_win, now);
            s_holding = false;
        }
        Driver.Release(Holder);
        Counters.Add("killcam.exit");
        Log.Line($"kill cam: left by the player ({why})");
        return true;
    }

    /// <summary>0.5.4 (review, 2026-11-22): a new world (a load, a new game) starts with no kill-cam moment and no dodge counts; Driver.Step
    /// calls this when it sees the new world (it drops every hold there too).</summary>
    public static void NewWorld()
    {
        lock (s_lock)
        {
            s_win = default;
            s_mutedUntil = double.NegativeInfinity;
            s_holding = false;
        }
    }

    /// <summary>The moment is running (for the offline check).</summary>
    public static bool Running { get { lock (s_lock) return s_win.Active; } }

    static bool IsSelected(CharacterId id)
    {
        if (id.IsNone) return false;
        foreach (var s in s_selected) if (s == id) return true;
        return false;
    }

    /// <summary>Sets the selection directly (the offline check has no player interface).</summary>
    public static void SetSelectionForCheck(params CharacterId[] ids) => s_selected = ids;

    static long Key(CharacterId id) => ((long)id.Slot << 32) | (uint)id.Generation;

    static CharacterCold? Cold(World world, CharacterId id) =>
        !id.IsNone && world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot) : null;
}
