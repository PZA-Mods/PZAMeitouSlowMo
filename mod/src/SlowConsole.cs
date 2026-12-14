// PZA's SlowMo for Meitou. Author: PZA. Licence: GPLv3 or later.
// The console command `slowmo` (help | status), the PZA multiplayer shape (handoff multiplayer-howto section 9): anyone may run both; status
// shows the server's clock votes in a multiplayer game. No admin commands: slow motion keeps nothing on a server or in the save.
// ModContext.AddConsoleCommand is Meitou 0.25.0+ and this mod is built against 0.20.1, so the command is added by reflection.
using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace PZA.SlowMotion.Meitou;

public static class SlowConsole
{
    public const string Key = "slowmo";
    public const string Usage = "slowmo [help | status]";
    public static string Version = "?";

    /// <summary>Adds the command; returns the line for the log. Never throws.</summary>
    public static string Register(object context)
    {
        try
        {
            var add = context.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "AddConsoleCommand" && m.GetParameters().Length == 4);
            if (add is null) return "console: this Meitou has no mod console commands (0.25.0+): no 'slowmo' command";
            add.Invoke(context, [Key, Usage, "PZA's SlowMo: help, status with the clock votes (anyone; no admin commands).", MakeRunner(add.GetParameters()[3].ParameterType)]);
            return "console: command 'slowmo' added (slowmo help)";
        }
        catch (Exception e)
        {
            var x = e is TargetInvocationException { InnerException: { } i } ? i : e;
            return $"console: the command 'slowmo' could not be added ({x.GetType().Name}: {x.Message})";
        }
    }

    /// <summary>The console's Func&lt;ConsoleCommandContext, string&gt; for <paramref name="funcType"/>: its Arguments and Snapshot read by name.</summary>
    public static Delegate MakeRunner(Type funcType)
    {
        var context = funcType.GetGenericArguments()[0];
        var arguments = context.GetProperty("Arguments") ?? throw new MissingMemberException(context.Name, "Arguments");
        var snapshot = context.GetProperty("Snapshot");
        var p = Expression.Parameter(context, "c");
        var run = typeof(SlowConsole).GetMethod(nameof(Run), [typeof(IReadOnlyList<string>), typeof(object)])!;
        Expression snap = snapshot is null ? Expression.Constant(null) : Expression.Convert(Expression.Property(p, snapshot), typeof(object));
        return Expression.Lambda(funcType, Expression.Call(run, Expression.Property(p, arguments), snap), p).Compile();
    }

    /// <summary>The answer to the words after <c>slowmo</c>: <c>status</c> (also with none), <c>help</c>, else the help.</summary>
    public static string Run(IReadOnlyList<string> args, object? snapshot)
    {
        string sub = args.Count == 0 ? "status" : args[0].ToLowerInvariant();
        return sub == "status" ? Status(snapshot) : Strings.T("meitou.con.help");
    }

    static string Status(object? snapshot)
    {
        string state = Strings.T(Driver.On ? "meitou.con.on" : "meitou.con.off");
        string text = Strings.TF("meitou.con.status", Version, state, Strings.Speed(Driver.SpeedH), Strings.T(Driver.Joined ? "meitou.con.on" : "meitou.con.off"));
        if (!Driver.Joined) return text;
        var votes = Votes(snapshot);
        return text + "\n" + (votes.Count == 0 ? Strings.T("meitou.con.novotes") : Strings.TF("meitou.con.votes", string.Join(", ", votes)));
    }

    /// <summary>The snapshot's Clock.Votes (0.27.1+): "seat 2: 0.30x", "seat 1: paused". Empty when there are none or they cannot be read.</summary>
    public static List<string> Votes(object? snapshot)
    {
        var list = new List<string>();
        try
        {
            if (Value(Value(snapshot, "Clock"), "Votes") is not IEnumerable votes) return list;
            foreach (var v in votes)
                if (Value(v, "Seat") is int seat && Value(v, "Speed") is double speed)
                    list.Add(string.Create(CultureInfo.InvariantCulture, $"#{seat}: {speed:0.00}x{(Value(v, "Paused") is true ? " ||" : "")}"));
        }
        catch (Exception e) { Log.Exception("slowmo status", e); }
        return list;
    }

    static object? Value(object? o, string name) => o?.GetType().GetProperty(name)?.GetValue(o);
}
