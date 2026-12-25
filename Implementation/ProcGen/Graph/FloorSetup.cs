namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Core.Shared;
using Jmodot.Implementation.Shared;

/// <summary>
///     The one setup check of a floor config, in words a designer reads. A fault is data the generator cannot use as
///     written, or a floor that can never be made; everything else a floor survives is advice. No method throws, and each
///     reads exported values only, so the editor can ask while the config is being edited.
/// </summary>
public static class FloorSetup
{
    /// <summary>Every fault. Empty means the generator can use this config, and what a floor must have fits.</summary>
    public static IReadOnlyList<string> FaultsOf(ISkeletonConfig config)
    {
        var faults = new List<string>();
        if (config is Resource whole)
        {
            faults.AddRange(ConfigWarnings.SetupFaults(whole));
        }
        else
        {
            foreach ((string name, Resource part) in PartsOf(config))
            {
                faults.AddRange(ConfigWarnings.SetupFaults(part).Select(fault => $"{name}: {fault}"));
            }

            faults.AddRange(OwnFaultsOf(config));
        }

        IReadOnlyList<string> across = CrossFaultsOf(config);

        // A room whose own check forwards the library's reports the same fault again, under its path.
        faults.RemoveAll(fault => across.Any(said => fault.EndsWith($": {said}", StringComparison.Ordinal)));
        faults.AddRange(across);
        return faults.Distinct().ToList();
    }

    /// <summary>
    ///     The checks of every room and door, and the faults no part can see alone. A config that is a Resource returns
    ///     these as its own configuration warnings, and the setup walk adds what each of its parts reports itself.
    /// </summary>
    public static IReadOnlyList<string> CrossFaultsOf(ISkeletonConfig config)
    {
        var faults = new List<string>();
        if (config.NodeBudget?.CountFault("Room Budget") is { } budget)
        {
            faults.Add(budget);
        }

        IReadOnlyList<INodeTemplate> rooms = config.PlaceableRooms();
        if (rooms.Count == 0)
        {
            faults.Add("There is no room to place: the pool is empty and no room is pinned.");
        }

        faults.AddRange(rooms.SelectMany(FaultsOf));

        // The setup walk asks every Resource for its own check; a room that is none is asked here.
        faults.AddRange(rooms.Where(room => room is not Resource).SelectMany(OwnFaultsOf));
        AddSharedDataFaults(rooms, faults);
        AddPinFaults(config, faults);
        if (rooms.Count > 0 && CanBeCounted(config) && new FloorNeeds(config).NoFloorFault() is { } noFloor)
        {
            faults.Add(noFloor);
        }

        return faults;
    }

    // What only a floor laid on the grid needs: a size on every room and door.
    internal static IEnumerable<string> SizeFaultsOf(ISkeletonConfig config)
    {
        foreach (INodeTemplate room in config.PlaceableRooms())
        {
            if (room is not ISpatialNodeTemplate)
            {
                yield return $"Room '{room.TemplateId}' has no size, so it cannot be placed on the grid.";
            }

            foreach (IGraphPort door in room.Ports.Where(door => door is not ISpatialPort))
            {
                yield return $"Room '{room.TemplateId}': door '{door.Name}' has no size, so it cannot be placed on the grid.";
            }
        }
    }

