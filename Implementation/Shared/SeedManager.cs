namespace Jmodot.Implementation.Shared;

using System;
using System.Globalization;
using Core.Shared;
using Godot;

/// <summary>
/// Game-wide master seed for deterministic, reproducible runs.
/// Derives per-system sub-seeds so each system's randomness is isolated.
/// The root seed comes from a <c>--seed=N</c> user argument, else MasterSeed, else a unique
/// auto-generated seed per session (<see cref="ResolveRootSeed"/>). Each run after the first
/// derives its own seed from that root (<see cref="BeginRun"/>).
/// </summary>
public partial class SeedManager : Node, ISceneSingleton<SeedManager>
{
    private static readonly SceneSingletonSlot<SeedManager> Slot = new();

    /// <summary>The seed for every random roll of a run; the same seed replays the same rolls. 0 picks a new one each launch.</summary>
    [Export] public int MasterSeed { get; set; } = 0;

    public static SeedManager? Instance => Slot.Instance;

    public static string AbsenceRemedy => "Add a SeedManager node to the autoload scene.";
    private int _activeSeed;
    private int _rootSeed;
    private int _runsBegun;

    /// <summary>
    /// The seed every run-scoped system derives from. It is the root seed until the second
    /// <see cref="BeginRun"/>, then the current run's own seed.
    /// </summary>
    public int ActiveSeed => _activeSeed;

    /// <summary>
    /// True once <see cref="ActiveSeed"/> has been assigned (in <see cref="_Ready"/>).
    /// Distinguishes "seed is set" from "seed is the int default 0" — consumers that
    /// derive from <see cref="ActiveSeed"/> must gate on this to catch a bind-order bug
    /// (reading the seed before this autoload's _Ready ran) rather than silently deriving
    /// from 0.
    /// </summary>
    public bool HasActiveSeed { get; private set; }

    public override void _Ready()
    {
        if (!Slot.Claim(this)) { return; }
        var (seed, source) = ResolveRootSeed(OS.GetCmdlineUserArgs(), MasterSeed, () => (int)GD.Randi());
        if (source == RootSeedSource.Random)
        {
            JmoLogger.Warning(this, $"[SeedManager] No {SeedUserArg}=N argument and MasterSeed=0 — auto-generated seed; replay it with {SeedUserArg}={seed} or set MasterSeed in the inspector.");
        }
        SetRootSeed(seed);
        JmoLogger.Info(this, $"[SeedManager] SeedManager initialized. Active seed: {_activeSeed} (source: {source.ToString().ToLowerInvariant()})");
    }

    /// <summary>
    /// Moves <see cref="ActiveSeed"/> to the next run's seed. Call once per run, before anything
    /// belonging to that run reads the seed. The same root seed yields the same sequence of run seeds.
    /// </summary>
    public void BeginRun()
    {
        _activeSeed = DeriveRunSeed(_rootSeed, _runsBegun);
        _runsBegun++;
        JmoLogger.Info(this, $"[SeedManager] Run {_runsBegun} seed: {_activeSeed} (root {_rootSeed}). {SeedUserArg}={_activeSeed} builds these floors on a first run.");
    }

    /// <summary>
    /// Takes back the last <see cref="BeginRun"/>, for a run that was never played (its scene failed to load),
    /// so the next run gets the same seed. No effect before the first <see cref="BeginRun"/>.
    /// </summary>
    public void ReturnRun()
    {
        if (_runsBegun == 0) { return; }
        _runsBegun--;
        _activeSeed = _runsBegun == 0 ? _rootSeed : DeriveRunSeed(_rootSeed, _runsBegun - 1);
    }

    /// <summary>
    /// Seed of the run at <paramref name="runIndex"/> (0-based). The first run takes
    /// <paramref name="rootSeed"/> itself, so passing any run's seed as the root replays it first.
    /// </summary>
    public static int DeriveRunSeed(int rootSeed, int runIndex)
        => runIndex == 0 ? rootSeed : DeriveChild(rootSeed, SeedKinds.Run, runIndex);

    private void SetRootSeed(int seed)
    {
        _rootSeed = seed;
        _activeSeed = seed;
        _runsBegun = 0;
        HasActiveSeed = true;
    }

    public const string SeedUserArg = "--seed";

    public enum RootSeedSource { Cmdline, Inspector, Random }

    /// <summary>
    /// Picks the run's root seed: a nonzero integer <c>--seed=N</c> user argument, then a nonzero
    /// <paramref name="masterSeed"/>, then <paramref name="rollRandom"/>. A non-integer or zero
    /// <c>--seed</c> logs a Warning naming the argument and falls through. Pure apart from that
    /// Warning; <paramref name="rollRandom"/> is invoked only when both earlier sources are absent.
    /// </summary>
    public static (int Seed, RootSeedSource Source) ResolveRootSeed(string[] userArgs, int masterSeed, Func<int> rollRandom)
    {
        ArgumentNullException.ThrowIfNull(rollRandom);

        if (UserArgs.TryGetValue(userArgs, SeedUserArg, out var raw))
        {
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                JmoLogger.Warning(nameof(SeedManager), $"[SeedManager] Ignoring {SeedUserArg}={raw}: not an integer. Falling back to MasterSeed or a random seed.");
            }
            else if (parsed == 0)
            {
                JmoLogger.Warning(nameof(SeedManager), $"[SeedManager] Ignoring {SeedUserArg}={raw}: 0 means unseeded. Falling back to MasterSeed or a random seed.");
            }
            else
            {
                return (parsed, RootSeedSource.Cmdline);
            }
        }

