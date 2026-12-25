namespace Jmodot.Core.Visual.DestroyStrategies;

[GlobalClass, Tool]
public partial class FreeDestroyStrategy : DestroyStrategy
{
    public override void Destroy(Node3D node, System.Action onFinished)
    {
        onFinished?.Invoke();
        node.QueueFree();
    }
}