    /// <summary>The faults of one room and its doors.</summary>
    public static IReadOnlyList<string> FaultsOf(INodeTemplate room)
    {
        var faults = new List<string>();
        string name = $"Room '{room.TemplateId}'";
        if (room.TemplateId.IsEmpty)
        {
            faults.Add($"A room ({(room as Resource)?.ResourcePath ?? room.GetType().Name}) has no id. Set its 'Template Id'.");
        }

        Vector3I? size = (room as ISpatialNodeTemplate)?.FootprintCells;
        bool sized = size is { X: > 0, Y: > 0, Z: > 0 };
        if (size != null && !sized)
        {
            faults.Add($"{name} has a size of {size}; every part of its size must be above 0.");
        }

        faults.AddRange(room.Ports.GroupBy(door => door.Name?.ToString() ?? string.Empty)
            .Where(group => group.Count() > 1)
            .Select(group => $"{name} has {group.Count()} doors named '{group.Key}'. Give each its own name."));

        List<ISpatialPort> doors = room.Ports.OfType<ISpatialPort>().ToList();
        foreach (ISpatialPort door in doors)
        {
            string which = $"{name}: door '{door.Name}'";
            if (door.Face == PortFace.Unset)
            {
                faults.Add($"{which} has no side.");
            }

            if (door.WidthCells <= 0)
            {
                faults.Add($"{which} has no width.");
                continue;
            }

            if (door.MinWidthCells < 1 || door.MinWidthCells > door.WidthCells)
            {
                faults.Add($"{which} has a narrowest width of {door.MinWidthCells}, outside 1 to its widest ({door.WidthCells}).");
            }

            if (door.SpanCells < door.WidthCells)
            {
                faults.Add($"{which} has a run of {door.SpanCells}, shorter than its door ({door.WidthCells}).");
            }

            if (!sized || door.Face == PortFace.Unset)
            {
                continue;
            }

            int wall = door.Face is PortFace.XPos or PortFace.XNeg ? size!.Value.Z : size!.Value.X;
            if (door.OffsetCells < 0 || door.OffsetCells + door.SpanCells > wall)
            {
                faults.Add($"{which} runs from {door.OffsetCells} to {door.OffsetCells + door.SpanCells}, off its wall of {wall}.");
            }

            if (door.ElevationCells < 0 || door.ElevationCells >= size.Value.Y)
            {
                faults.Add($"{which} is at height {door.ElevationCells}, outside the room's height of {size.Value.Y}.");
            }
        }

        for (int i = 0; i < doors.Count; i++)
        {
            for (int j = i + 1; j < doors.Count; j++)
            {
                ISpatialPort a = doors[i], b = doors[j];
                if (a.Face != PortFace.Unset && a.Face == b.Face
                    && a.OffsetCells < b.OffsetCells + b.SpanCells && b.OffsetCells < a.OffsetCells + a.SpanCells)
                {
                    faults.Add($"{name}: doors '{a.Name}' and '{b.Name}' overlap on one side.");
                }
            }
        }

        return faults;
    }

    /// <summary>What a floor survives but its author likely did not mean. Never throws.</summary>
    public static IReadOnlyList<string> AdviceOf(ISkeletonConfig config)
    {
        var advice = new List<string>();
        SpineSpec? spine = config.Spine;
        if (spine?.SourcePin?.Anchor != null)
        {
            advice.Add("Leave 'Anchor' empty in the entrance slot; this slot is always the entrance.");
        }

        if (spine?.SinkPin?.Anchor != null)
        {
            advice.Add("Leave 'Anchor' empty in the exit slot; this slot is always the exit.");
        }

        if (spine?.SinkPin?.GateExitEdge == true)
        {
            advice.Add("'Gate Exit Edge' on the exit room does nothing: no door leads on from the exit.");
        }

        if (spine != null)
        {
            var distanceRules = spine.EffectiveConstraints.Where(rule => rule.RequiresMetrics).Cast<Resource>()
                .Concat(spine.EffectiveWeights.Where(rule => rule.RequiresMetrics));
            advice.AddRange(distanceRules.Select(rule =>
                $"Spine rule '{rule.GetType().Name}' does nothing there: it reads distances, and the exit is placed last."));
        }

        AlternateRouteSpec? routes = config.AlternateRoutes;
        if (routes != null && Math.Max(routes.Length?.Min ?? 1, 1) < 2
                           && Math.Max(routes.GuaranteedCount?.Max ?? 0, routes.OpportunisticCount?.Max ?? 0) > 0)
        {
            advice.Add("Loops of one room rarely close. Set Alternate Routes 'Length' to 2 or more.");
        }

        if (config.PlaceableRooms().Count > 0 && CanBeCounted(config))
        {
            var needs = new FloorNeeds(config);
            List<int> kept = needs.LengthsThatFit();
            if (kept.Count > 0)
            {
                AddNumbersNeverDrawn(config, needs, kept, advice);
                AddOverBudget(config, needs, kept, advice);
            }
        }

        return advice;
    }

