using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary>
/// Keeps vanilla generators off the road: no trees or patches near it, and no structures, ponds, hot springs, rivulets or
/// worldgen creatures in the chunks it crosses. Vanilla asks per position (trees, patches, rivulets) or per chunk centre.
/// </summary>
public sealed class TrackGenGuards : IBlockPatchModifier, IStructureProvider
{
    private readonly TrackPath track;
    private readonly TrackLocation location = new();

    public TrackGenGuards(TrackPath track)
    {
        this.track = track;
    }

    public bool PreventPlacementAt(int x, int z, int category) => IsNearTrack(x, z, TreeGuard);

    /// <summary>
    /// Vanilla only asks <see cref="PreventPlacementAt"/> (patches, shrubs and trees alike) in chunks this returns true for,
    /// so every chunk that comes near the track is flagged.
    /// </summary>
    public bool PreventPlacementBroadlyAt(int chunkX, int chunkZ) =>
        IsNearTrack(chunkX * 32 + 16, chunkZ * 32 + 16, TreeGuard + TrackTerrainGen.ChunkReach);

    public BlockPatchConfig? GetPatchProviderAt(int chunkX, int chunkZ, ref EnumHandling handling) => null;

    public IStructureLocation? GetBlockingStructureAt(int x, int z, int category)
    {
        // Structures are kept off the road by PreventSchematic: GenStructures looks a blocking location's code up among
        // the story structures, which do not exist without lore content.
        double guard;
        if (category == ModStdWorldGen.PondsHashCode || category == ModStdWorldGen.HotSpringsHashCode)
        {
            guard = PondGuard;
        }
        else if (category == ModStdWorldGen.RivuletsHashCode)
        {
            guard = RivuletGuard;
        }
        else if (category == ModStdWorldGen.CreaturesHashCode)
        {
            guard = CreatureGuard;
        }
        else
        {
            // Caves, stalagmites and story structures may stay: the terrain pass seals the deck anyway.
            return null;
        }

        return IsNearTrack(x, z, guard) ? location : null;
    }

    /// <summary> GenStructures.OnPreventSchematicPlaceAt: no ruin, village house or other schematic overlaps the corridor. </summary>
    public bool PreventSchematic(IBlockAccessor blockAccessor, BlockPos pos, Cuboidi location, string locationCode)
    {
        // Corners, edge midpoints and the centre of the footprint; a footprint straddling the centre line has offsets of
        // both signs even when every sample is beside the road.
        int sign = 0;
        for (int i = 0; i < 9; i++)
        {
            double x = location.X1 + (location.X2 - location.X1) * (i % 3) / 2.0;
            double z = location.Z1 + (location.Z2 - location.Z1) * (i / 3) / 2.0;
            (double s, double l) = track.Project(x, z);
            if (s < GateStart - StructureGuard)
            {
                continue;
            }

            if (Math.Abs(l) <= CutOuter + 8)
            {
                return true;
            }

            int side = Math.Sign(l);
            if (sign != 0 && side != sign)
            {
                return true;
            }

            sign = side;
        }

        return false;
    }

    private bool IsNearTrack(int x, int z, double guard)
    {
        (double s, double l) = track.Project(x + 0.5, z + 0.5);
        return s >= GateStart - guard && Math.Abs(l) <= guard;
    }

    private sealed class TrackLocation : IStructureLocation
    {
        public string Code => "vintagesurfers-track";

        public Cuboidi Location { get; } = new(0, 0, 0, 0, 0, 0);
    }
}
