namespace Jmodot.Core.ProcGen.Spatial;

using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     Stage-2 seam of the two-stage floor pipeline (design-se §1/§4): consumes a finished, immutable
///     stage-1 topology and produces integer-grid cell placements + doorway poses. Implementations
///     are RNG-FREE deterministic searches — identical topology + config must yield an identical
///     embedding; randomness, if ever wanted, enters as injected rolls, never embedder-local helpers.
/// </summary>
public interface IFloorEmbedder
{
    FloorEmbedResult Embed(
        IFloorGraph topology,
        GeometryEnvelope envelope,
        EmbedderSettings settings,
        ConnectorRules rules);

    /// <summary>
    ///     Opens the layout of one floor, with nothing laid: the generator lays the main path, then each further part as
    ///     it draws it, and the pipeline takes the final layout from it. A part with no place is drawn again, which costs
    ///     less than drawing the whole floor again after <see cref="Embed" /> misses.
    /// </summary>
    IFloorLayoutSession BeginSession(
        GeometryEnvelope envelope,
        EmbedderSettings settings,
        ConnectorRules rules);
}
