namespace Jmodot.Core.Shared;

using System.Collections.Generic;

/// <summary>
///     Engine-agnostic seeded random-number contract: the scalar draws the procedural-generation
///     kernel consumes. Deliberately Godot-free (no <c>Vector2/3</c> direction helpers — those return
///     <c>Godot</c> types and stay concrete on <see cref="Jmodot.Implementation.Shared.JmoRng" />) so a
///     future pure-CLR implementation (e.g. an xorshift PRNG) can satisfy this interface with no engine
///     dependency, letting the generator run headless.
///     <para>
///         The generator depends on this interface through an injected <c>Func&lt;int, IRng&gt;</c>
///         factory rather than a concrete type, so swapping <see cref="Jmodot.Implementation.Shared.JmoRng" /> for an engine-free RNG is a
///         one-line change at the call site.///     </para>
/// </summary>
public interface IRng
{
    /// <summary>Returns a random float in [0, 1).</summary>
    float GetRndFloat();

    /// <summary>Returns a random int in [0, <paramref name="max" />). For array indexing.</summary>
    int GetRndInt(int max);

    /// <summary>Returns a random int in [<paramref name="min" />, <paramref name="max" />] (inclusive both ends).</summary>
    int GetRndInRange(int min, int max);

    /// <summary>Returns a random float in [<paramref name="min" />, <paramref name="max" />) (max exclusive).</summary>
    float GetRndInRange(float min, float max);

    /// <summary>Returns a deterministic random <c>long</c> in [0, <paramref name="maxExclusive" />).</summary>
    long GetRndLong(long maxExclusive);

    /// <summary>Returns +1f or -1f randomly.</summary>
    float GetRndSign();
}

public static class RngExtensions
{
    /// <summary>
    ///     Reorders <paramref name="list" /> in place (Fisher-Yates). The same seed gives the same order: one
    ///     <see cref="IRng.GetRndInt" /> draw per element after the first, taken from the end of the list, so a
    ///     change to this walk moves every seeded result.
    /// </summary>
    public static void Shuffle<T>(this IRng rng, IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.GetRndInt(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
