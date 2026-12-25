namespace Jmodot.Implementation.ProcGen;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.ProcGen;
using Jmodot.Core.ProcGen.Graph;
using Jmodot.Core.ProcGen.Spatial;
using Jmodot.Core.Shared;
using Jmodot.Implementation.ProcGen.Graph;
using Jmodot.Implementation.ProcGen.Spatial;
using Jmodot.Implementation.Shared;
using Jmodot.Implementation.Shared.GodotExceptions;

/// <summary>
///     The single Jmodot-side floor entry point (design-se §1) and the ONE re-roll owner: per
///     attempt, <c>SeedManager.DeriveChild(seedRoot, "floor", attempt)</c> feeds the internal
///     single-attempt topology generator. <see cref="GenerateGraph" /> returns that topology as it is, for a game with its
///     own layout. In <see cref="Generate" /> the finished topology passes the pre-embed gates; the
///     embedder runs; embed failure re-rolls topology with the next attempt index. The embedder is
///     deterministic, so re-running it on identical topology cannot change anything — the outer
///     topology re-roll is the only retry that can.
///     <para>
///         Fail-fast exceptions to the re-roll rule (seed-independent failures never consume the
///         budget): config errors throw at entry; <see cref="EmbedFailureCause.ClosureParity" /> against a
///         parity-UNIFORM pool returns immediately (every re-roll re-draws templates from the same
///         parity class — design-se §4's parity-conditional semantics). A cause becomes a
///         <see cref="Violation" /> only through <see cref="EmbedFailureMapping" />.
///     </para>
/// </summary>
public static class FloorPipeline
{
    /// <summary>
    ///     The room graph alone, for a game that lays it out itself: no room or door needs a size. The setup check runs
    ///     once, then a failed draw is tried again with the next seed, up to <paramref name="maxAttempts" />. A result that
    ///     did not succeed carries the last draw's violations.
    /// </summary>
    public static GraphGenerationResult GenerateGraph(ISkeletonConfig config, int seedRoot, int maxAttempts = 16)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        ThrowOnSetupFaults(config, Array.Empty<string>());

        GraphGenerationResult result = default;
        for (int attempt = 0; attempt < maxAttempts && !result.Succeeded; attempt++)
        {
            result = GraphGenerator.GenerateSingle(config, AttemptSeed(seedRoot, attempt));
        }

        return result;
    }

    /// <summary>
    ///     A floor laid on the grid: every room and door needs a size. A config with a setup fault throws
    ///     <see cref="ResourceConfigurationException" /> with all of them; a result that did not succeed carries the last
    ///     attempt's violations.
    /// </summary>
    public static FloorGenerationResult Generate(
        ISkeletonConfig config,
        GeometryEnvelope envelope,
        int seedRoot,
        FloorPipelineSettings? settings = null,
        IFloorEmbedder? embedder = null,
        Func<int, IRng>? rngFactory = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(envelope);

        settings ??= new FloorPipelineSettings { Embedder = new EmbedderSettings() };
        settings.ValidateRequiredExports();
        if (settings.MaxFloorAttempts <= 0)
        {
            throw new ResourceConfigurationException(
                $"FloorPipelineSettings.MaxFloorAttempts must be positive; got {settings.MaxFloorAttempts}.", settings);
        }

        envelope.Validate();

        ThrowOnSetupFaults(config, FloorSetup.SizeFaultsOf(config));

        embedder ??= new GridFloorEmbedder();

        ConnectorRules connectorRules = config.AlternateRoutes?.ConnectorRules ?? default;
        bool parityUniform = PoolIsParityUniform(config.PlaceableRooms(), connectorRules);

        IReadOnlyList<Violation> lastViolations = new List<Violation>
        {
            new(ViolationKind.SpineInfeasible, Severity.Fatal, "No floor attempt produced a topology."),
        };

        for (int attempt = 0; attempt < settings.MaxFloorAttempts; attempt++)
        {
            // Progressive-embed mode lays each part on the grid as it is drawn; otherwise the finished graph is embedded.
            IFloorLayoutSession? session = settings.UseProgressiveEmbed
                ? embedder.BeginSession(envelope, settings.Embedder, connectorRules)
                : null;
            var stage1 = GraphGenerator.GenerateSingle(config, AttemptSeed(seedRoot, attempt), rngFactory, session);
            if (!stage1.Succeeded)
            {
                lastViolations = stage1.Violations;
                continue;
            }

            IFloorGraph topology = stage1.Graph!;
            if (!PreEmbedGates.Check(topology, envelope, out EmbedFailureCause gateCause, out StringName? gateNode))
            {
                lastViolations = Append(stage1.Violations, EmbedFailureMapping.ToViolation(gateCause, gateNode));
                continue;
            }

            FloorEmbedResult embed = session != null
                ? session.Finish(topology)
                : embedder.Embed(topology, envelope, settings.Embedder, connectorRules);
            if (!embed.Succeeded)
            {
                EmbedFailureCause cause = embed.FailureCause!.Value;
                lastViolations = Append(stage1.Violations, EmbedFailureMapping.ToViolation(cause, embed.FailingNodeId));
                if (cause == EmbedFailureCause.ClosureParity && parityUniform)
                {
                    return FloorGenerationResult.Failure(attempt + 1, lastViolations, settings.UseProgressiveEmbed);
                }

                continue;
            }

            FloorGraph published = GraphRebuilder.Rebuild(topology, embed.Doorways);
            return FloorGenerationResult.Success(
                published,
                embed.Layout,
                embed.Doorways,
                attempt + 1,
                stage1.Violations,
                embed.Connectors,
                settings.UseProgressiveEmbed);
        }

        return FloorGenerationResult.Failure(settings.MaxFloorAttempts, lastViolations, settings.UseProgressiveEmbed);
    }

    // Checked once per call: every attempt would fail the same way on a config that cannot make a floor.
    private static void ThrowOnSetupFaults(ISkeletonConfig config, IEnumerable<string> ofTheEntry)
    {
        List<string> faults = FloorSetup.FaultsOf(config).Concat(ofTheEntry).ToList();
        if (faults.Count > 0)
        {
            throw new ResourceConfigurationException(
                $"This floor config cannot be used:\n- {string.Join("\n- ", faults)}", (object)config);
        }
    }

    private static int AttemptSeed(int seedRoot, int attempt) => SeedManager.DeriveChild(seedRoot, "floor", attempt);

    // One class (or none) means ClosureParity is seed-independent: re-drawing templates can never change a cycle's joint
    // parity, nor whether a corridor may lift the parity rule from it, so retrying is provably futile.
    private static bool PoolIsParityUniform(IReadOnlyList<INodeTemplate> templatePool, ConnectorRules rules)
    {
        var descriptors = new HashSet<string>(StringComparer.Ordinal);
        foreach (INodeTemplate template in templatePool)
        {
            if (template is not ISpatialNodeTemplate spatial)
            {
                continue;
            }

            var spatialPorts = template.Ports.OfType<ISpatialPort>().ToList();
            bool takesCorridors = rules.Policy != ConnectorPolicy.AbutmentOnly &&
                                  spatialPorts.Any(spatial.CanRealizeConnectorAt);
            descriptors.Add($"{takesCorridors} {SpatialParity.DescriptorOf(spatial.FootprintCells, spatialPorts)}");
        }

        return descriptors.Count <= 1;
    }

    private static IReadOnlyList<Violation> Append(IReadOnlyList<Violation> warnings, Violation violation)
    {
        var combined = new List<Violation>(warnings.Count + 1);
        combined.AddRange(warnings);
        combined.Add(violation);
        return combined;
    }
}
