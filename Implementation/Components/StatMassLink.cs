namespace Jmodot.Implementation.Components;

using System;
using Godot;
using Shared;
using StatAttribute = Core.Stats.Attribute;
using StatController = Core.Stats.StatController;

/// <summary>
/// Keeps a body's mass equal to a stat: the rule the 2D and 3D mass nodes share. It writes through the callback it
/// is given, so it never names a body type.
/// </summary>
internal sealed class StatMassLink
{
    private const float EngineDefaultMass = 1f;

    private readonly Node _owner;
    private readonly Action<float> _write;
    private StatController? _stats;
    private bool _warnedInvalidMass;

    /// <param name="owner">The node whose time in the tree bounds the subscription, and that warnings name.</param>
    /// <param name="write">Writes the mass onto the body. It must do nothing once the body is freed.</param>
    public StatMassLink(Node owner, Action<float> write)
    {
        _owner = owner;
        _write = write;
    }

    /// <summary>Writes the stat's value now and on every change, in place of any stats followed before.</summary>
    public void Follow(StatController stats, StatAttribute attribute)
    {
        _stats = stats;
        Bind(stats, attribute);
        Write(stats.GetStatValue<float>(attribute, EngineDefaultMass));
    }

    /// <summary>Stops following and puts the engine's default mass back. Does nothing before <see cref="Follow"/>.</summary>
    public void Release()
    {
        _warnedInvalidMass = false;
        if (_stats == null) { return; }

        Bind(null, null);
        _stats = null;
        _write(EngineDefaultMass);
    }

    private void Bind(StatController? source, StatAttribute? attribute)
        => _owner.RebindWhileInTree<StatController, Action<Variant>>(source, OnMassChanged,
            (s, h) => s.Subscribe(attribute!, h), (s, h) => s.Unsubscribe(attribute!, h));

    private void OnMassChanged(Variant newValue)
    {
        switch (newValue.VariantType)
        {
            case Variant.Type.Float:
            case Variant.Type.Int:
                Write(newValue.AsSingle());
                break;
            default:
                JmoLogger.Warning(_owner,
                    $"{_owner.GetType().Name} received a Mass stat change of unexpected Variant " +
                    $"type ({newValue.VariantType}) — the previously written Mass stands.");
                break;
        }
    }

    // A zero or non-finite mass breaks the engine's own division; an entity with an incomplete sheet should still move.
    private void Write(float mass)
    {
        if (!(mass > 0f) || !float.IsFinite(mass))
        {
            if (!_warnedInvalidMass)
            {
                JmoLogger.Warning(_owner,
                    $"{_owner.GetType().Name} resolved a non-positive or non-finite Mass ({mass}) — " +
                    "the body keeps its current mass.");
                _warnedInvalidMass = true;
            }

            return;
        }

        _write(mass);
    }
}
