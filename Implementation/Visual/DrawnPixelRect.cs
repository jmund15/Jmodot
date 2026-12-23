namespace Jmodot.Implementation.Visual;

using System.Collections.Generic;
using Godot;
using Jmodot.Implementation.Shared;

/// <summary>
/// The rectangle of a texture region that holds visible pixels. A texture's image is read and
/// decompressed once, on first touch, and every later rect of that texture is answered from that one
/// image, so callers may ask every frame.
/// </summary>
/// <remarks>
/// Results are cached per texture instance for the life of the process. Decompressing a VRAM-compressed
/// texture costs tens of milliseconds, which is why the answer is never recomputed. The editor caches nothing, because
/// an artist can repaint a texture while it is open.
/// </remarks>
public static class DrawnPixelRect
{
    private sealed class TextureEntry
    {
        public Image? Image;
        /// <summary>The visible pixels per region asked about; null for a region that has none.</summary>
        public readonly Dictionary<Rect2I, Rect2?> Rects = new();
    }

    private static readonly Dictionary<ulong, TextureEntry> Entries = new();

    /// <summary>
    /// The sub-rect of <paramref name="sourceRect"/> that holds non-transparent pixels, in source pixels.
    /// Returns <paramref name="sourceRect"/> itself when that region is fully transparent (never an empty
    /// rect), and when the texture's image cannot be read, which also warns once per texture.
    /// </summary>
    /// <param name="texture">The texture whose pixels are sampled, not an <see cref="AtlasTexture"/> wrapper.</param>
    /// <param name="sourceRect">The region of the texture to examine, in texture pixels.</param>
    public static Rect2 Of(Texture2D texture, Rect2I sourceRect)
        => TryOf(texture, sourceRect, out Rect2 drawn) ? drawn : new Rect2(sourceRect.Position, sourceRect.Size);

    /// <summary>
    /// <see cref="Of"/> for a caller that must tell a blank region from a full one: false when
    /// <paramref name="sourceRect"/> holds no visible pixel. A texture whose image cannot be read counts as fully drawn.
    /// </summary>
    public static bool TryOf(Texture2D texture, Rect2I sourceRect, out Rect2 drawn)
    {
        drawn = new Rect2(sourceRect.Position, sourceRect.Size);
        if (texture == null || !GodotObject.IsInstanceValid(texture)) { return true; }

        ulong id = texture.GetInstanceId();
        TextureEntry? entry = null;
        bool caches = !Engine.IsEditorHint();
        if (!caches || !Entries.TryGetValue(id, out entry))
        {
            entry = new TextureEntry { Image = ReadImage(texture) };
            if (caches) { Entries[id] = entry; }
        }

        if (entry.Image == null) { return true; }
        if (!entry.Rects.TryGetValue(sourceRect, out Rect2? visible))
        {
            visible = Trim(entry.Image, sourceRect);
            entry.Rects[sourceRect] = visible;
        }

        drawn = visible ?? drawn;
        return visible != null;
    }

    /// <summary>
    /// <paramref name="texture"/> cut down to its visible pixels, so art drawn small inside a large frame can be sized by what
    /// it shows. An <see cref="AtlasTexture"/> is cut inside its own region. Returns <paramref name="texture"/> itself when it
    /// already fills its frame, is blank, or cannot be read.
    /// </summary>
    public static Texture2D Trimmed(Texture2D texture)
    {
        Texture2D source = texture;
        var frame = new Rect2(Vector2.Zero, texture.GetSize());
        if (texture is AtlasTexture { Atlas: { } atlas } region)
        {
            source = atlas;
            frame = new Rect2(region.Region.Position, region.Region.HasArea() ? region.Region.Size : atlas.GetSize());
        }

        return TryOf(source, new Rect2I((Vector2I)frame.Position, (Vector2I)frame.Size), out Rect2 drawn) && drawn != frame
            ? new AtlasTexture { Atlas = source, Region = drawn }
            : texture;
    }

    private static Image? ReadImage(Texture2D texture)
    {
#if TOOLS
        ImageReadCountForTest++;
#endif
        Image? image = texture.GetImage();
        if (image == null)
        {
            JmoLogger.Warning(texture, "DrawnPixelRect: the texture's image is unreadable, so its art is measured by its whole frame.");
            return null;
        }

        if (image.IsCompressed()) { image.Decompress(); }
        return image;
    }

    private static Rect2? Trim(Image image, Rect2I sourceRect)
    {
        Rect2I inside = sourceRect.Intersection(new Rect2I(Vector2I.Zero, image.GetSize()));
        if (inside.Size.X <= 0 || inside.Size.Y <= 0) { return null; }

        Rect2I used = image.GetRegion(inside).GetUsedRect();
        if (used.Size.X <= 0 || used.Size.Y <= 0) { return null; }

        return new Rect2(inside.Position + used.Position, used.Size);
    }

#if TOOLS
    #region Test Helpers

    internal static int ImageReadCountForTest { get; private set; }

    #endregion
#endif
}
