namespace Jmodot.Core.ProcGen;

using Godot;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>Why a layout had no place for a graph.</summary>
/// <param name="Cause">What went wrong.</param>
/// <param name="RoomId">The room that found no place, when one can be named.</param>
public readonly record struct EmbedFailure(EmbedFailureCause Cause, StringName? RoomId);
