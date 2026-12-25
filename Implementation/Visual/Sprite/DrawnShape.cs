namespace Jmodot.Implementation.Visual.Sprite;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// The pixels a sprite's sheet or clip keeps drawn in at least half of its frames, so a swung limb or one odd frame moves
/// nothing. Positions are in pixels from the frame's middle, up positive, before any flip.
/// </summary>
public sealed class DrawnShape
{
    private const byte OpaqueAlpha = 128;

    /// <summary>Frames read from one clip, whose every frame can be a texture of its own.</summary>
    private const int MaxClipFrames = 8;

    private static readonly Dictionary<Key, DrawnShape?> Known = new();

    private readonly List<Vector2> _pixels = new();
    private readonly Dictionary<Vector2I, Vector2> _nearest = new();

    private DrawnShape() { }

#if TOOLS
    internal static int SheetsFetched { get; private set; }

    internal static void ForgetForTest() => Known.Clear();
#endif

    /// <summary>Size of one frame, in pixels.</summary>
    public Vector2 FrameSize { get; private init; }

    /// <summary>Drawn pixels in an average frame.</summary>
    public float PixelsPerFrame { get; private init; }

    /// <summary>The middle of the drawn pixels.</summary>
    public Vector2 Centre { get; private set; }

    /// <summary>Two standard deviations of the drawn pixels each way: the body's half size, thin tips left out.</summary>
    public Vector2 Reach { get; private set; }

    /// <summary>The shape <paramref name="sprite"/> draws now, or null when it has no texture whose pixels can be read.</summary>
    public static DrawnShape? Of(SpriteBase3D sprite)
        => Of(sprite, sprite is AnimatedSprite3D animated ? animated.Animation : null, new());

    /// <summary>
    /// Every shape <paramref name="sprite"/> can draw: one for a sheet, one for each of its clips. Reading pixels stalls
    /// the frame, so ask for this before the shapes are needed; a sheet its clips share is fetched once.
    /// </summary>
    public static IEnumerable<DrawnShape> AllOf(SpriteBase3D sprite)
    {
        var clips = sprite is AnimatedSprite3D { SpriteFrames: { } frames }
            ? Array.ConvertAll(frames.GetAnimationNames(), static name => (StringName?)name)
            : new StringName?[] { null };
        var sheets = new Dictionary<ulong, Sheet?>();
        foreach (var clip in clips)
        {
            if (Of(sprite, clip, sheets) is { } shape) { yield return shape; }
        }
    }

    private static DrawnShape? Of(SpriteBase3D sprite, StringName? clip, Dictionary<ulong, Sheet?> sheets)
    {
        var key = KeyOf(sprite, clip);
        if (key.Art == 0) { return null; }
        if (Known.TryGetValue(key, out var known)) { return known; }

        var shape = Read(FramesOf(sprite, clip), sheets);
        Known[key] = shape;
        return shape;
    }

    /// <summary>The drawn pixel nearest <paramref name="wanted"/>.</summary>
    public Vector2 NearestDrawn(Vector2 wanted)
    {
        var key = (Vector2I)wanted.Round();
        if (this._nearest.TryGetValue(key, out var known)) { return known; }

        var nearest = this._pixels[0];
        foreach (var pixel in this._pixels)
        {
            if (pixel.DistanceSquaredTo(wanted) < nearest.DistanceSquaredTo(wanted)) { nearest = pixel; }
        }

        this._nearest[key] = nearest;
        return nearest;
    }

    private readonly record struct Key(ulong Art, string Clip, int Columns, int Rows, Rect2 Region);

    private readonly record struct Frame(Texture2D Texture, Rect2I Pixels);

    private readonly record struct Sheet(byte[] Data, int Width, int Height);

    // A viewport's texture is a live picture, never the body's art.
    private static Key KeyOf(SpriteBase3D sprite, StringName? clip) => sprite switch
    {
        Sprite3D { Texture: { } texture } still when texture is not ViewportTexture => new Key(
            texture.GetInstanceId(), "", still.Hframes, still.Vframes, still.RegionEnabled ? still.RegionRect : default),
        AnimatedSprite3D { SpriteFrames: { } clips } when clip != null => new Key(
            clips.GetInstanceId(), clip.ToString(), 1, 1, default),
        _ => default,
    };

    private static List<Frame> FramesOf(SpriteBase3D sprite, StringName? clip)
    {
        var frames = new List<Frame>();
        switch (sprite)
        {
            case Sprite3D { Texture: { } texture } still:
                AddSheetFrames(frames, still, texture);
                break;
            case AnimatedSprite3D { SpriteFrames: { } clips } when clip != null && clips.HasAnimation(clip):
                AddClipFrames(frames, clips, clip);
                break;
        }

        return frames;
    }

