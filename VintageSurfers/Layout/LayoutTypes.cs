using System;

namespace VintageSurfers.Layout;

public enum ObstacleKind
{
    Barricade,
    Log,
    Arch,
    Wall,
    Wagon,
    Ramp
}

public enum BoosterKind
{
    /// <summary> Flight: the jetpack of the original, here the vanilla glider. </summary>
    Glider,
    /// <summary> Pulls nearby gears in. </summary>
    Magnet,
    /// <summary> Jump boots: much higher jumps. </summary>
    Boots,
    /// <summary> Doubles the score multiplier. </summary>
    Multiplier,
    /// <summary> A crate with a random reward. </summary>
    Box
}

public enum LayoutItemType
{
    Obstacle,
    Gear,
    Booster,
    TemporalGear
}

/// <summary> How a runner gets past an obstacle in its lane. </summary>
public enum Passage
{
    Jump,
    Slide,
    /// <summary> Change lanes (or jump over with the boots). </summary>
    Dodge,
    /// <summary> Run up it. </summary>
    Climb
}

/// <summary>
/// One placed thing. Obstacles stand at <see cref="S"/> (their centre) in <see cref="Lane"/>; gears and boosters float
/// <see cref="Height"/> blocks above the deck surface.
/// </summary>
public readonly record struct LayoutItem(int Id, LayoutItemType Type, double S, int Lane, double Height, ObstacleKind Obstacle, BoosterKind Booster)
{
    public bool IsObstacle => Type == LayoutItemType.Obstacle;
}

/// <summary> Obstacle dimensions in the local frame. Must match tools/obstacle_shapes.py, which writes the colliders. </summary>
public static class ObstacleCatalog
{
    public const double WagonLength = 8;
    public const double WagonSpacing = 8.2;
    public const double RampLength = 7;
    public const double WagonHeight = 2.8;
    public const double ArchBeamBottom = 1.2;

    public static string EntityCode(ObstacleKind kind) => VintageSurfersModSystem.Domain + ":obstacle-" + kind.ToString().ToLowerInvariant();

    /// <summary> Extent along the track. </summary>
    public static double Length(ObstacleKind kind) => kind switch
    {
        ObstacleKind.Barricade => 0.6,
        ObstacleKind.Log => 0.9,
        ObstacleKind.Arch => 0.6,
        ObstacleKind.Wall => 1.5,
        ObstacleKind.Wagon => WagonLength,
        ObstacleKind.Ramp => RampLength,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary> Height of the top above the deck surface. </summary>
    public static double Height(ObstacleKind kind) => kind switch
    {
        ObstacleKind.Barricade => 1.0,
        ObstacleKind.Log => 0.9,
        ObstacleKind.Arch => 2.4,
        ObstacleKind.Wall => 3.2,
        ObstacleKind.Wagon => WagonHeight,
        // A tenth above the wagon roof it leads to, so the runner steps down onto the roof rather than up a sliver of its front.
        ObstacleKind.Ramp => 2.9,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static Passage Pass(ObstacleKind kind) => kind switch
    {
        ObstacleKind.Barricade or ObstacleKind.Log => Passage.Jump,
        ObstacleKind.Arch => Passage.Slide,
        ObstacleKind.Ramp => Passage.Climb,
        _ => Passage.Dodge
    };

    /// <summary> Lowest solid height of the obstacle at a point along it, for placing gears and the chaser. </summary>
    public static double SurfaceAt(ObstacleKind kind, double alongFromCentre)
    {
        double half = Length(kind) / 2;
        if (Math.Abs(alongFromCentre) > half)
        {
            return 0;
        }

        return kind == ObstacleKind.Ramp ? Height(kind) * (alongFromCentre + half) / Length(kind) : Height(kind);
    }
}
