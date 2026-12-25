namespace Jmodot.Implementation.Stats;

using System.Collections.Generic;
using Core.Modifiers;
using Core.Stats;
using Core.Stats.Mechanics;
using Modifiers;

/// <summary>
///     Stands in for the stats of a body that has none. It declares no stat and no mechanic: a value read gives the
///     caller's default, a write is refused or does nothing, and <see cref="GetStat{T}"/> throws
///     <see cref="KeyNotFoundException"/>.
/// </summary>
public class DummyStatProvider : IStatProvider
{
    public event System.Action<Attribute, Variant> OnStatChanged
    {
        add { }
        remove { }
    }

    public ModifiableProperty<T> GetStat<T>(Attribute attribute)
    {
        throw new KeyNotFoundException($"could not find attribute '{attribute.AttributeName}': this entity has no stats");
    }

    public T GetStatValue<T>(Attribute attribute, T defaultValue = default!)
    {
        return defaultValue;
    }

    public T GetMechanicData<T>(MechanicType mechanicType) where T : MechanicData
    {
        return null!;
    }

    public bool TryAddModifier(Attribute attribute, AttributeModifier? modifier, object owner, out ModifierHandle? handle)
    {
        handle = null;
        return false;
    }

    public void RemoveModifier(ModifierHandle handle)
    {
    }

    public void RemoveAllModifiersFromSource(object owner)
    {
    }

    public void AddActiveContext(StatContext context)
    {
    }

    public void RemoveActiveContext(StatContext context)
    {
    }
}
