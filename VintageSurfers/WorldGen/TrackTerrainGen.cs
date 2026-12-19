using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary>
/// Terrain pass, right before the soil layers are laid (GenBlockLayers 0.4): cuts the corridor through hills with a
/// retaining-wall step and a 2:1 slope, raises shallow embankments, and seals caves under the deck. Soil and grass then
/// grow over the new slopes like any other terrain. Deep drops and water are left for the viaduct of the surface pass.
/// </summary>
public sealed class TrackTerrainGen : ModSystem
{
    /// <summary> A chunk column reaches this far from its centre (16·√2) plus a margin. </summary>
    internal const double ChunkReach = 24;

    private TrackPath? track;

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    public override double ExecuteOrder() => 0.39;

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        var mod = api.ModLoader.GetModSystem<VintageSurfersModSystem>()!;
        api.Event.InitWorldGenerator(() => track = mod.Track, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumn, EnumWorldGenPass.Terrain, "standard");
    }

    private void OnChunkColumn(IChunkColumnGenerateRequest request)
    {
        TrackPath? path = track;
        if (path == null)
        {
            return;
        }

        int baseX = request.ChunkX * 32;
        int baseZ = request.ChunkZ * 32;
        (double centerS, double centerL) = path.Project(baseX + 16.5, baseZ + 16.5);
        if (centerS < GateStart - ChunkReach || Math.Abs(centerL) > CutOuter + ChunkReach)
        {
            return;
        }

        var column = new ChunkColumn(request.Chunks);
        IMapChunk map = column.MapChunk;
        ushort[] terrain = map.WorldGenTerrainHeightMap;
        ushort[] rain = map.RainHeightMap;
        int deck = path.DeckY;
        if (deck + RetainingWallHeight + 2 >= column.Height)
        {
            return;
        }

        double rowHint = centerS - 16;
        for (int lz = 0; lz < 32; lz++)
        {
            double hint = rowHint;
            for (int lx = 0; lx < 32; lx++)
            {
                (double s, double l) = path.Project(baseX + lx + 0.5, baseZ + lz + 0.5, hint);
                hint = s;
                if (lx == 0)
                {
                    rowHint = s;
                }

                double distance = Math.Abs(l);
                if (TrackProfile.ZoneAt(s, distance) == TrackProfile.Zone.Outside)
                {
                    continue;
                }

                int index = lz * 32 + lx;
                int ground = terrain[index];
                int top = Math.Max(ground, rain[index]);
                int newTop = distance <= RoadHalfWidth
                    ? CarveRoad(column, lx, lz, deck, ground, top)
                    : CarveSide(column, lx, lz, deck, distance, ground, top);
                terrain[index] = rain[index] = (ushort)newTop;
            }
        }
    }

    /// <returns> The new top solid Y of the column. </returns>
    private static int CarveRoad(ChunkColumn column, int lx, int lz, int deck, int ground, int top)
    {
        for (int y = deck + 1; y <= top; y++)
        {
            column.Clear(lx, y, lz);
        }

        if (ground >= deck)
        {
            // In a cut: keep the column's own stone and seal caves right under the deck.
            int fill = FillBlock(column, lx, lz, Math.Min(ground, deck));
            for (int y = deck - 3; y <= deck; y++)
            {
                if (column.Get(lx, y, lz) == 0)
                {
                    column.Set(lx, y, lz, fill);
                }
            }

            return deck;
        }

        bool water = column.HasFluid(lx, ground + 1, lz);
        if (TrackProfile.IsBridge(deck, ground, water))
        {
            return ground;
        }

        int embankment = FillBlock(column, lx, lz, ground);
        for (int y = ground + 1; y <= deck; y++)
        {
            column.Set(lx, y, lz, embankment);
        }

        return deck;
    }

    private static int CarveSide(ChunkColumn column, int lx, int lz, int deck, double distance, int ground, int top)
    {
        int clearFrom = TrackProfile.CutClearFrom(deck, distance);
        if (top >= clearFrom)
        {
            for (int y = clearFrom; y <= top; y++)
            {
                column.Clear(lx, y, lz);
            }

            return Math.Min(ground, clearFrom - 1);
        }

        if (ground >= deck || deck - ground > EmbankmentMaxDepth + 2 || column.HasFluid(lx, ground + 1, lz))
        {
            return ground;
        }

        // Embankment slope beside a shallow fill.
        int fillTop = TrackProfile.EmbankmentTop(deck, distance);
        if (fillTop <= ground)
        {
            return ground;
        }

        int fill = FillBlock(column, lx, lz, ground);
        for (int y = ground + 1; y <= fillTop; y++)
        {
            column.Set(lx, y, lz, fill);
        }

        return fillTop;
    }

    /// <summary> The first solid block at or below a Y: the column's own rock at this stage of generation. </summary>
    private static int FillBlock(ChunkColumn column, int lx, int lz, int fromY)
    {
        for (int y = fromY; y > fromY - 64 && y > 2; y--)
        {
            int id = column.Get(lx, y, lz);
            if (id != 0)
            {
                return id;
            }
        }

        // Deep under a cave or a lake: the rock just above the mantle.
        return column.Get(lx, 2, lz);
    }
}
