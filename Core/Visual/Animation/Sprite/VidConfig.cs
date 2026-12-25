namespace Jmodot.Core.Visual.Animation.Sprite;

using Jmodot.Core.Shared.Attributes;

[GlobalClass, Tool]
public partial class VidConfig : Resource
{
    /// <summary>Which slot on the character the item goes into.</summary>
    [Export, RequiredExport] public SlotKey Key { get; private set; } = null!;

    /// <summary>
    /// If null, that indicates to Unequip!
    /// </summary>
    [Export] public VisualItemData? VidToEquip { get; private set; }
}