    // The count reads the ranges as written, so it waits until they are usable; each unusable one is a fault of its own.
    private static bool CanBeCounted(ISkeletonConfig config)
        => new[]
           {
               config.NodeBudget, config.Spine?.Length, config.AlternateRoutes?.GuaranteedCount,
               config.AlternateRoutes?.Length,
           }.All(range => range == null || (range.Min >= 0 && range.Min <= range.Max))
           && (config.AlternateRoutes?.MinAnchorSeparation ?? 1) >= 1;

    private static void AddNumbersNeverDrawn(ISkeletonConfig config, FloorNeeds needs, List<int> kept, List<string> advice)
    {
        IntRange? length = config.Spine?.Length;
        if (length != null)
        {
            // Stopped at what is shown: the range as written can be far longer than the lengths that fit.
            var dropped = FloorNeeds.ValuesOf(length, 0).Where(value => !kept.Contains(value))
                .Take(FloorNeeds.MostLengthsExplained);
            foreach (var group in dropped.GroupBy(value => needs.WhyNot(Math.Max(1, value))))
            {
                advice.Add($"A main path of {string.Join(" or ", group)} rooms is never drawn: {group.Key}.");
            }
        }

        AlternateRouteSpec? routes = config.AlternateRoutes;
        if (routes == null)
        {
            return;
        }

        int mostLoops = routes.GuaranteedCount?.Max ?? 0;
        for (int loops = needs.LoopsAtLeast + 1; loops <= mostLoops; loops++)
        {
            if (kept.All(value => needs.Missing(needs.Start(Math.Max(1, value), loops)) != null))
            {
                advice.Add($"{loops} or more guaranteed loops never fit, so at most {loops - 1} are drawn.");
                break;
            }
        }

        if (needs.LoopsAtLeast > 0)
        {
            foreach (int rooms in FloorNeeds.ValuesOf(routes.Length, 1).Where(rooms => rooms > needs.ShortestLoop))
            {
                FloorSoFar WithOneLoopOf(int path) => new(path, Array.Empty<int>(), rooms, needs.LoopsAtLeast - 1);
                if (kept.All(value => needs.Missing(WithOneLoopOf(Math.Max(1, value))) == Shortfall.Rooms))
                {
                    advice.Add($"A guaranteed loop of {rooms} rooms or more never fits the room budget, so it is never drawn.");
                    break;
                }
            }
        }
    }

    // The fewest extra loops and side paths asked for, beside what the floor must have.
    private static void AddOverBudget(ISkeletonConfig config, FloorNeeds needs, List<int> kept, List<string> advice)
    {
        if (config.NodeBudget is not { } budget)
        {
            return;
        }

        long required = kept.Min() + ((long)needs.LoopsAtLeast * needs.ShortestLoop);
        long extra = ((long)(config.AlternateRoutes?.OpportunisticCount?.Min ?? 0) * needs.ShortestLoop)
                     + ((long)(config.Branching?.Count?.Min ?? 0) * (config.Branching?.Depth?.Min ?? 1));
        if (extra > 0 && required + extra > budget.Max)
        {
            advice.Add($"The extra loops and side paths cannot all fit the room budget of {budget.Max}, so some are dropped.");
        }
    }

    private static void AddPinFaults(ISkeletonConfig config, List<string> faults)
    {
        var slots = new[] { (Label: "The entrance pin", Pin: config.Spine?.SourcePin), ("The exit pin", config.Spine?.SinkPin) };
        foreach ((string label, PinnedPlacement? pin) in slots)
        {
            if (pin != null && pin.AsNodeTemplate == null)
            {
                faults.Add($"{label} has no room. Put a room in its 'Template' slot.");
            }
        }

        for (int i = 0; i < config.Pins.Count; i++)
        {
            PinnedPlacement pin = config.Pins[i];
            string label = pin.AsNodeTemplate is { } room ? $"The pin of '{room.TemplateId}'" : $"Pin {i}";
            if (pin.AsNodeTemplate == null)
            {
                faults.Add($"{label} has no room. Put a room in its 'Template' slot.");
            }

            if (pin.Anchor == null)
            {
                faults.Add($"{label} has no 'Anchor', so it has no place on the main path.");
            }
        }
    }

