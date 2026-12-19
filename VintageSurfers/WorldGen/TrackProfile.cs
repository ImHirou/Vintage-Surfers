using System;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.WorldGen;

/// <summary> The road's cross-section rules, shared by both worldgen passes and the track statistics command. </summary>
public static class TrackProfile
{
    public enum Zone
    {
        Outside,
        Gate,
        Lobby,
        Road
    }

    public static Zone ZoneAt(double s, double lateralDistance)
    {
        if (s < GateStart || lateralDistance > CutOuter)
        {
            return Zone.Outside;
        }

        if (s < GateEnd)
        {
            return Zone.Gate;
        }

        return s < StartLine ? Zone.Lobby : Zone.Road;
    }

    /// <summary> Lowest Y cleared above a cut slope at a lateral distance beyond the road edge. </summary>
    public static int CutClearFrom(int deckY, double lateralDistance)
    {
        double beyond = Math.Max(0, lateralDistance - RoadHalfWidth - 0.5);
        return deckY + 1 + RetainingWallHeight + (int)(beyond * CutSlope);
    }

    /// <summary> Highest Y filled by an embankment slope at a lateral distance beyond the road edge. </summary>
    public static int EmbankmentTop(int deckY, double lateralDistance)
    {
        double beyond = Math.Max(0, lateralDistance - RoadHalfWidth - 0.5);
        return deckY - (int)Math.Ceiling(beyond);
    }

    /// <summary> Whether a road column is crossed on a viaduct (deep drop or water) rather than an embankment. </summary>
    public static bool IsBridge(int deckY, int groundY, bool waterAboveGround) =>
        waterAboveGround || deckY - groundY > EmbankmentMaxDepth;

    public static bool IsSleeper(double s) => FloorMod(s, SleeperSpacing) < 1;

    public static bool IsPillar(double s) => FloorMod(s + 0.5, PillarSpacing) < 2;

    /// <summary> Battlements on top of the gate wall. </summary>
    public static bool IsMerlon(double lateral) => FloorMod(lateral + 0.5, 2) < 1;

    private static double FloorMod(double value, double modulus) => value - Math.Floor(value / modulus) * modulus;
}
