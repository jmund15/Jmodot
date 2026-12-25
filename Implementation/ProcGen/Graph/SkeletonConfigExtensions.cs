namespace Jmodot.Implementation.ProcGen.Graph;

using System.Collections.Generic;
using System.Linq;
using Jmodot.Core.ProcGen.Graph;

/// <summary>What every reader of an <see cref="ISkeletonConfig" /> derives from it the same way.</summary>
public static class SkeletonConfigExtensions
{
    /// <summary>
    ///     Every room a floor of this config can place, each once: the pool, the entrance and exit pins, the other pins and
    ///     their required neighbours. A check about the rooms of a floor reads this, because a pinned room need not be in
    ///     the pool.
    /// </summary>
    public static IReadOnlyList<INodeTemplate> PlaceableRooms(this ISkeletonConfig config)
    {
        var pins = new[] { config.Spine?.SourcePin, config.Spine?.SinkPin }.Concat(config.Pins)
            .Where(pin => pin != null)
            .Select(pin => pin!);
        return config.TemplatePool
            .Concat(pins.SelectMany(pin => pin.RequiredNeighborTemplates.Prepend(pin.AsNodeTemplate!)))
            .Where(room => room != null)
            .Distinct(ReferenceEqualityComparer.Instance)
            .Cast<INodeTemplate>()
            .ToList();
    }
}
