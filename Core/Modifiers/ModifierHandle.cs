namespace Jmodot.Core.Modifiers;

using System;

/// <summary>
/// An opaque token representing a single, specific application of a modifier.
/// This handle is returned by IStatProvider.TryAddModifier and is used for the precise
/// removal of that one modifier instance, even if the same modifier is applied multiple times.
/// It names what the modifier sits on and the application's id, never one holder's property, so it works on any
/// holder of that application, such as a copy of the controller that issued it.
/// The client should not need to know or care about its internal contents.
/// </summary>
public sealed class ModifierHandle
{
    internal Resource Target { get; }
    internal Guid ModifierId { get; }

    internal ModifierHandle(Resource target, Guid modifierId)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
        ModifierId = modifierId;
    }
}
