namespace Jmodot.Implementation.Visual.Sprite;

using Jmodot.Implementation.Shared;
using Core.Visual.Sprite;
using Godot;
using Jmodot.Implementation.Visual.Animation.Sprite;
using Tools.Visual.Sprite;

/// <summary>
/// A concrete implementation of ISpriteComponent using Godot's built-in Sprite3D node.
/// </summary>
[GlobalClass, Tool]
public partial class Sprite3DComponent : Sprite3D, ISpriteComponent
{
    public float GetSpriteHeight() => SpriteFrameRect.Of(this).DrawnSize.Y * PixelSize * Scale.Y;
    public float GetWorldHeight() => GetSpriteHeight();
    public float GetSpriteHalfHeight() => GetSpriteHeight() / 2f;
    public float GetSpriteWidth() => SpriteFrameRect.Of(this).DrawnSize.X * PixelSize * Scale.X;
    public float GetWorldWidth() => GetSpriteWidth();

    public Node GetUnderlyingNode() => this;

    // --- Editor Generation Logic ---
#if TOOLS
    /// <summary>The AnimationPlayer that receives the generated clips.</summary>
    [ExportGroup("Animation Generator")]
    [Export(PropertyHint.NodePathToEditedNode)]
    public AnimationPlayer? TargetPlayer { get; set; }

    /// <summary>The name ending for each sheet row. Empty means the sheet has one direction.</summary>
    [Export]
    public AnimationDirectionSuffixes? DirectionSuffixes { get; set; }

    private System.Collections.Generic.List<string> RowSuffixes
        => DirectionSuffixes?.DirectionSuffixes ?? new() { "" };

    /// <summary>Width and height of one frame in the sheet, in pixels. The sheet's size must divide by it.</summary>
    [Export] public Vector2I FrameSize { get; set; } = new(16, 16);
    private readonly Vector2I AllRange = new(-1, -1);
    /// <summary>First and last column of the sheet to use, counting from 0. -1, -1 uses all.</summary>
    [Export] public Vector2I ColumnsToUse { get; set; } = new(-1, -1);
    /// <summary>First and last row of the sheet to use, counting from 0. -1, -1 uses all.</summary>
    [Export] public Vector2I RowsToUse { get; set; } = new(-1, -1);
    /// <summary>The clip name each row's direction is added to, such as run.</summary>
    [Export] public string BaseAnimationName { get; set; } = "";

    /// <summary>The text between the clip name and the direction, as in run_down.</summary>
    [Export] public string SeparationSuffix { get; set; } = "_";

    /// <summary>Playback speed of the generated clips, in frames per second.</summary>
    [Export(PropertyHint.Range, "1, 60, 1")]
    public int FramesPerSecond { get; set; } = 12;

    /// <summary>On: the generated clips repeat. Off: they play once.</summary>
    [Export]
    public bool LoopAnimations { get; set; } = false;

    /// <summary>On: a clip that already exists gets this sprite added to it, so several sprites play together.</summary>
    [Export]
    public bool AppendToExisting { get; set; } = false;

    /// <summary>The animation library the clips go into. Empty is the default library.</summary>
    [Export]
    public string TargetLibraryName { get; set; } = ""; // Empty string = Default/Global library

    // Assuming you have the ExportToolButton addon or infrastructure.
    // If not, standard Godot 4 requires an InspectorPlugin to render this Callable as a button,
    // or you can use a boolean toggle: [Export] public bool Generate { set { if(value) GenerateAnimations(); } }
    [ExportToolButton("Generate Animations")]
    public Callable GenerateButton => Callable.From(GenerateAnimations);

