namespace Jmodot.Core.Combat.Effectiveness;

using System;
using System.Collections.Generic;
using Jmodot.Core.Identification;

/// <summary>
///     Per-holder runtime wrapper pairing an entity's identity categories WITH their acquired weights
///     under one key. Co-owns an <see cref="IdentityStampComposer"/> (the single source of the
///     expressed identity) and a CategoryName-keyed weight map. Never a shared .tres Resource — one
///     instance per holder.
/// </summary>
/// <remarks>
///     Three authoring routes, all keyed and all idempotent. <see cref="Stamp"/> registers categories
///     WITH strengths on both halves; <see cref="StampWeights"/> registers strengths on the weight map
///     alone, leaving expression to another owner; <see cref="StampCategories"/> registers categories
///     only, contributing no weight — its categories resolve through whatever other owner weights them,
///     or intrinsic <c>1.0</c> when none does. An owner that carries strengths MUST use one of the
///     strength routes: the weightless route cannot express a partial weight and would silently read as
///     full susceptibility.
///     Weight lookup resolves provenance-max by CategoryName — an authored category is intrinsic
///     <c>1.0</c> regardless of any stamped weight. <see cref="AuthoredBase"/> supplies the holder's
///     authored identity so the composer recomposes from it and provenance-max knows what is authored.
/// </remarks>
public sealed class IdentityChannels
{
    private readonly IdentityStampComposer _composer = new();
    private readonly Dictionary<object, Dictionary<string, float>> _stampedWeights = new();
    private Identity? _authoredBase;

    /// <summary>The composed identity while any key is stamped, else null.</summary>
    public Identity? Expressed => _composer.Expressed;

    /// <summary>The body's authored identity (its crafted archetype). The composer composes onto a
    /// clone of this, and provenance-max resolves a category it carries to intrinsic 1.0 regardless
    /// of any stamped weight. Null before the body binds its archetype — the composer then composes
    /// from an empty base.</summary>
    public Identity? AuthoredBase
    {
        get => _authoredBase;
        set
        {
            _authoredBase = value;
            _composer.Rebase(value ?? new Identity());
        }
    }

    /// <summary>Registers one owner's categories WITH their strengths under <paramref name="key"/>,
    /// recomposing the expressed identity and reducing the weight map by provenance-max on
    /// CategoryName. <paramref name="strengths"/> is PARALLEL to <paramref name="categories"/> and must
    /// be the same length — it carries strengths, not weights, and each is clamped to a weight via
    /// <c>clamp(strength / <paramref name="weightSaturationStrength"/>, 0, 1)</c>. The saturation
    /// constant is a parameter, not an ambient read: this unit holds no global.</summary>
    public void Stamp(object key, IReadOnlyList<Category> categories, IReadOnlyList<float> strengths,
        float weightSaturationStrength)
    {
        _composer.StampCategories(key, categories, AuthoredBase ?? new Identity());
        _stampedWeights[key] = ResolveWeightMap(categories, strengths, weightSaturationStrength);
    }

    /// <summary>Registers one owner's categories WITH their strengths under <paramref name="key"/>
    /// WITHOUT expressing them: the weight map gains the entries and the expressed identity is
    /// untouched. The trait-grant route uses this so acquired categories contribute their weight while
    /// trait EXPRESSION stays owned by whatever binding family claims it.</summary>
    public void StampWeights(object key, IReadOnlyList<Category> categories, IReadOnlyList<float> strengths,
        float weightSaturationStrength)
    {
        _stampedWeights[key] = ResolveWeightMap(categories, strengths, weightSaturationStrength);
    }

    private Dictionary<string, float> ResolveWeightMap(
        IReadOnlyList<Category> categories, IReadOnlyList<float> strengths, float weightSaturationStrength)
    {
        if (categories.Count != strengths.Count)
        {
            throw new ArgumentException(
                $"Stamp needs one strength per category; got {categories.Count} categories and {strengths.Count} strengths.",
                nameof(strengths));
        }

        var contributions = new List<KeyValuePair<string, float>>();
        for (int i = 0; i < categories.Count; i++)
        {
            var category = categories[i];
            if (category == null) { continue; }
            contributions.Add(new KeyValuePair<string, float>(category.CategoryName, strengths[i]));
        }

        // No authored names: GetWeight answers those from the current base, so a swap leaves none behind.
        return CategoryWeights.ResolveWeights(null, contributions, weightSaturationStrength);
    }

    /// <summary>Retracts one owner's categories AND weights together.</summary>
    public void Clear(object key)
    {
        _stampedWeights.Remove(key);
        _composer.ClearStamp(key, AuthoredBase ?? new Identity());
    }

    /// <summary>Resolves one category's acquired weight by CategoryName. Authored categories return
    /// intrinsic 1.0 regardless of any stamped weight; otherwise the provenance-max (highest) stamped
    /// weight, or 1.0 when nothing stamps it.</summary>
    public float GetWeight(Category category)
    {
        if (category == null) { return 1f; }
        if (IsAuthored(category.CategoryName)) { return 1f; }

        bool found = false;
        float max = 0f;
        foreach (var byName in _stampedWeights.Values)
        {
            if (!byName.TryGetValue(category.CategoryName, out var weight)) { continue; }
            if (!found || weight > max) { max = weight; found = true; }
        }
        return found ? max : 1f;
    }

    /// <summary>Registers one owner's categories under <paramref name="key"/> WITHOUT weights: the
    /// categories join the expressed identity and contribute nothing to the weight map, so each
    /// resolves through whatever other owner weights it and falls back to intrinsic <c>1.0</c> when
    /// none does. Callers holding strengths MUST use <see cref="Stamp"/> instead — this route cannot
    /// express a partial weight. Retracts any weights a prior <see cref="Stamp"/> registered under the
    /// same key, so the key's two halves never disagree.</summary>
    public void StampCategories(object key, IReadOnlyList<Category> categories)
    {
        _composer.StampCategories(key, categories, AuthoredBase ?? new Identity());
        _stampedWeights.Remove(key);
    }

    private bool IsAuthored(string name)
    {
        var baseCategories = AuthoredBase?.Categories;
        if (baseCategories == null) { return false; }
        foreach (var category in baseCategories)
        {
            if (category?.CategoryName == name) { return true; }
        }
        return false;
    }

    #region Test Helpers
#if TOOLS
    /// <summary>True when the weight map holds at least one key's stamped weights — lets a reset pin
    /// observe that the map was cleared to empty rather than merely that a queried category returned 1.0.</summary>
    internal bool HasStampedWeights => _stampedWeights.Count > 0;
#endif
    #endregion
}
