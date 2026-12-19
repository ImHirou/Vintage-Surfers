using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VintageSurfers.WorldGen;

/// <summary> Block access inside a chunk column that is being generated. Coordinates are column-local. </summary>
internal readonly struct ChunkColumn
{
    private readonly IServerChunk[] chunks;

    public ChunkColumn(IServerChunk[] chunks)
    {
        this.chunks = chunks;
        Height = chunks.Length * 32;
    }

    public int Height { get; }

    public IMapChunk MapChunk => chunks[0].MapChunk;

    private static int Index(int lx, int y, int lz) => ((y & 31) * 32 + lz) * 32 + lx;

    public int Get(int lx, int y, int lz) => y < 0 || y >= Height ? 0 : chunks[y >> 5].Data[Index(lx, y, lz)];

    public bool HasFluid(int lx, int y, int lz) => y >= 0 && y < Height && chunks[y >> 5].Data.GetFluid(Index(lx, y, lz)) != 0;

    /// <summary> Places a solid block and removes any liquid sharing its position. The indexer creates a palette if needed. </summary>
    public void Set(int lx, int y, int lz, int blockId)
    {
        if (y < 0 || y >= Height)
        {
            return;
        }

        IChunkBlocks data = chunks[y >> 5].Data;
        int index = Index(lx, y, lz);
        data[index] = blockId;
        data.SetFluid(index, 0);
    }

    /// <summary> Clears the block and its liquid. Skips work on positions that are already empty. </summary>
    public void Clear(int lx, int y, int lz)
    {
        if (y < 0 || y >= Height)
        {
            return;
        }

        IChunkBlocks data = chunks[y >> 5].Data;
        int index = Index(lx, y, lz);
        if (data[index] != 0)
        {
            data[index] = 0;
        }

        if (data.GetFluid(index) != 0)
        {
            data.SetFluid(index, 0);
        }
    }
}
