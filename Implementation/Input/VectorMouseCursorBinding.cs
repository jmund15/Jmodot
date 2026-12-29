namespace Jmodot.Implementation.Input;

using Core.Input;
using Shared;

[GlobalClass, Tool]
public partial class VectorMouseCursorBinding : VectorBindingBase
{
    private bool _reportedNoBody;

    /// <summary>
    /// The cursor's offset from <paramref name="entity"/>, which must be a <see cref="Node3D"/>. Anything else reads
    /// zero and is reported as an error the first time.
    /// </summary>
    public override Vector2 GetVectorInput(Node entity)
    {
        if (entity is not Node3D body || !GodotObject.IsInstanceValid(body))
        {
            if (!_reportedNoBody) { JmoLogger.Error(this, "VectorMouseCursorBinding needs a Node3D body to measure the cursor from, so it reads nothing."); }
            _reportedNoBody = true;
            return Vector2.Zero;
        }

        if (!ViewportUtils.TryGetMouseWorldPosition3D(out var mousePos))
        {
            return Vector2.Zero;
        }

        // Return the un-normalized local-XZ offset so the vector's length carries
        // cursor distance (in world units). Direction-only consumers must call
        // .Normalized() themselves; lob-aim-style consumers query IntentData's
        // VectorSemantic and interpret magnitude as a positional offset.
        var localMousePos = body.ToLocal(mousePos);
        return new Vector2(localMousePos.X, localMousePos.Z);
    }

    public override VectorInputSemantic Semantic => VectorInputSemantic.PositionalOffset;
}
