namespace Jmodot.Core.ProcGen;

using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;

/// <summary>What an embedder opens for one floor and the pipeline holds. The generator sees only the part it inherits.</summary>
public interface IFloorLayoutSession : ILayoutSession
{
    /// <summary>The layout of the whole floor: laid rooms keep their places, and any other is placed now.</summary>
    FloorEmbedResult Finish(IFloorGraph graph);
}
