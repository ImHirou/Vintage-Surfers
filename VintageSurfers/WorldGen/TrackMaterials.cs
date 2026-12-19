using System.Collections.Generic;
using Vintagestory.API.Common;

namespace VintageSurfers.WorldGen;

/// <summary> Blocks for one rock type, so the road is built from the stone it runs through. </summary>
public sealed class RockMaterials
{
    public int Sleeper;
    public int Border;
    public int Wall;
    public int Pillar;
    public int LobbyFloor;
    public int Gate;
    public int Fill;
}

/// <summary> Resolves the road's blocks once per world. Missing combinations fall back to granite, then to plain stone path. </summary>
public sealed class TrackMaterials
{
    private readonly Dictionary<int, RockMaterials> byRockId = new();

    public int Lane { get; }
    public RockMaterials Default { get; }

    public TrackMaterials(IWorldAccessor world)
    {
        Lane = Id(world, "stonepathfullblock") ?? Id(world, "cobblestone-granite") ?? Id(world, "rock-granite") ?? 1;
        Default = Build(world, "granite", Id(world, "rock-granite") ?? Lane, null);

        foreach (Block block in world.Blocks)
        {
            AssetLocation? code = block?.Code;
            if (code == null || code.Domain != "game" || !code.Path.StartsWith("rock-"))
            {
                continue;
            }

            byRockId[block!.BlockId] = Build(world, code.Path.Substring("rock-".Length), block.BlockId, Default);
        }
    }

    public bool IsRock(int blockId) => byRockId.ContainsKey(blockId);

    public RockMaterials ForRock(int rockBlockId) => byRockId.TryGetValue(rockBlockId, out RockMaterials? materials) ? materials : Default;

    private RockMaterials Build(IWorldAccessor world, string rock, int rockId, RockMaterials? fallback)
    {
        int border = Id(world, $"agedstonebricks-{rock}") ?? Id(world, $"stonebricks-{rock}") ?? fallback?.Border ?? Lane;
        int bricks = Id(world, $"stonebricks-{rock}") ?? border;
        return new RockMaterials
        {
            Sleeper = Id(world, $"rockpolished-{rock}") ?? fallback?.Sleeper ?? Lane,
            Border = border,
            Wall = border,
            Pillar = bricks,
            LobbyFloor = Id(world, $"polishedrockold-tile-{rock}") ?? Id(world, $"rockpolished-{rock}") ?? fallback?.LobbyFloor ?? Lane,
            Gate = Id(world, $"crackedstonebricks-{rock}") ?? bricks,
            Fill = rockId
        };
    }

    private static int? Id(IWorldAccessor world, string path)
    {
        Block? block = world.GetBlock(new AssetLocation("game", path));
        return block == null || block.BlockId == 0 ? null : block.BlockId;
    }
}
