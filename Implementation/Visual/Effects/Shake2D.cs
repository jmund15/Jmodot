namespace Jmodot.Implementation.Visual.Effects;

using System.Collections.Generic;
using Jmodot.Core.Shared.Attributes;
using Godot;
using Jmodot.Implementation.Shared;

/// <summary>
/// Shakes a 2D node, or a camera, when something calls <see cref="AddTrauma"/>. The shake is put on after every
/// node has processed and taken off before the next frame, so game logic never sees it.
/// </summary>
/// <remarks>
/// One <see cref="Shake2D"/> per target: two would take each other's offsets off in the wrong order.
/// </remarks>
[GlobalClass, Tool]
public partial class Shake2D : Node
{
    /// <summary>The node that shakes. A camera is shaken by its offset, anything else by its position.</summary>
    [Export, RequiredExport] public Node2D Target { get; set; } = null!;

    /// <summary>The most the target can move to each side, at full trauma, in pixels.</summary>
    [Export] public Vector2 MaxOffset { get; set; } = new(10f, 10f);

    /// <summary>
    /// How fast the shake goes back and forth: about how many times a second it swings. 1.5 is a loose sway, 10 a
    /// hard jitter.
    /// </summary>
    [Export(PropertyHint.Range, "0.1,30,0.1,or_greater,suffix:Hz")] public float ShakesPerSecond { get; set; } = 1.5f;

    /// <summary>
    /// The most the target can tilt each way, at full trauma. 0 does not tilt. A camera tilts only with its
    /// Ignore Rotation off.
    /// </summary>
    [Export(PropertyHint.Range, "0,45,0.5,or_greater,suffix:°")] public float MaxRollDegrees { get; set; }

    /// <summary>The shake's strength is trauma raised to this. Higher makes small hits barely show next to big ones.</summary>
    [Export(PropertyHint.Range, "1,4,0.1,or_greater")] public float Power { get; set; } = 2f;

    /// <summary>How much trauma fades each second. Full trauma is 1, so 1 ends it in a second.</summary>
    [Export(PropertyHint.Range, "0.1,10,0.1,or_greater")] public float DecayPerSecond { get; set; } = 1f;

    private readonly FastNoiseLite _noise = new()
    {
        NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin,
        Frequency = 0.025f,
        FractalOctaves = 4,
    };

    private float _trauma;
    private float _noiseTime;

    // The node shaken and its values before and after, held from one frame's end to the next one's start.
    private Node2D? _shaken;
    private Vector2 _restPlace, _shakenPlace;
    private float _restRoll, _shakenRoll;

    /// <summary>Adds to the shake. Trauma runs from 0, still, to 1, the strongest, and stays within it.</summary>
    public void AddTrauma(float amount)
    {
        if (!float.IsFinite(amount))
        {
            JmoLogger.Warning(this, $"AddTrauma ignored a non-finite amount ({amount}).");
            return;
        }

        _trauma = Mathf.Clamp(_trauma + amount, 0f, 1f);
        Run(_trauma > 0f);
    }

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) { return; }
        this.ValidateRequiredExports();
        var rng = JmoRng.UnseededByDesign();
        _noise.Seed = rng.GetRndInt(int.MaxValue);
        // Every seed reads 0 at time 0, so a shake that started there would open still.
        _noiseTime = rng.GetRndInRange(0f, 10000f);
        ProcessPriority = int.MinValue;
        ProcessPhysicsPriority = int.MinValue;
        Run(_trauma > 0f);
    }

    public override void _ExitTree()
    {
        if (Engine.IsEditorHint()) { return; }
        TakeOff();
        _trauma = 0f;
        Run(false);
    }

    public override void _Notification(int what)
    {
        // Nothing below runs while the game is paused, so the target would stand off its place until it goes on.
        if (what == NotificationPaused) { TakeOff(); }
    }

    // First in both ticks, so every other node finds the target where it belongs.
    public override void _PhysicsProcess(double delta) => TakeOff();

    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint()) { return; }
        TakeOff();
        _trauma = Mathf.Max(0f, _trauma - ((float)delta * DecayPerSecond));
        if (!(_trauma > 0f) || !IsInstanceValid(Target))
        {
            Run(false);
            return;
        }

        // A swing of the noise is one wavelength long.
        _noiseTime += (float)delta * ShakesPerSecond / _noise.Frequency;
        Callable.From(PutOn).CallDeferred();
    }

    public override string[] _GetConfigurationWarnings()
    {
        var warnings = new List<string>(ConfigWarnings.SetupFaults(this));
        if (Target is Camera2D { IgnoreRotation: true } && MaxRollDegrees > 0f)
        {
            warnings.Add("The camera cannot tilt: turn its Ignore Rotation off, or set Max Roll Degrees to 0.");
        }

        return warnings.ToArray();
    }

    private void Run(bool on)
    {
        SetProcess(on);
        SetPhysicsProcess(on);
    }

    // Deferred, so it comes after every node has processed and before the frame is drawn.
    private void PutOn()
    {
        if (!IsInsideTree() || !CanProcess() || !IsInstanceValid(Target)) { return; }

        float strength = Mathf.Pow(_trauma, Power);
        var offset = MaxOffset * new Vector2(_noise.GetNoise2D(0f, _noiseTime), _noise.GetNoise2D(1000f, _noiseTime));
        _shaken = Target;
        _restPlace = PlaceOf(_shaken);
        SetPlace(_shaken, _restPlace + (offset * strength));
        _shakenPlace = PlaceOf(_shaken);

        _restRoll = _shaken.Rotation;
        _shaken.Rotation = _restRoll + (Mathf.DegToRad(MaxRollDegrees) * strength * _noise.GetNoise2D(2000f, _noiseTime));
        _shakenRoll = _shaken.Rotation;
    }

    // A value that is no longer the shaken one was written by someone else since, and theirs stands.
    private void TakeOff()
    {
        var shaken = _shaken;
        _shaken = null;
        if (!IsInstanceValid(shaken)) { return; }
        if (PlaceOf(shaken) == _shakenPlace) { SetPlace(shaken, _restPlace); }
        if (shaken.Rotation == _shakenRoll) { shaken.Rotation = _restRoll; }
    }

    private static Vector2 PlaceOf(Node2D node) => node is Camera2D camera ? camera.Offset : node.Position;

    private static void SetPlace(Node2D node, Vector2 place)
    {
        if (node is Camera2D camera) { camera.Offset = place; }
        else { node.Position = place; }
    }
}
