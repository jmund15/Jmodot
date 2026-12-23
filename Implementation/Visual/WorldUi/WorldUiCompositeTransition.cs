namespace Jmodot.Implementation.Visual.WorldUi;

using System.Collections.Generic;
using System.Linq;
using Godot;
using GCol = Godot.Collections;

/// <summary>
/// Runs its <see cref="Children"/> together, so axes compose (a fade with a slide) without a class per
/// combination. Each child keeps its own timing; this transition's own <c>Timing</c> is unused.
/// </summary>
[GlobalClass, Tool]
public partial class WorldUiCompositeTransition : WorldUiTransition
{
    private GCol.Array<WorldUiTransition> _children = new();

    /// <summary>The transitions to run in parallel. Assign a new array to change it: one edited in place raises no <c>Changed</c>.</summary>
    [Export]
    public GCol.Array<WorldUiTransition> Children
    {
        get => _children;
        set
        {
            var forward = new Callable(this, MethodName.EmitChanged);
            foreach (WorldUiTransition child in Present().Distinct())
            {
                if (child.IsConnected(Resource.SignalName.Changed, forward)) { child.Disconnect(Resource.SignalName.Changed, forward); }
            }

            _children = value;
            foreach (WorldUiTransition child in Present().Distinct())
            {
                child.Connect(Resource.SignalName.Changed, forward);
            }

            EmitChanged();
        }
    }

    public override float EffectiveDuration => Present().Select(child => child.EffectiveDuration).DefaultIfEmpty(0f).Max();

    public override IEnumerable<string> Faults()
        => Present().Any()
            ? Present().SelectMany(child => child.Faults())
            : new[] { $"{GetType().Name} has no Children, so it snaps instead of animating." };

    public override void AddShowTweeners(Tween tween, WorldUiPrompt prompt)
    {
        foreach (WorldUiTransition child in Present())
        {
            child.AddShowTweeners(tween, prompt);
        }
    }

    public override void AddHideTweeners(Tween tween, WorldUiPrompt prompt)
    {
        foreach (WorldUiTransition child in Present())
        {
            child.AddHideTweeners(tween, prompt);
        }
    }

    public override void _ValidateProperty(GCol.Dictionary property)
    {
        if (property["name"].AsStringName() == WorldUiTransition.PropertyName.Timing)
        {
            property["usage"] = (int)PropertyUsageFlags.None;
        }
    }

    private IEnumerable<WorldUiTransition> Present() => _children.Where(child => child != null);
}
