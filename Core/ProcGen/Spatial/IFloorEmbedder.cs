namespace Jmodot.Core.ProcGen.Spatial;

using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;

/// <summary>
///     Gives the rooms of a floor graph their cells and doorways. The floor pipeline uses <see cref="BeginSession" />
///     only. An implementation draws nothing at random: the same graph and settings give the same layout.
/// </summary>
public interface IFloorEmbedder
{
    /// <summary>Lays out a graph that is already finished.</summary>
    FloorEmbedResult Embed(
        IFloorGraph topology,
        GeometryEnvelope envelope,
        EmbedderSettings settings,
        ConnectorRules rules);

    /// <summary>
    ///     Opens the layout of one floor, with nothing laid: the generator lays the main path, then each further part as
    ///     it draws it, and the pipeline takes the final layout from it. A part with no place is drawn again, which costs
    ///     less than drawing the whole floor again.
    /// </summary>
    IFloorLayoutSession BeginSession(
        GeometryEnvelope envelope,
        EmbedderSettings settings,
        ConnectorRules rules);
}