    // What two rooms can get wrong together: ids, door objects, and the promise that doors of one type fit.
    private static void AddSharedDataFaults(IReadOnlyList<INodeTemplate> rooms, List<string> faults)
    {
        faults.AddRange(rooms.Where(room => !room.TemplateId.IsEmpty)
            .GroupBy(room => room.TemplateId.ToString())
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Count()} different rooms have the id '{group.Key}'. Give each its own."));

        var owners = new Dictionary<IGraphPort, INodeTemplate>(ReferenceEqualityComparer.Instance);
        foreach (INodeTemplate room in rooms)
        {
            foreach (IGraphPort door in room.Ports)
            {
                if (!owners.TryAdd(door, room))
                {
                    faults.Add($"Door '{door.Name}' of room '{room.TemplateId}' is the same object as a door of room " +
                               $"'{owners[door].TemplateId}'. Each door needs its own.");
                }

                if (door is Resource { ResourcePath: { Length: > 0 } path } && !path.Contains("::", StringComparison.Ordinal))
                {
                    faults.Add($"Door '{door.Name}' of room '{room.TemplateId}' is saved as its own file ('{path}'). " +
                               "Keep each door inside its room.");
                }
            }
        }

        List<ISpatialPort> doors = owners.Keys.OfType<ISpatialPort>().ToList();
        foreach (var type in doors.Where(door => !door.Type.IsEmpty).GroupBy(door => door.Type.ToString()))
        {
            AddMismatch(type.ToList(), $"Doors of type '{type.Key}'", faults);
        }

        if (doors.Any(door => door.Type.IsEmpty))
        {
            AddMismatch(doors, "A door has no type, so it fits every door, but the floor's doors", faults);
        }
    }

    private static void AddMismatch(List<ISpatialPort> doors, string which, List<string> faults)
    {
        List<ISpatialPort> wide = doors.Where(door => door.WidthCells > 0).ToList();
        if (wide.Count > 0 && wide.Max(door => door.MinWidthCells) > wide.Min(door => door.WidthCells))
        {
            string widths = string.Join(", ", wide.Select(door => $"{door.MinWidthCells}..{door.WidthCells}").Distinct());
            faults.Add($"{which} have no width in common ({widths}).");
        }

        List<int> heights = doors.Select(door => door.ElevationCells).Distinct().OrderBy(height => height).ToList();
        if (heights.Count > 1)
        {
            faults.Add($"{which} are not all at one height ({string.Join(", ", heights)}).");
        }
    }

    // A game's own check, for a part the setup walk cannot visit.
    private static string[] OwnFaultsOf(object part)
    {
        if (part is not IResourceConfigurationWarnings own)
        {
            return Array.Empty<string>();
        }

        try
        {
            return own.GetResourceConfigurationWarnings();
        }
        catch (Exception e)
        {
            return new[] { $"{part.GetType().Name}: its own setup check failed: {e.Message}" };
        }
    }

    private static IEnumerable<(string Name, Resource Part)> PartsOf(ISkeletonConfig config)
    {
        IEnumerable<(string, object?)> parts = config.TemplatePool.Select(room => ($"Room '{room.TemplateId}'", (object?)room))
            .Concat(config.GlobalConstraints.Select((rule, i) => ($"Global Constraints[{i}]", (object?)rule)))
            .Concat(config.GlobalWeights.Select((rule, i) => ($"Global Weights[{i}]", (object?)rule)))
            .Concat(config.Pins.Select((pin, i) => ($"Pins[{i}]", (object?)pin)))
            .Concat(new (string, object?)[]
            {
                ("Room Budget", config.NodeBudget), ("Spine", config.Spine),
                ("Alternate Routes", config.AlternateRoutes), ("Branching", config.Branching),
            });
        foreach ((string name, object? part) in parts)
        {
            if (part is Resource resource)
            {
                yield return (name, resource);
            }
        }
    }
}
