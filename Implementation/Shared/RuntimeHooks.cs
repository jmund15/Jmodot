namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.ExceptionServices;
using Core.Shared;
using Godot;

/// <summary>
/// What a launched game needs from the .NET runtime, each with a switch: a log line for every exception the engine would
/// swallow, methods compiled before their first use (<see cref="StartWarmup"/>), and a clean exit. Put one in an
/// autoload scene, ahead of the nodes whose startup it should hear.
/// </summary>
[GlobalClass]
public partial class RuntimeHooks : Node, ISceneSingleton<RuntimeHooks>
{
    private const string LibraryNamespace = "Jmodot";

    private static readonly SceneSingletonSlot<RuntimeHooks> Slot = new();
    // Per thread: it only has to stop a thread from hearing itself.
    [ThreadStatic] private static bool _isLoggingException;

    /// <summary>The namespaces of the game's own code, by prefix. The library's are always included.</summary>
    [Export] public string[] GameNamespaces { get; set; } = [];

    /// <summary>Namespaces under those that warm-up leaves alone, by prefix, such as the game's tests.</summary>
    [Export] public string[] WarmupSkipNamespaces { get; set; } = [];

    /// <summary>Write every exception from the game's code to the log, also one the engine swallows.</summary>
    [Export] public bool LogExceptions { get; set; } = true;

    /// <summary>Compile the game's code in the background when the game asks, so that no first use freezes a frame.</summary>
    [Export] public bool WarmUpCode { get; set; } = true;

    /// <summary>Run every pending finalizer before the engine frees its objects at exit, which can otherwise crash it.</summary>
    [Export] public bool QuiesceOnExit { get; set; } = true;

    public static RuntimeHooks? Instance => Slot.Instance;

    public static string AbsenceRemedy => "Add a RuntimeHooks node to the autoload scene.";

    /// <summary>True while a warm-up that was started has not ended, so that a caller may wait for it.</summary>
    public bool IsWarmupPending => WarmUpCode && CodeWarmup.IsStarted && !CodeWarmup.IsDone;

    // A slot left blank in the Inspector would match every namespace.
    private IEnumerable<string> Namespaces => GameNamespaces.Prepend(LibraryNamespace).Where(name => !string.IsNullOrEmpty(name));

    public override void _EnterTree()
    {
        if (!Slot.Claim(this)) { return; }

        // Here and not in _Ready: the whole scene enters the tree before its first node is ready.
        if (LogExceptions)
        {
            this.BindStaticWhileInTree<EventHandler<FirstChanceExceptionEventArgs>>(OnFirstChanceException,
                static h => AppDomain.CurrentDomain.FirstChanceException += h,
                static h => AppDomain.CurrentDomain.FirstChanceException -= h);
        }
    }

    public override void _ExitTree() => Slot.Release(this);

    public override void _Ready()
    {
        if (Instance != this) { return; }

        // The root leaves the tree only when the engine shuts down, before it deletes any node. This node has left the
        // tree by then, so the connection must not end with its own exit.
        if (QuiesceOnExit)
        {
            GetTree().Root.Connect(Node.SignalName.TreeExiting, new Callable(this, MethodName.OnEngineShutdown));
        }
    }

    /// <summary>
    /// Starts compiling the game's code in the background, once per process. Call it from the first screen the player
    /// sees. It does nothing while <see cref="WarmUpCode"/> is off.
    /// </summary>
    public void StartWarmup()
    {
        if (!WarmUpCode) { return; }

        CodeWarmup.Start(Namespaces.ToArray(), WarmupSkipNamespaces.Where(name => !string.IsNullOrEmpty(name)).ToArray());
    }

    // The test framework reports its own exceptions.
    internal bool IsGameCode(string stackTrace) =>
        !IsTestFramework(stackTrace) && Namespaces.Any(name => stackTrace.Contains(name, StringComparison.Ordinal));

    private static bool IsTestFramework(string text) => text.Contains("gdUnit4", StringComparison.OrdinalIgnoreCase);

    // The engine's C# bridge sends an unhandled exception to the editor's debugger panel only, so it is caught here,
    // where it is thrown, to reach the log file too.
    private void OnFirstChanceException(object? sender, FirstChanceExceptionEventArgs args)
    {
        if (_isLoggingException) { return; }

        try
        {
            _isLoggingException = true;
            var exception = args.Exception;
            if (exception.StackTrace is not { } thrownAt || IsTestFramework(thrownAt)) { return; }

            if (IsGameCode(thrownAt))
            {
                JmoLogger.LogUnhandledException(exception);
            }
            else if (FindGameCaller(new StackTrace()) is { } caller)
            {
                JmoLogger.LogUnhandledException(exception, caller);
            }
        }
        finally
        {
            _isLoggingException = false;
        }
    }

    // A trace read this early holds only the frame that threw, so a .NET method that game code called names no game
    // code. The thread's own stack does: the nearest frame of the game or of the test framework answers.
    private string? FindGameCaller(StackTrace thread)
    {
        var namespaces = Namespaces.ToArray();
        foreach (var frame in thread.GetFrames())
        {
            var method = frame.GetMethod();
            if (method?.DeclaringType is not { FullName: { } type } || method.DeclaringType == typeof(RuntimeHooks))
            {
                continue;
            }
            if (IsTestFramework(type)) { return null; }
            if (namespaces.Any(name => type.StartsWith(name, StringComparison.Ordinal))) { return $"{type}.{method.Name}"; }
        }
        return null;
    }

    private void OnEngineShutdown()
    {
        CodeWarmup.Stop();
        long budget = ManagedShutdown.QuiesceFinalizers();
        string suspension = budget switch
        {
            < 0 => "collection was already suspended",
            0 => "the runtime refused every no-GC budget, so collection stays live",
            _ => $"collection suspended for {budget >> 20} MB",
        };
        JmoLogger.Info(nameof(RuntimeHooks), $"[Lifecycle] Finalizers drained at shutdown; {suspension}.");
    }

    #region Test Helpers
#if TOOLS
    internal static void SetInstanceForTesting(RuntimeHooks? hooks)
    {
        Slot.Reset();
        if (hooks != null) { Slot.Claim(hooks); }
    }
#endif
    #endregion
}
