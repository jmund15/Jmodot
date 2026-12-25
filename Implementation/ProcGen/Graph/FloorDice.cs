namespace Jmodot.Implementation.ProcGen.Graph;

using System;
using System.Collections.Generic;
using Jmodot.Core.Shared;
using Jmodot.Implementation.Shared;

/// <summary>
///     The seeded draws of one floor attempt. Each draw has its own name under the floor seed, so adding a draw moves no
///     other.
/// </summary>
internal sealed class FloorDice
{
    private readonly int _floorSeed;
    private readonly Func<int, IRng> _rngFactory;

    internal FloorDice(int floorSeed, Func<int, IRng> rngFactory)
    {
        this._floorSeed = floorSeed;
        this._rngFactory = rngFactory;
    }

    internal IRng Stream(params string[] name) => this._rngFactory(SeedManager.DeriveChild(this._floorSeed, name));

    /// <summary>A number from <paramref name="range" />, or <paramref name="fallback" /> when none is authored.</summary>
    internal int Count(IntRange? range, int fallback, string pass, string name)
    {
        if (range == null)
        {
            return fallback;
        }

        int span = range.Max - range.Min;
        return span <= 0 ? range.Min : RangeRoll.Within(range, this.Stream(pass, name).GetRndLong(span + 1));
    }

    /// <summary>One of <paramref name="values" />, evenly.</summary>
    internal int Among(IReadOnlyList<int> values, string pass, string name)
        => values.Count == 1 ? values[0] : values[(int)this.Stream(pass, name).GetRndLong(values.Count)];
}
