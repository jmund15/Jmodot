namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Core.Shared;
using Godot;

/// <summary>
/// What a launched game needs from the .NET runtime, each with a switch: a log line for exceptions the engine would
/// swallow, methods compiled before their first use (<see cref="StartWarmup"/>), scripts that stay loaded, and a clean
/// exit. Put one in an autoload scene, ahead of the nodes whose startup it should hear.
/// </summary>
[GlobalClass]
public partial class RuntimeHooks : Node, ISceneSingleton<RuntimeHooks>
{
    private const string LibraryNamespace = "Jmodot";

    private static readonly SceneSingletonSlot<RuntimeHooks> Slot = new();
    // Per thread: it only has to stop a thread from hearing itself.
    [ThreadStatic] private static bool _isLoggingException;
    // What has been warned about, by exception type and caller. Per process, as the log file is.
    private static readonly ConcurrentDictionary<(Type, string), bool> Warned = new();

    /// <summary>The namespaces of the game's own code, by prefix. The library's are always included.</summary>
    [Export] public string[] GameNamespaces { get; set; } = [];

    /// <summary>Namespaces under those that warm-up leaves alone, by prefix, such as the game's tests.</summary>
    [Export] public string[] WarmupSkipNamespaces { get; set; } = [];

    /// <summary>
    /// Write the game's exceptions to the log as they are thrown, also ones the engine swallows: an error for a throw
    /// in the game's code, and one warning for each kind of throw .NET or another library makes under it. A line does
    /// not say whether anything caught the exception.
    /// </summary>
    [Export] public bool LogExceptions { get; set; } = true;

    /// <summary>Compile the game's code in the background when the game asks, so that no first use freezes a frame.</summary>
    [Export] public bool WarmUpCode { get; set; } = true;

    /// <summary>Run every pending finalizer before the engine frees its objects at exit, which can otherwise crash it.</summary>
    [Export] public bool QuiesceOnExit { get; set; } = true;

    /// <summary>
    /// Load the script of every C# resource class at startup and keep it. Otherwise a class's script goes with its last
    /// object, and the engine dies with <c>FATAL: Condition "script.is_null()" is true.</c> if code makes a new one at
    /// that moment (Godot #109711). In a release build it takes a little under a millisecond per class, once.
    /// </summary>
    [Export] public bool KeepResourceScripts { get; set; } = true;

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

        if (KeepResourceScripts) { KeepScripts(); }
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

    // A node's script is let go on the main thread, so only reference-counted classes are at risk.
    private static void KeepScripts()
    {
        foreach (var type in typeof(RuntimeHooks).Assembly.GetTypes())
        {
            if (type.IsAbstract || type.IsGenericType || !typeof(RefCounted).IsAssignableFrom(type)) { continue; }
            if (type.GetCustomAttribute<ScriptPathAttribute>(false) is { } script) { ResourcePins.Load(script.Path); }
        }
    }

    // The test framework reports its own exceptions.
    internal bool IsGameCode(string stackTrace) =>
        !IsTestFramework(stackTrace) && Namespaces.Any(name => stackTrace.Contains(name, StringComparison.Ordinal));

    private static bool IsTestFramework(string text) => text.Contains("gdUnit4", StringComparison.OrdinalIgnoreCase);

    // With the editor's debugger attached, the engine's C# bridge sends an exception nothing caught to the debugger
    // panel only, so throws are written from here to reach the log file too. Nothing here can know if one gets caught.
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
                JmoLogger.LogThrownException(exception, LogLevel.Error);
            }
            // Often a failure the caller expects and catches, such as a parse or a file in use.
            else if (FindGameCaller(new StackTrace()) is { } caller && Warned.TryAdd((exception.GetType(), caller), true))
            {
                JmoLogger.LogThrownException(exception, LogLevel.Warning, caller);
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
