#region

using Godot.Collections;
using Jmodot.Implementation.Custom.AnimationAutomation;

#endregion

[GlobalClass]
[Tool]
public partial class AAAParameters : Resource
{
    /// <summary>Height in pixels of one frame row, for each sprite type.</summary>
    [Export]
    public Dictionary<SpriteType, int> SpriteTypePixelMap { get; private set; }
        = new()
        {
            { SpriteType.Monster, 32 },
            { SpriteType.Critter, 10 }
        };

    /// <summary>The scene file the animation builder writes its result to.</summary>
    [Export(PropertyHint.SaveFile, "*.tscn")]
    public string SavePath { get; private set; }

    /// <summary>Which kind of sprite this is; picks the frame height from the list above.</summary>
    [Export] public SpriteType SpriteType { get; private set; }
}
