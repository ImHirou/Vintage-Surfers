using System;
using System.Collections.Generic;
using VintageSurfers.Run;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.Layout;

/// <summary> Where a runner can be in a lane: on the deck, or up on the roofs (wagon roofs and ramps). </summary>
public enum RouteLevel
{
    Ground,
    Roof
}

/// <summary> A lane and a level. </summary>
public readonly record struct RouteState(int Lane, RouteLevel Level);

/// <summary>
/// The ways through a stretch of obstacles, on a grid of half-block steps along the track. In each lane a runner is
/// on the deck or up on a roof:
/// <list type="bullet">
/// <item>On the deck it jumps or slides past the low obstacles of its lane, a ramp takes it up, walls and wagons stop it.</item>
/// <item>Up on a roof it runs to the roof's end and drops, where the deck below is free for the whole fall, or crosses
/// to a neighbouring roof, or steps off sideways onto a free neighbouring deck.</item>
/// <item>Changing lanes takes a stretch that grows with the speed, and both lanes must be free all along it.</item>
/// </list>
/// The layout validator wants a way through every section; the autopilot follows the way with the fewest lane changes.
/// </summary>
public sealed class RouteMap
{
    public const double Step = 0.5;
    /// <summary> Room around an obstacle for the runner's half width and a little slack. </summary>
    private const double Margin = 0.35;
    /// <summary> Seconds a lane change takes (3 blocks at up to <see cref="RunnerTuning.LaneSpeed"/>, easing in). </summary>
    public const double LaneChangeSeconds = 0.28;
    /// <summary> Seconds to fall from a roof to the deck. </summary>
    public const double DropSeconds = 0.5;

    private readonly double start;
    private readonly bool[,] groundFree;
    private readonly bool[,] groundPassable;
    private readonly bool[,] roof;
    private readonly bool[,] wagonRoof;
    private readonly bool[,] ramp;

    /// <summary> The stretch [s0, s1] with the given obstacles (only obstacles are read). </summary>
    public RouteMap(IEnumerable<LayoutItem> items, double s0, double s1, bool allowRoofs = true)
    {
        start = s0;
        Steps = Math.Max(1, (int)Math.Ceiling((s1 - s0) / Step));
        groundFree = new bool[Steps + 1, LaneCount];
        groundPassable = new bool[Steps + 1, LaneCount];
        roof = new bool[Steps + 1, LaneCount];
        wagonRoof = new bool[Steps + 1, LaneCount];
        ramp = new bool[Steps + 1, LaneCount];
        for (int i = 0; i <= Steps; i++)
        {
            for (int l = 0; l < LaneCount; l++)
            {
                groundFree[i, l] = groundPassable[i, l] = true;
            }
        }

        foreach (LayoutItem item in items)
        {
            if (!item.IsObstacle || item.Lane < MinLane || item.Lane > MaxLane)
            {
                continue;
            }

            int lane = item.Lane - MinLane;
            double half = ObstacleCatalog.Length(item.Obstacle) / 2;
            double from = item.S - half, to = item.S + half;
            Mark(groundFree, lane, from - Margin, to + Margin, false);
            switch (item.Obstacle)
            {
                case ObstacleKind.Wagon when allowRoofs:
                    Mark(groundPassable, lane, from - Margin, to + Margin, false);
                    // Wagons of a caravan stand 0.2 apart: one roof.
                    Mark(roof, lane, from - 0.3, to + 0.3, true);
                    Mark(wagonRoof, lane, from - 0.3, to + 0.3, true);
                    break;
                case ObstacleKind.Ramp when allowRoofs:
                    Mark(groundPassable, lane, from, to + Margin, false);
                    Mark(ramp, lane, from, to, true);
                    Mark(roof, lane, from, to + 0.3, true);
                    break;
                case ObstacleKind.Wagon or ObstacleKind.Ramp or ObstacleKind.Wall:
                    Mark(groundPassable, lane, from - Margin, to + Margin, false);
                    break;
                // Barricades, logs and arches are jumped or slid past along the lane: passable, but not free to change lanes through.
            }
        }
    }

    /// <summary> Grid steps: step i is at <see cref="S"/>(i), from 0 to Steps. </summary>
    public int Steps { get; }

    public double S(int step) => start + step * Step;

    public int StepAt(double s) => Math.Clamp((int)Math.Round((s - start) / Step), 0, Steps);

    /// <summary> Steps a lane change takes at the speed of a point. </summary>
    public static int LaneChangeSteps(double s) => (int)Math.Ceiling((RunnerTuning.SpeedAt(s) * LaneChangeSeconds + 1) / Step);

    /// <summary> Steps a drop from a roof takes, during which the deck below must be free. </summary>
    public static int DropSteps(double s) => (int)Math.Ceiling((RunnerTuning.SpeedAt(s) * DropSeconds + 1) / Step);