        if (masterSeed != 0) { return (masterSeed, RootSeedSource.Inspector); }

        return (rollRandom(), RootSeedSource.Random);
    }

    public override void _EnterTree()
    {
        if (IsNodeReady()) { Slot.Claim(this); }
    }

    public override void _ExitTree() => Slot.Release(this);

    /// <summary>
    /// Derive a system-specific seed from a master seed.
    /// Pure function — testable in Logic Domain without Node lifecycle.
    /// Uses a stable FNV-1a-style mix; MUST NOT use <c>HashCode.Combine</c>,
    /// which is process-randomized and breaks cross-session reproducibility.
    /// </summary>
    public static int DeriveSystemSeed(int masterSeed, string systemName)
    {
        unchecked
        {
            int hash = (int)2166136261;
            hash = (hash * 16777619) ^ masterSeed;
            foreach (char c in systemName) { hash = (hash * 16777619) ^ c; }
            return hash;
        }
    }

    /// <summary>
    /// Hierarchical lineage derivation: folds <paramref name="path"/> segments
    /// sequentially through <see cref="DeriveSystemSeed"/>. Order-sensitive.
    /// <para>
    /// Empty path returns <paramref name="parent"/> unchanged (identity).
    /// Null or empty segments throw <see cref="ArgumentException"/> to prevent
    /// silent seed-collision between paths that differ only by empty segments.
    /// </para>
    /// </summary>
    public static int DeriveChild(int parent, params string[] path)
    {
        if (path == null) { throw new ArgumentNullException(nameof(path)); }
        int hash = parent;
        foreach (var segment in path)
        {
            if (string.IsNullOrEmpty(segment))
            {
                throw new ArgumentException(
                    "DeriveChild path segments must be non-null and non-empty.",
                    nameof(path));
            }
            hash = DeriveSystemSeed(hash, segment);
        }
        return hash;
    }

    /// <summary>
    /// The derived child seed for <paramref name="kind"/> as a millionth in [0, 1_000_000): a single value
    /// folded straight from the seed, with no <c>JmoRng</c> construction.
    /// </summary>
    internal static uint DeriveMillionth(int parentSeed, string kind)
    {
        return (uint)DeriveChild(parentSeed, kind) % 1_000_000u;
    }

    /// <summary>
    /// A deterministic per-entity value in [0, 1) for <paramref name="kind"/>, folded from
    /// <paramref name="parentSeed"/>. One seed and kind give one value; the use of it (a phase, a delay) is the caller's.
    /// </summary>
    public static float DeriveUnit(int parentSeed, string kind)
    {
        return DeriveMillionth(parentSeed, kind) / 1_000_000f;
    }

    /// <summary>
    /// Hit-path lineage derivation: folds <paramref name="label"/> as a string segment,
    /// then folds <paramref name="index"/> directly as an int (no stringification).
    /// This is the int-segment index domain — deliberately distinct from
    /// <see cref="SeedSequence"/>'s stringified-counter path; the two do NOT compose.
    /// Use for hot-path keys (e.g. per-hit derivation) where the index is a raw int.
    /// </summary>
    public static int DeriveChild(int parentSeed, string label, int index)
    {
        unchecked
        {
            int hash = DeriveSystemSeed(parentSeed, label);
            hash = (hash * 16777619) ^ index;
            return hash;
        }
    }

    /// <summary>
    /// Two-int-segment hit-path derivation: folds <paramref name="label"/> as a string
    /// segment, then <paramref name="index1"/> and <paramref name="index2"/> directly as
    /// ints in order. Order-sensitive — (a,b) and (b,a) derive distinct seeds. Same
    /// int-segment index domain as <see cref="DeriveChild(int, string, int)"/>.
    /// </summary>
    public static int DeriveChild(int parentSeed, string label, int index1, int index2)
    {
        unchecked
        {
            int hash = DeriveSystemSeed(parentSeed, label);
            hash = (hash * 16777619) ^ index1;
            hash = (hash * 16777619) ^ index2;
            return hash;
        }
    }

    #region Test Helpers
#if TOOLS
    internal void SetActiveSeedForTesting(int value) => SetRootSeed(value);

    internal static void SetInstanceForTesting(SeedManager? instance)
    {
        Slot.Reset();
        if (instance != null) { Slot.Claim(instance); }
    }
#endif
    #endregion
}
