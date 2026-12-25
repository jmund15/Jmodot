namespace Jmodot.Implementation.Shared;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

/// <summary>
/// Compiles the game's C# on background threads while nothing is at stake, such as behind a menu. .NET otherwise compiles each method the first
/// time it runs, so the first cast, hit or death of a session compiles about a thousand of them inside one frame and
/// freezes it for 100 ms or more.
/// </summary>
public static class CodeWarmup
{
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Instance | BindingFlags.Static;

    private static int _started;
    private static volatile bool _stopped;
    private static volatile bool _done;
    private static Lazy<Type[]> _types = null!;
    private static readonly Stopwatch Watch = new();
    private static int _running;
    private static int _next = -1;
    private static int _compiled;

    /// <summary>True once <see cref="Start"/> has been called.</summary>
    public static bool IsStarted => Volatile.Read(ref _started) != 0;

    /// <summary>True once the pass has ended, whether it finished, failed or was stopped.</summary>
    public static bool IsDone => _done;

    /// <summary>
    /// Starts the one background pass of this process over the types <see cref="TypesIn"/> finds; later calls do nothing.
    /// </summary>
    public static void Start(string[] namespaces, string[] skipped)
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) { return; }

        _types = new Lazy<Type[]>(() => TypesIn(namespaces, skipped).ToArray());
        Watch.Start();

        // A quarter of the cores: the menu, the engine's own threads and scene loading run at the same time.
        _running = Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4);
        for (int i = _running; i > 0; i--)
        {
            new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = nameof(CodeWarmup) }.Start();
        }
    }

    /// <summary>Ends the pass early, so none of it runs while the engine shuts down.</summary>
    public static void Stop() => _stopped = true;

    /// <summary>
    /// Every type of this assembly whose namespace starts with one of <paramref name="namespaces"/> and with none of
    /// <paramref name="skipped"/>.
    /// </summary>
    internal static IEnumerable<Type> TypesIn(string[] namespaces, string[] skipped) =>
        typeof(CodeWarmup).Assembly.GetTypes().Where(type =>
            type.Namespace is { } name
            && namespaces.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))
            && !skipped.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)));

    /// <summary>Compiles the methods <paramref name="type"/> declares and returns how many. A generic one has no code until its
    /// type arguments are known, so it is left to its first call.</summary>
    internal static int Compile(Type type)
    {
        if (type.ContainsGenericParameters) { return 0; }

        int compiled = 0;
        foreach (var method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
        {
            if (method.IsAbstract || method.ContainsGenericParameters || IsRuntimeProvided(method)) { continue; }

            // PrepareMethod silently compiles nothing for a virtual method that has no address yet, so ask for one first.
            if (method.IsVirtual) { _ = method.MethodHandle.GetFunctionPointer(); }

            RuntimeHelpers.PrepareMethod(method.MethodHandle);
            compiled++;
        }

        return compiled;
    }

    // A delegate type's methods are supplied by the runtime, which refuses to compile them.
    private static bool IsRuntimeProvided(MethodBase method) =>
        (method.MethodImplementationFlags & MethodImplAttributes.CodeTypeMask) == MethodImplAttributes.Runtime;

    // An exception that leaves a thread ends the process, and a game that compiles late is better than none.
    private static void Run()
    {
        try
        {
            while (!_stopped && Interlocked.Increment(ref _next) is var index && index < _types.Value.Length)
            {
                Interlocked.Add(ref _compiled, Compile(_types.Value[index]));
            }
        }
        catch (Exception exception)
        {
            JmoLogger.Error(nameof(CodeWarmup), $"[Lifecycle] A code warm-up thread stopped after {_compiled} methods: {exception}");
        }

        if (Interlocked.Decrement(ref _running) > 0) { return; }

        _done = true;
        if (_stopped) { return; }

        JmoLogger.Info(nameof(CodeWarmup), $"[Lifecycle] Compiled {_compiled} methods ahead of use in {Watch.ElapsedMilliseconds} ms.");
    }
}
