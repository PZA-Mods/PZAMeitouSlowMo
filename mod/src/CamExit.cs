// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.7: the player's way out of a kill cam moment (ExitCore has the rules). While a moment runs: Esc (taken at PlayerInterface.UiKey, so the
// game menu does not open with it), a right click, a fresh walking-key press, or a controller (XInput, Windows only: a stick pushed past half,
// or B / Back / Start) gives the normal speed back at once. It also ends the shot PZA's Camera (Director's Kit 0.8.3+, CameraApi.PlayerExit,
// found by type name) has on screen. No hotkey of ours.
using System.Reflection;
using System.Runtime.InteropServices;
using Meitou.Game.Host.Input;

namespace PZA.SlowMotion.Meitou;

public static class CamExit
{
    static bool s_walking, s_noPad;
    static ExitCore.PadState s_pad;
    static MethodInfo? s_cameraExit;
    static bool s_looked;

    /// <summary>A text box has the keyboard (the offline check has no player interface).</summary>
    static bool Typing => Driver.Player is { } p && Access.UiEditing(p);

    /// <summary>The player leaves the moment; false when there is none.</summary>
    public static bool Leave(string why)
    {
        if (!KillCam.Running) return false;
        KillCam.PlayerExit(why);
        EndCameraShot(why);
        return true;
    }

    static void EndCameraShot(string why)
    {
        try
        {
            if (!s_looked)
            {
                s_looked = true;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetType("PZA.Camera.Meitou.CameraApi") is { } api)
                    {
                        s_cameraExit = api.GetMethod("PlayerExit", BindingFlags.Public | BindingFlags.Static, [typeof(string)]);
                        break;
                    }
            }
            s_cameraExit?.Invoke(null, [why]);
        }
        catch (Exception e) { Log.Exception("CameraApi.PlayerExit", e); }
    }

    public static bool OnUiKey(Key key, bool ctrl) => key == Key.Escape && !ctrl && KillCam.Running && !Typing && Leave("Esc");

    public static void OnResolve(TickInput input, ActionState? actions)
    {
        bool walking = actions is not null && (actions.Held(InputAction.MoveForward) || actions.Held(InputAction.MoveBack)
            || actions.Held(InputAction.MoveLeft) || actions.Held(InputAction.MoveRight));
        bool fresh = ExitCore.Walk(ref s_walking, walking);
        if (!KillCam.Running || Typing) return;
        if (input.WasPressed(MouseButton.Right)) Leave("right click");
        else if (input.WasPressed(Key.Escape)) Leave("Esc");
        // 0.6.0: not a walking key: a fight is fought with them (a kill cam moment is a couple of seconds)
    }

    // ---- the controller (XInput, Windows only) ----
    [StructLayout(LayoutKind.Sequential)]
    struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    static extern uint XInputGetState(uint index, out XState state);

    /// <summary>Every control tick.</summary>
    public static void Pad()
    {
        if (s_noPad) return;
        if (!KillCam.Running) { ExitCore.Pad(ref s_pad, false, 0, false); return; }
        if (!OperatingSystem.IsWindows()) { s_noPad = true; return; }
        try
        {
            ushort buttons = 0;
            bool pushed = false;
            for (uint i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out var s) != 0) continue;
                buttons |= s.Buttons;
                // 0.6.0: a stick is how a controller player walks: only B / Back / Start leave a moment

            }
            if (ExitCore.Pad(ref s_pad, true, buttons, pushed) is { } why) Leave(why);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            s_noPad = true;
            Log.Line("kill cam exit: no XInput here (" + e.GetType().Name + "); Esc, a right click and the walking keys still work");
        }
    }
}
