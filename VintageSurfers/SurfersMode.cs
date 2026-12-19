using Vintagestory.API.Common;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers;

/// <summary> Whether the current world runs as Vintage Surfers. Everything except class registration is gated on it. </summary>
public static class SurfersMode
{
    /// <summary> World config key set by the playstyle (declared as a world config attribute in worldconfig.json). </summary>
    public const string ConfigKey = "vintagesurfers";

    public static bool IsActive(ICoreAPI api) => api.World.Config?.GetAsBool(ConfigKey) ?? false;

    /// <summary> The world's track: starts at the map centre, deck a few blocks above sea level. </summary>
    public static TrackPath CreateTrack(ICoreAPI api)
    {
        IBlockAccessor blocks = api.World.BlockAccessor;
        return new TrackPath(api.World.Seed, blocks.MapSizeX / 2 + 0.5, blocks.MapSizeZ / 2 + 0.5, api.World.SeaLevel + DeckAboveSeaLevel);
    }
}
