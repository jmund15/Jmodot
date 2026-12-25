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
///     single-attempt topology generator; the finished topology passes the pre-embed gates; the
///     embedder runs; embed failure re-rolls topology with the next attempt index. The embedder is
///     deterministic, so re-running it on identical topology cannot change anything — the outer
///     topology re-roll is the only retry that can.
///     <para>
///         Fail-fast exceptions to the re-roll rule (seed-independent failures never consume the
///         budget): config errors throw at entry; <see cref="ViolationKind.PinUnsatisfiable" />
///         returns immediately; <see cref="EmbedFailureCause.ClosureParity" /> against a
///         parity-UNIFORM pool returns immediately (every re-roll re-draws templates from the same
///         parity class — design-se §4's parity-conditional semantics). A cause becomes a
///         <see cref="Violation" /> only through <see cref="EmbedFailureMapping" />.
///     </para>
/// </summary>
public static class FloorPipeline
{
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

        // Checked once: an attempt draws from a config that cannot make a floor the same way every time.
        IReadOnlyList<string> faults = FloorSetup.FaultsOf(config);
        if (faults.Count > 0)
        {
            throw new ResourceConfigurationException(
                $"This floor config cannot be used:\n- {string.Join("\n- ", faults)}", (object)config);
        }

        embedder ??= new GridFloorEmbedder();

        ConnectorRules connectorRules = config.AlternateRoutes?.ConnectorRules ?? default;
        bool parityUniform = PoolIsParityUniform(config.PlaceableRooms(), connectorRules);

        IReadOnlyList<Violation> lastViolations = new List<Violation>
        {
            new(ViolationKind.SpineInfeasible, Severity.Fatal, "No floor attempt produced a topology."),
        };

        // Progressive-embed mode: the generator receives a factory that opens an embedder session over
        // the laid spine, validating each decoration against the grid before commit. The closure hands
        // the produced session back so this loop can emit the final layout (BuildResult) instead of a
        // fresh holistic Embed. Reset per attempt so a pre-spine failure never reuses a stale session.
        ILayoutAdvisor? sessionAdvisor = null;
        Func<IFloorGraph, ILayoutAdvisor>? advisorFactory = settings.UseProgressiveEmbed
            ? backbone => sessionAdvisor = embedder.BeginSession(backbone, envelope, settings.Embedder, connectorRules)
            : null;

        for (int attempt = 0; attempt < settings.MaxFloorAttempts; attempt++)
        {
            sessionAdvisor = null;
            int floorSeed = SeedManager.DeriveChild(seedRoot, "floor", attempt);
            var stage1 = GraphGenerator.GenerateSingle(config, floorSeed, rngFactory, advisorFactory);
            if (!stage1.Succeeded)
            {
                if (stage1.Violations.Any(v => v.Reason == ViolationKind.PinUnsatisfiable))
                {
                    return FloorGenerationResult.Failure(attempt + 1, stage1.Violations, settings.UseProgressiveEmbed);
                }

                lastViolations = stage1.Violations;
                continue;
            }

            IFloorGraph topology = stage1.Graph!;
            if (!PreEmbedGates.Check(topology, envelope, out EmbedFailureCause gateCause, out StringName? gateNode))
            {
                lastViolations = Append(stage1.Violations, EmbedFailureMapping.ToViolation(gateCause, gateNode));
                continue;
            }

            // Advisor mode emits from the frozen poses it accumulated while the generator validated each
            // decoration; otherwise run the classic holistic embed. Both yield the same result shape.
            FloorEmbedResult embed = sessionAdvisor != null
                ? sessionAdvisor.BuildResult(topology)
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