    private void GenerateAnimations()
    {
        if (!ValidateConfig(out int cols, out int rows)) { return; }

        // 1. Configure the Sprite3D properties to match the grid
        this.Hframes = cols;
        this.Vframes = rows;
        this.FrameCoords = new Vector2I(0, 0);
        GD.Print($"[Sprite3DComponent] Updated Sprite HFrames to {cols}, VFrames to {rows}.");

        // 2. Get or Create Library
        AnimationLibrary library;
        if (TargetPlayer.HasAnimationLibrary(TargetLibraryName))
        {
            library = TargetPlayer.GetAnimationLibrary(TargetLibraryName);
        }
        else
        {
            library = new AnimationLibrary();
            TargetPlayer.AddAnimationLibrary(TargetLibraryName, library);
            GD.Print($"[Sprite3DComponent] Created new AnimationLibrary: '{TargetLibraryName}'");
        }

        // 3. Pre-compute shared values
        float frameDuration = 1.0f / FramesPerSecond;

        int colStart = 0;
        int colEnd = cols;
        if (ColumnsToUse != AllRange)
        {
            colStart = Mathf.Max(0, ColumnsToUse.X);
            colEnd = ColumnsToUse.Y + 1; // inclusive
        }

        int rowStart = 0;
        int rowEnd = rows;
        if (RowsToUse != AllRange)
        {
            rowStart = Mathf.Max(0, RowsToUse.X);
            rowEnd = RowsToUse.Y + 1; // inclusive
        }

        Node animationRoot = TargetPlayer.GetNode(TargetPlayer.RootNode);
        if (animationRoot == null)
        {
            GD.PrintErr("[Sprite3DComponent] Could not find the AnimationPlayer's Root Node.");
            return;
        }
        string spritePath = animationRoot.GetPathTo(this);
        string fullTrackPath = $"{spritePath}:frame_coords";

        // 4. Generate Animations per row
        int suffixIndex = 0;
        for (int row = rowStart; row < rowEnd; row++)
        {
            string directionName = RowSuffixes.Count > suffixIndex
                ? RowSuffixes[suffixIndex]
                : $"dir{suffixIndex}";

            string finalAnimName = DirectionalClipResolver.BuildFinalName(
                new StringName(BaseAnimationName), directionName, SeparationSuffix).ToString();
            bool animExists = library.HasAnimation(finalAnimName);

            if (animExists && AppendToExisting)
            {
                // --- APPEND MODE: Add track to existing animation ---
                Animation existingAnim = library.GetAnimation(finalAnimName);

                // Safety: prevent duplicate track insertion
                bool duplicateFound = false;
                for (int t = 0; t < existingAnim.GetTrackCount(); t++)
                {
                    if (existingAnim.TrackGetPath(t) == fullTrackPath)
                    {
                        GD.PrintErr($"[Sprite3DComponent] SKIP '{finalAnimName}': Track '{fullTrackPath}' already exists. Remove it first or use Override mode.");
                        duplicateFound = true;
                        break;
                    }
                }
                if (duplicateFound) { continue; }

                AddFrameCoordsTrack(existingAnim, spritePath, row, colStart, colEnd, frameDuration);

                // Grow animation length if the new track is longer
                float newLength = frameDuration * (colEnd - colStart);
                if (newLength > existingAnim.Length)
                {
                    existingAnim.Length = newLength;
                }

                GD.Print($"[Sprite3DComponent] APPENDED track to '{finalAnimName}' for '{spritePath}'");
            }
            else
            {
                // --- CREATE / OVERRIDE MODE ---
                if (animExists)
                {
                    library.RemoveAnimation(finalAnimName);
                }

                var anim = new Animation();
                anim.LoopMode = LoopAnimations ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
                anim.Length = frameDuration * (colEnd - colStart);
                anim.Step = frameDuration;

                AddFrameCoordsTrack(anim, spritePath, row, colStart, colEnd, frameDuration);

                library.AddAnimation(finalAnimName, anim);
                GD.Print($"[Sprite3DComponent] Generated Animation: {finalAnimName} ({colEnd - colStart} frames)");
            }
            suffixIndex++;
        }

        // Notify Editor that things changed (so Ctrl+S works)
        NotifyPropertyListChanged();
        GD.Print("[Sprite3DComponent] Generation Complete.");
    }

    private void AddFrameCoordsTrack(Animation anim, string spritePath, int row, int colStart, int colEnd, float frameDuration)
    {
        int trackIdx = anim.AddTrack(Animation.TrackType.Value);
        anim.TrackSetPath(trackIdx, $"{spritePath}:frame_coords");
        anim.TrackSetInterpolationType(trackIdx, Animation.InterpolationType.Nearest);

        int frameCount = 0;
        for (int col = colStart; col < colEnd; col++)
        {
            var coordValue = new Vector2I(col, row);
            anim.TrackInsertKey(trackIdx, frameCount * frameDuration, coordValue);
            frameCount++;
        }
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(TargetPlayer))]
    private bool ValidateConfig(out int cols, out int rows)
    {
        cols = 0;
        rows = 0;

        if (Texture == null)
        {
            GD.PrintErr("[Sprite3DComponent] No Texture assigned.");
            return false;
        }

        if (TargetPlayer == null)
        {
            GD.PrintErr("[Sprite3DComponent] No Target AnimationPlayer assigned.");
            return false;
        }

        if (FrameSize.X <= 0 || FrameSize.Y <= 0)
        {
            GD.PrintErr("[Sprite3DComponent] Invalid Frame Size.");
            return false;
        }

        int texW = Texture.GetWidth();
        int texH = Texture.GetHeight();

        if (texW % FrameSize.X != 0 || texH % FrameSize.Y != 0)
        {
            GD.PrintErr($"[Sprite3DComponent] Texture size ({texW}x{texH}) is not divisible by Frame Size ({FrameSize.X}x{FrameSize.Y}). Check dimensions.");
            return false;
        }

        cols = texW / FrameSize.X;
        rows = texH / FrameSize.Y;

        int effectiveRows = RowsToUse != AllRange
            ? (RowsToUse.Y - Mathf.Max(0, RowsToUse.X) + 1)
            : rows;

        if (effectiveRows != RowSuffixes.Count)
        {
            GD.PrintErr($"[Sprite3DComponent] Mismatch: {effectiveRows} rows to generate, but Direction Suffixes names {RowSuffixes.Count}.");
            return false;
        }

        return true;
    }
#endif

    public override string[] _GetConfigurationWarnings() => ConfigWarnings.SetupFaults(this);
}