    /// <summary> The moves from a state at a step: where they end (clamped to the last step) and whether they change lanes. </summary>
    public IEnumerable<(int Step, RouteState State, bool LaneChange)> Moves(int i, RouteState state)
    {
        if (i >= Steps)
        {
            yield break;
        }

        int lane = state.Lane - MinLane;
        int change = LaneChangeSteps(S(i));
        int drop = DropSteps(S(i));
        if (state.Level == RouteLevel.Ground)
        {
            if (ramp[i + 1, lane])
            {
                yield return (i + 1, state with { Level = RouteLevel.Roof }, false);
            }
            else if (groundPassable[i + 1, lane])
            {
                yield return (i + 1, state, false);
            }

            foreach (int other in Neighbours(lane))
            {
                if (All(groundFree, lane, i, i + change) && All(groundFree, other, i, i + change))
                {
                    yield return (Math.Min(Steps, i + change), new RouteState(other + MinLane, RouteLevel.Ground), true);
                }
            }

            yield break;
        }

        if (roof[i + 1, lane])
        {
            yield return (i + 1, state, false);
        }
        else if (All(groundFree, lane, i + 1, i + drop))
        {
            // The roof ends: drop to the deck, which must stay free for the whole fall.
            yield return (Math.Min(Steps, i + drop), state with { Level = RouteLevel.Ground }, false);
        }

        foreach (int other in Neighbours(lane))
        {
            if (All(wagonRoof, lane, i, i + change) && All(wagonRoof, other, i, i + change))
            {
                yield return (Math.Min(Steps, i + change), new RouteState(other + MinLane, RouteLevel.Roof), true);
            }

            // Step off sideways onto the deck of the next lane.
            if (All(groundFree, other, i, i + change + drop))
            {
                yield return (Math.Min(Steps, i + change + drop), new RouteState(other + MinLane, RouteLevel.Ground), true);
            }
        }
    }

    /// <summary> Whether some state reachable from the given ones at step 0 gets to the last step. </summary>
    public bool Passable(IEnumerable<RouteState> from)
    {
        var reached = new HashSet<RouteState>[Steps + 1];
        for (int i = 0; i <= Steps; i++)
        {
            reached[i] = new HashSet<RouteState>();
        }

        reached[0].UnionWith(from);
        for (int i = 0; i < Steps; i++)
        {
            foreach (RouteState state in reached[i])
            {
                foreach ((int step, RouteState next, _) in Moves(i, state))
                {
                    reached[step].Add(next);
                }
            }
        }

        return reached[Steps].Count > 0;
    }

    /// <summary>
    /// The cost of the best way from every state to the last step: lane changes count, and the deck costs a hair more
    /// than the roofs (where the gears are). A lane change costs a hair more the later it comes, so among ways with as
    /// many changes the earliest wins: a runner that waits for the last moment to cross to the next roof misses it.
    /// Infinity where there is no way.
    /// </summary>
    public double[,,] Costs()
    {
        var cost = new double[Steps + 1, LaneCount, 2];
        for (int l = 0; l < LaneCount; l++)
        {
            cost[Steps, l, 0] = cost[Steps, l, 1] = 0;
        }

        for (int i = Steps - 1; i >= 0; i--)
        {
            for (int l = 0; l < LaneCount; l++)
            {
                for (int level = 0; level < 2; level++)
                {
                    double best = double.PositiveInfinity;
                    foreach ((int step, RouteState next, bool laneChange) in Moves(i, new RouteState(l + MinLane, (RouteLevel)level)))
                    {
                        best = Math.Min(best, EdgeCost(i, step, (RouteLevel)level, laneChange) + cost[step, next.Lane - MinLane, (int)next.Level]);
                    }

                    cost[i, l, level] = best;
                }
            }
        }

        return cost;
    }

    /// <summary> The best next move from a state, by <see cref="Costs"/>; null when there is no way. </summary>
    public (int Step, RouteState State, bool LaneChange)? BestMove(double[,,] cost, int i, RouteState state)
    {
        (int, RouteState, bool)? best = null;
        double bestCost = double.PositiveInfinity;
        foreach ((int step, RouteState next, bool laneChange) in Moves(i, state))
        {
            double total = EdgeCost(i, step, state.Level, laneChange) + cost[step, next.Lane - MinLane, (int)next.Level];
            if (total < bestCost - 1e-9)
            {
                bestCost = total;
                best = (step, next, laneChange);
            }
        }

        return double.IsPositiveInfinity(bestCost) ? null : best;
    }

    public bool IsRoof(int step, int lane) => roof[Math.Clamp(step, 0, Steps), lane - MinLane];

    private static double EdgeCost(int from, int to, RouteLevel level, bool laneChange) =>
        (laneChange ? 1 + 0.0001 * from : 0) + (level == RouteLevel.Ground ? 0.001 * (to - from) : 0);

    private static IEnumerable<int> Neighbours(int lane)
    {
        if (lane > 0)
        {
            yield return lane - 1;
        }

        if (lane < LaneCount - 1)
        {
            yield return lane + 1;
        }
    }

    private bool All(bool[,] grid, int lane, int from, int to)
    {
        for (int i = Math.Max(0, from); i <= Math.Min(Steps, to); i++)
        {
            if (!grid[i, lane])
            {
                return false;
            }
        }

        return true;
    }

    private void Mark(bool[,] grid, int lane, double from, double to, bool value)
    {
        int first = Math.Max(0, (int)Math.Ceiling((from - start) / Step));
        int last = Math.Min(Steps, (int)Math.Floor((to - start) / Step));
        for (int i = first; i <= last; i++)
        {
            grid[i, lane] = value;
        }
    }
}