    private static void AddSheetFrames(List<Frame> frames, Sprite3D sprite, Texture2D texture)
    {
        var (sheet, area) = Sampled(texture);
        if (sprite.RegionEnabled)
        {
            area = new Rect2I(area.Position + (Vector2I)sprite.RegionRect.Position, (Vector2I)sprite.RegionRect.Size);
        }

        var columns = Math.Max(1, sprite.Hframes);
        var rows = Math.Max(1, sprite.Vframes);
        var size = new Vector2I(area.Size.X / columns, area.Size.Y / rows);
        for (var i = 0; i < columns * rows; i++)
        {
            frames.Add(new Frame(sheet, new Rect2I(area.Position + (new Vector2I(i % columns, i / columns) * size), size)));
        }
    }

    private static void AddClipFrames(List<Frame> frames, SpriteFrames clips, StringName clip)
    {
        var count = clips.GetFrameCount(clip);
        var read = Math.Min(count, MaxClipFrames);
        for (var i = 0; i < read; i++)
        {
            if (clips.GetFrameTexture(clip, i * count / read) is not { } texture) { continue; }

            var (sheet, area) = Sampled(texture);
            frames.Add(new Frame(sheet, area));
        }
    }

    private static (Texture2D Texture, Rect2I Area) Sampled(Texture2D texture)
        => texture is AtlasTexture { Atlas: { } atlas } cut
            ? (atlas, new Rect2I((Vector2I)cut.Region.Position, (Vector2I)cut.Region.Size))
            : (texture, new Rect2I(Vector2I.Zero, (Vector2I)texture.GetSize()));

    private static DrawnShape? Read(List<Frame> frames, Dictionary<ulong, Sheet?> sheets)
    {
        var size = Vector2I.Zero;
        foreach (var frame in frames) { size = size.Max(frame.Pixels.Size); }
        if (size.X <= 0 || size.Y <= 0) { return null; }

        var timesDrawn = new int[size.X * size.Y];
        var drawnFrames = 0;
        long drawnPixels = 0;
        foreach (var frame in frames)
        {
            var id = frame.Texture.GetInstanceId();
            if (!sheets.TryGetValue(id, out var sheet)) { sheets[id] = sheet = ReadSheet(frame.Texture); }
            if (sheet == null) { continue; }

            var drawn = Count(sheet.Value, frame.Pixels, size, timesDrawn);
            drawnPixels += drawn;
            if (drawn > 0) { drawnFrames++; }
        }

        if (drawnFrames == 0) { return null; }

        var most = 0;
        foreach (var times in timesDrawn) { most = Math.Max(most, times); }

        var wanted = Math.Min(most, (drawnFrames + 1) / 2);
        var shape = new DrawnShape { FrameSize = size, PixelsPerFrame = (float)((double)drawnPixels / drawnFrames) };
        for (var i = 0; i < timesDrawn.Length; i++)
        {
            if (timesDrawn[i] < wanted) { continue; }

            shape._pixels.Add(new Vector2((i % size.X) + 0.5f - (size.X * 0.5f), (size.Y * 0.5f) - (i / size.X) - 0.5f));
        }

        shape.Measure();
        return shape;
    }

    private static int Count(Sheet sheet, Rect2I frame, Vector2I size, int[] timesDrawn)
    {
        var drawn = 0;
        var inset = (size - frame.Size) / 2;
        for (var y = 0; y < frame.Size.Y; y++)
        {
            for (var x = 0; x < frame.Size.X; x++)
            {
                var column = frame.Position.X + x;
                var row = frame.Position.Y + y;
                if (column < 0 || row < 0 || column >= sheet.Width || row >= sheet.Height) { continue; }
                if (sheet.Data[(((row * sheet.Width) + column) * 4) + 3] < OpaqueAlpha) { continue; }

                timesDrawn[((y + inset.Y) * size.X) + x + inset.X]++;
                drawn++;
            }
        }

        return drawn;
    }

    private void Measure()
    {
        double sumX = 0, sumY = 0, squareX = 0, squareY = 0;
        foreach (var pixel in this._pixels)
        {
            sumX += pixel.X;
            sumY += pixel.Y;
            squareX += pixel.X * pixel.X;
            squareY += pixel.Y * pixel.Y;
        }

        double count = this._pixels.Count;
        double middleX = sumX / count;
        double middleY = sumY / count;
        this.Centre = new Vector2((float)middleX, (float)middleY);
        this.Reach = new Vector2(
            2f * (float)Math.Sqrt(Math.Max(0, (squareX / count) - (middleX * middleX))),
            2f * (float)Math.Sqrt(Math.Max(0, (squareY / count) - (middleY * middleY))));
    }

    // An imported texture hands back a compressed, mipmapped image.
    private static Sheet? ReadSheet(Texture2D texture)
    {
#if TOOLS
        SheetsFetched++;
#endif
        var image = texture.GetImage();
        if (image == null || image.IsEmpty()) { return null; }
        if (image.IsCompressed() && image.Decompress() != Error.Ok) { return null; }
        if (image.HasMipmaps()) { image.ClearMipmaps(); }
        if (image.GetFormat() != Image.Format.Rgba8) { image.Convert(Image.Format.Rgba8); }
        return new Sheet(image.GetData(), image.GetWidth(), image.GetHeight());
    }
}
