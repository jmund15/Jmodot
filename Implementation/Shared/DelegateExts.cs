namespace Jmodot.Implementation.Shared;

using System;

/// <summary>
/// Invokes an event's subscribers one at a time. A subscriber that throws is reported through
/// <paramref name="onFault"/> and the rest still run.
/// </summary>
public static class DelegateExts
{
    /// <summary>Invokes every subscriber with <paramref name="argument"/>, isolating each one's exception.</summary>
    /// <param name="onFault">Receives the throwing subscriber and its exception. Must not throw.</param>
    public static void InvokeIsolated<T>(this Action<T> handlers, T argument, Action<Delegate, Exception> onFault)
    {
        foreach (var sub in handlers.GetInvocationList())
        {
            try
            {
                ((Action<T>)sub).Invoke(argument);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                onFault(sub, ex);
            }
        }
    }

    /// <summary>Two-argument form of <see cref="InvokeIsolated{T}(Action{T}, T, Action{Delegate, Exception})"/>.</summary>
    public static void InvokeIsolated<T1, T2>(this Action<T1, T2> handlers, T1 first, T2 second, Action<Delegate, Exception> onFault)
    {
        foreach (var sub in handlers.GetInvocationList())
        {
            try
            {
                ((Action<T1, T2>)sub).Invoke(first, second);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                onFault(sub, ex);
            }
        }
    }
}
