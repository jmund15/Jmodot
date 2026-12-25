namespace Jmodot.Implementation.Shared;

using System;

/// <summary>
/// An amount that is spent and drained, such as mana or stamina. It comes back only through <see cref="Refill"/>. A
/// cost is taken at once, or reserved first and then settled or refunded. A cost or a rate that is not above zero takes
/// nothing.
/// </summary>
public sealed class ResourceMeter
{
    private float _reserved;

    /// <summary>A meter that holds <paramref name="max"/> and begins with <paramref name="start"/>, kept inside it. A
    /// negative or non-finite amount reads as zero.</summary>
    public ResourceMeter(float max, float start)
    {
        Max = float.IsFinite(max) && max > 0f ? max : 0f;
        Current = start > 0f ? Math.Min(start, Max) : 0f;
    }

    /// <summary>Raised each time spending, settling or draining takes the last of it. What is reserved still counts
    /// until it is settled.</summary>
    public event Action Emptied = delegate { };

    /// <summary>The most the meter holds.</summary>
    public float Max { get; }

    /// <summary>What is left, without what is reserved.</summary>
    public float Current { get; private set; }

    /// <summary><see cref="Current"/> over <see cref="Max"/>, or 0 for a meter that holds nothing.</summary>
    public float Ratio => Max > 0f ? Current / Max : 0f;

    /// <summary>Whether nothing is left.</summary>
    public bool IsEmpty => Current <= 0f;

    /// <summary>Whether a cost is reserved and neither settled nor refunded.</summary>
    public bool HasReservation { get; private set; }

    /// <summary>
    /// Takes <paramref name="cost"/>. A meter with anything left pays, taking all it has when the cost is higher; an
    /// empty one refuses and returns false.
    /// </summary>
    public bool TrySpend(float cost)
    {
        if (!(cost > 0f)) { return true; }
        if (IsEmpty) { return false; }

        Current = Math.Max(0f, Current - cost);
        TellIfRunOut();
        return true;
    }

    /// <summary>
    /// Holds <paramref name="cost"/> until <see cref="Settle"/> or <see cref="Refund"/>, on the terms of
    /// <see cref="TrySpend"/>. <see cref="Emptied"/> waits for the settle. While a cost is held, the meter does not
    /// drain, and a further call changes nothing and returns true.
    /// </summary>
    public bool TryReserve(float cost)
    {
        if (HasReservation) { return true; }

        var payable = cost > 0f;
        if (payable && IsEmpty) { return false; }

        _reserved = payable ? Math.Min(cost, Current) : 0f;
        Current -= _reserved;
        HasReservation = true;
        return true;
    }

    /// <summary>Spends what was reserved. Does nothing when nothing is.</summary>
    public void Settle()
    {
        if (!HasReservation) { return; }

        var taken = _reserved;
        ClearReservation();
        if (taken > 0f) { TellIfRunOut(); }
    }

    /// <summary>Gives back what was reserved. Does nothing when nothing is.</summary>
    public void Refund()
    {
        if (!HasReservation) { return; }

        Current = Math.Min(Max, Current + _reserved);
        ClearReservation();
    }

    /// <summary>Adds <paramref name="amount"/>, up to <see cref="Max"/>, also while a cost is reserved. A negative or
    /// non-finite amount adds nothing.</summary>
    public void Refill(float amount)
    {
        if (!(amount > 0f) || !float.IsFinite(amount)) { return; }

        Current = Math.Min(Max, Current + amount);
    }

    /// <summary>Takes <paramref name="perSecond"/> for <paramref name="delta"/> seconds, unless a cost is reserved.</summary>
    public void Drain(float perSecond, float delta)
    {
        if (HasReservation || IsEmpty) { return; }
        if (!(perSecond > 0f) || !(delta > 0f) || !float.IsFinite(perSecond * delta)) { return; }

        Current = Math.Max(0f, Current - (perSecond * delta));
        TellIfRunOut();
    }

    private void ClearReservation()
    {
        HasReservation = false;
        _reserved = 0f;
    }

    // Called only after something was taken, so an empty meter is never told twice.
    private void TellIfRunOut()
    {
        if (IsEmpty && _reserved <= 0f) { Emptied(); }
    }
}
