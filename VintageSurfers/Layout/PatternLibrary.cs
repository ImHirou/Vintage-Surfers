using System;
using Vintagestory.API.Common;

namespace VintageSurfers.Layout;

/// <summary> Loads the obstacle patterns (assets/vintagesurfers/config/patterns.json). Both sides must use the same file. </summary>
public static class PatternLibrary
{
    public static readonly AssetLocation Location = new(VintageSurfersModSystem.Domain, "config/patterns.json");

    public static PatternDef[] Load(ICoreAPI api)
    {
        PatternDef[]? patterns = api.Assets.TryGet(Location)?.ToObject<PatternDef[]>();
        if (patterns == null || patterns.Length == 0)
        {
            api.Logger.Error("[vintagesurfers] {0} is missing or empty: runs will have no obstacles.", Location);
            return Array.Empty<PatternDef>();
        }

        return patterns;
    }
}
