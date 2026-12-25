namespace Jmodot.Implementation.Shared;

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

/// <summary>
/// The text of one <c>$"..."</c> message given to <see cref="JmoLogger.Debug(object, ref DebugLogText, Godot.Node, string, int, string)"/>.
/// The compiler builds it; no caller names it. While Debug is off the message's holes are not evaluated,
/// so a hole must not change anything.
/// </summary>
[InterpolatedStringHandler]
[EditorBrowsable(EditorBrowsableState.Never)]
public ref struct DebugLogText
{
    private DefaultInterpolatedStringHandler _text;

    public DebugLogText(int literalLength, int formattedCount, out bool isEnabled)
    {
        isEnabled = JmoLogger.IsEnabled(LogLevel.Debug);
        IsEnabled = isEnabled;
        _text = isEnabled ? new DefaultInterpolatedStringHandler(literalLength, formattedCount) : default;
    }

    internal bool IsEnabled { get; }

    public void AppendLiteral(string value) => _text.AppendLiteral(value);

    public void AppendFormatted<T>(T value) => _text.AppendFormatted(value);

    public void AppendFormatted<T>(T value, string? format) => _text.AppendFormatted(value, format);

    public void AppendFormatted<T>(T value, int alignment) => _text.AppendFormatted(value, alignment);

    public void AppendFormatted<T>(T value, int alignment, string? format) =>
        _text.AppendFormatted(value, alignment, format);

    public void AppendFormatted(ReadOnlySpan<char> value, int alignment = 0, string? format = null) =>
        _text.AppendFormatted(value, alignment, format);

    internal string ToStringAndClear() => _text.ToStringAndClear();
}
