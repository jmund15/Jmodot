namespace Jmodot.Implementation.Shared;

using System;

/// <summary>What a <see cref="ResourceMeter"/> does with a cost that is higher than what is left.</summary>
public enum MeterShortfall
{
    /// <summary>Nothing is taken.</summary>
    Refuse,

    /// <summary>All that is left is taken, and the cost counts as paid.</summary>
    PayWhatIsLeft,
}

/// <summary>
/// An amount that is spent and drained, such as mana or stamina. It comes back only through <see cref="Refill"/>. A
/// cost is taken at once, or reserved first and then settled or refunded. A cost higher than what is left is refused or
/// paid with the rest, as the meter was built. A cost or a rate that is not above zero takes nothing.
/// </summary>
public sealed class ResourceMeter
{
    private readonly MeterShortfall _shortfall;
    private float _reserved;

    /// <summary>A meter that holds <paramref name="max"/> and begins with <paramref name="start"/>, kept inside it. A
    /// negative or non-finite amount reads as zero. <paramref name="shortfall"/> rules a cost higher than what is
    /// left.</summary>
    public ResourceMeter(float max, float start, MeterShortfall shortfall = MeterShortfall.Refuse)
    {
        Max = float.IsFinite(max) && max > 0f ? max : 0f;
        Current = float.IsFinite(start) && start > 0f ? Math.Min(start, Max) : 0f;
        _shortfall = shortfall;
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
    /// Takes <paramref name="cost"/>. Returns false, and takes nothing, when the meter is empty, or when the cost is
    /// higher than what is left and the meter pays only in full. A meter that pays what is left takes all it has.
    /// </summary>
    public bool TrySpend(float cost)
    {
        if (!(cost > 0f)) { return true; }
        if (!CanPay(cost)) { return false; }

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
        if (payable && !CanPay(cost)) { return false; }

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

    private bool CanPay(float cost) => !IsEmpty && (cost <= Current || _shortfall == MeterShortfall.PayWhatIsLeft);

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
