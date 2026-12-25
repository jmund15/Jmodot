namespace Jmodot.Implementation.Visual.WorldUi;

/// <summary>How world UI draws against the world around it.</summary>
public enum WorldUiDepthMode
{
    /// <summary>Depth-tested with the world: the art and the world occlude the prompt.</summary>
    SortedWithWorld,

    /// <summary>Drawn over the world at <see cref="WorldUiStyle.OnTopRenderPriority"/>, with no depth test.</summary>
    AlwaysOnTop,
}

/// <summary>One prompt's depth choice: take its style's <see cref="WorldUiStyle.DepthMode"/>, or override it.</summary>
public enum WorldUiPromptDepth
{
    /// <summary>The depth mode the prompt's style authors.</summary>
    FromStyle,

    /// <summary><see cref="WorldUiDepthMode.SortedWithWorld"/>, whatever the style authors.</summary>
    SortedWithWorld,

    /// <summary><see cref="WorldUiDepthMode.AlwaysOnTop"/>, whatever the style authors.</summary>
    AlwaysOnTop,
}

/// <summary>What a <see cref="WorldUiDepthMode"/> means on a drawn node.</summary>
public static class WorldUiDepthModeExtensions
{
    /// <summary>Whether a node drawn in this mode skips the depth test.</summary>
    public static bool NoDepthTest(this WorldUiDepthMode mode) => mode == WorldUiDepthMode.AlwaysOnTop;

    /// <summary>The render priority of a node drawn in this mode: <see cref="WorldUiStyle.OnTopRenderPriority"/> when on top, else 0.</summary>
    public static int RenderPriority(this WorldUiDepthMode mode) => mode.NoDepthTest() ? WorldUiStyle.OnTopRenderPriority : 0;
}
