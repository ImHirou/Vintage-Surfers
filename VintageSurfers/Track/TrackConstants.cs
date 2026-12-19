namespace VintageSurfers.Track;

/// <summary>
/// Shared geometry of the track, in blocks. s is the arc length along the centre line (0 = start line, growing east),
/// l is the signed lateral offset (positive = right of the runner, i.e. south while heading east).
/// </summary>
public static class TrackConstants
{
    // Lanes
    public const int LaneCount = 3;
    public const double LaneWidth = 3.0;
    public const int MinLane = -1;
    public const int MaxLane = 1;

    /// <summary> Lateral offset of a lane centre (-1 left, 0 centre, 1 right). </summary>
    public static double LaneOffset(int lane) => lane * LaneWidth;

    // Cross-section
    /// <summary> Half-width of the running surface (the three lanes). </summary>
    public const double LanesHalfWidth = 4.5;
    /// <summary> From here to the road edge the surface is a brick border topped by a low parapet. </summary>
    public const double ParapetStart = 5.0;
    /// <summary> Half-width of the paved road, borders included. Everything above the deck inside it is air. </summary>
    public const double RoadHalfWidth = 6.0;
    /// <summary> Height of the vertical retaining wall above the deck where the road cuts into a hill. </summary>
    public const int RetainingWallHeight = 3;
    /// <summary> Beyond the retaining wall the cut widens upwards: this many blocks up per block out. </summary>
    public const double CutSlope = 2.0;
    /// <summary> How far beyond the road edge the cut and the embankment slopes reach. </summary>
    public const double CutWidth = 12.0;
    public const double CutOuter = RoadHalfWidth + CutWidth;
    /// <summary> Deeper depressions (or any water) are crossed on a viaduct instead of an embankment. </summary>
    public const int EmbankmentMaxDepth = 6;
    public const int PillarSpacing = 16;
    public const int SleeperSpacing = 6;

    /// <summary> The deck (the paved surface block) sits this many blocks above sea level. </summary>
    public const int DeckAboveSeaLevel = 5;

    // Along the track
    /// <summary> First sampled arc length. The track geometry is defined from here on. </summary>
    public const double DomainStart = -64;
    /// <summary> A wall across the road behind the lobby. The corridor starts here. </summary>
    public const double GateStart = -28;
    public const double GateEnd = -24;
    /// <summary> The lobby plaza between the gate and the start line. </summary>
    public const double LobbyStart = GateEnd;
    public const double StartLine = 0;
    /// <summary> Where players spawn and wait between runs. </summary>
    public const double SpawnS = -10;

    // Heading schedule
    public const double StraightStart = 300;
    public const double SegmentMinLength = 96;
    public const double SegmentMaxLength = 256;
    public const double TransitionLength = 24;
    public const double MinDiagonalDegrees = 5;
    public const double MaxDiagonalDegrees = 10;
    /// <summary> Lateral drift (blocks) beyond which diagonal segments mostly steer back towards the axis. </summary>
    public const double DriftSoftLimit = 24;

    // Worldgen guards (lateral distance from the centre line)
    public const double TreeGuard = 16;
    public const double StructureGuard = 64;
    public const double PondGuard = 48;
    public const double RivuletGuard = 26;
    public const double CreatureGuard = 32;
}
