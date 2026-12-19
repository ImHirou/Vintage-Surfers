using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary>
/// Vegetation pass, after the vanilla trees and patches (0.5) and before rivulets and sunlight (0.9, 0.95):
/// paves the road with lanes, sleepers, borders and parapets, lines cuts with a retaining wall, builds the viaduct deck and
/// its pillars, the lobby plaza and the gate. Everything is built from the local rock. Anything that grew on the road since
/// the terrain pass is cleared.
/// </summary>
public sealed class TrackSurfaceGen : ModSystem
{
    /// <summary> Clearance kept free above the deck on the road, for trees that grew there before this pass. </summary>
    private const int Clearance = 48;
    private const int GateHeight = 7;

    private TrackPath? track;
    private TrackMaterials? materials;

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    public override double ExecuteOrder() => 0.6;

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        var mod = api.ModLoader.GetModSystem<VintageSurfersModSystem>()!;
        api.Event.InitWorldGenerator(() =>
        {
            track = mod.Track;
            materials = new TrackMaterials(api.World);
            var guards = new TrackGenGuards(track);
            api.ModLoader.GetModSystem<GenVegetationAndPatches>()?.RegisterPatchModifier(guards);
            api.ModLoader.GetModSystem<ModSystemWorldGenStructures>()?.RegisterProvider(guards);
            if (api.ModLoader.GetModSystem<GenStructures>() is { } structures)
            {
                structures.OnPreventSchematicPlaceAt += guards.PreventSchematic;
            }
        }, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumn, EnumWorldGenPass.Vegetation, "standard");
    }

    private void OnChunkColumn(IChunkColumnGenerateRequest request)
    {
        TrackPath? path = track;
        TrackMaterials? blocks = materials;
        if (path == null || blocks == null)
        {
            return;
        }

        int baseX = request.ChunkX * 32;
        int baseZ = request.ChunkZ * 32;
        (double centerS, double centerL) = path.Project(baseX + 16.5, baseZ + 16.5);
        if (centerS < GateStart - TrackTerrainGen.ChunkReach || Math.Abs(centerL) > RoadHalfWidth + 1 + TrackTerrainGen.ChunkReach)
        {
            return;
        }

        var column = new ChunkColumn(request.Chunks);
        IMapChunk map = column.MapChunk;
        ushort[] terrain = map.WorldGenTerrainHeightMap;
        ushort[] rain = map.RainHeightMap;
        int deck = path.DeckY;
        if (deck + GateHeight + 2 >= column.Height)
        {
            return;
        }

        int highest = 0;
        RockMaterials rowRock = blocks.Default;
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
                TrackProfile.Zone zone = TrackProfile.ZoneAt(s, distance);
                if (zone == TrackProfile.Zone.Outside || distance > RoadHalfWidth + 1)
                {
                    continue;
                }

                RockMaterials rock = FindRock(column, blocks, lx, lz, deck) ?? rowRock;
                rowRock = rock;
                int index = lz * 32 + lx;

                if (distance > RoadHalfWidth)
                {
                    if (zone != TrackProfile.Zone.Gate)
                    {
                        RetainingWall(column, lx, lz, deck, rock);
                    }

                    continue;
                }

                int top = PaveRoad(column, lx, lz, deck, s, l, distance, zone, terrain[index], rock, blocks);
                terrain[index] = rain[index] = (ushort)top;
                highest = Math.Max(highest, top);
            }
        }

        if (highest > map.YMax)
        {
            map.YMax = (ushort)highest;
        }
    }

    /// <returns> The new top solid Y of the column. </returns>
    private static int PaveRoad(ChunkColumn column, int lx, int lz, int deck, double s, double l, double distance,
        TrackProfile.Zone zone, int ground, RockMaterials rock, TrackMaterials blocks)
    {
        int clearTop = Math.Min(column.Height - 1, deck + Clearance);
        for (int y = deck + 1; y <= clearTop; y++)
        {
            column.Clear(lx, y, lz);
        }

        int top = deck;
        switch (zone)
        {
            case TrackProfile.Zone.Gate:
                column.Set(lx, deck, lz, rock.Gate);
                for (int y = deck + 1; y <= deck + GateHeight; y++)
                {
                    column.Set(lx, y, lz, rock.Gate);
                }

                top = deck + GateHeight;
                if (TrackProfile.IsMerlon(l))
                {
                    column.Set(lx, deck + GateHeight + 1, lz, rock.Gate);
                    top++;
                }

                break;

            case TrackProfile.Zone.Lobby:
                column.Set(lx, deck, lz, distance > LanesHalfWidth ? rock.Border : rock.LobbyFloor);
                if (distance > ParapetStart)
                {
                    column.Set(lx, deck + 1, lz, rock.Wall);
                    top = deck + 1;
                }

                break;

            default:
                if (distance > LanesHalfWidth)
                {
                    column.Set(lx, deck, lz, rock.Border);
                    if (distance > ParapetStart)
                    {
                        column.Set(lx, deck + 1, lz, rock.Wall);
                        top = deck + 1;
                    }
                }
                else
                {
                    column.Set(lx, deck, lz, TrackProfile.IsSleeper(s) ? rock.Sleeper : blocks.Lane);
                }

                break;
        }

        // The terrain pass filled every shallow drop up to the deck, so anything lower is a viaduct.
        if (ground < deck)
        {
            column.Set(lx, deck - 1, lz, rock.Pillar);
            if (TrackProfile.IsPillar(s) && distance <= ParapetStart)
            {
                for (int y = deck - 2; y > ground; y--)
                {
                    column.Set(lx, y, lz, rock.Pillar);
                }
            }
        }

        return top;
    }

    /// <summary> Faces the cut right beside the road with bricks, wherever the hill reaches the road edge. </summary>
    private static void RetainingWall(ChunkColumn column, int lx, int lz, int deck, RockMaterials rock)
    {
        for (int y = deck; y <= deck + RetainingWallHeight; y++)
        {
            if (column.Get(lx, y, lz) != 0)
            {
                column.Set(lx, y, lz, rock.Wall);
            }
        }
    }

    /// <summary> The rock under the deck, to build this stretch of road from. Null over water or a deep drop. </summary>
    private static RockMaterials? FindRock(ChunkColumn column, TrackMaterials blocks, int lx, int lz, int deck)
    {
        for (int y = deck - 1; y > deck - 40 && y > 0; y--)
        {
            int id = column.Get(lx, y, lz);
            if (blocks.IsRock(id))
            {
                return blocks.ForRock(id);
            }
        }

        return null;
    }
}
