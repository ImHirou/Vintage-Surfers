using System;
using System.Collections.Generic;
using System.Linq;
using VintageSurfers.Run;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.Layout;

/// <summary>
/// Fairness checks for generated layouts, run by the tests over many seeds: every section has a way through (on the
/// deck or over the roofs, see <see cref="RouteMap"/>), obstacles do not overlap, the low obstacles of a lane leave room
/// to land between jumps, and no gear or booster hangs inside an obstacle.
/// </summary>
public static class LayoutValidator
{
    /// <summary> A jump or a slide needs this much deck before the next one in the lane (seconds at the local speed, plus blocks). </summary>
    public const double JumpClearSeconds = 0.45;
    public const double JumpClearBlocks = 3;

    public static List<string> Check(RunLayout layout, double upTo)
    {
        var problems = new List<string>();
        IReadOnlyList<RunLayout.Section> sections = layout.SectionsBetween(0, upTo);
        for (int i = 1; i < sections.Count; i++)
        {
            double gap = sections[i].Start - sections[i - 1].End;
            if (gap < RunLayout.Gap(sections[i - 1].End) - 1e-6)
            {
                problems.Add($"section {i} starts {gap:0.0} blocks after the previous one");
            }
        }

        // Sections never overlap (checked above), so every rule below only needs one section at a time.
        foreach (RunLayout.Section section in sections)
        {
            CheckSection(section, problems);
        }

        return problems;
    }

    /// <summary> Whether a section has a way through, starting in any lane on the deck. </summary>
    public static bool Passable(RunLayout.Section section, bool allowRoofs = true) =>
        new RouteMap(section.Items, section.Start, section.End, allowRoofs)
            .Passable(Enumerable.Range(MinLane, LaneCount).Select(lane => new RouteState(lane, RouteLevel.Ground)));

    private static void CheckSection(RunLayout.Section section, List<string> problems)
    {
        LayoutItem[] items = section.Items;
        LayoutItem[] obstacles = items.Where(item => item.IsObstacle).ToArray();

        if (!Passable(section))
        {
            problems.Add($"{section.Pattern} at s={section.Start:0.0}: no way through");
        }

        foreach (IGrouping<int, LayoutItem> lane in obstacles.GroupBy(o => o.Lane))
        {
            LayoutItem[] ordered = lane.OrderBy(Start).ToArray();
            for (int i = 1; i < ordered.Length; i++)
            {
                // No overlaps within a lane (a ramp may touch the wagon it leads to).
                if (Start(ordered[i]) < End(ordered[i - 1]) - 0.05)
                {
                    problems.Add($"{section.Pattern}: {ordered[i - 1].Obstacle} and {ordered[i].Obstacle} overlap in lane {lane.Key} at s={ordered[i].S:0.0}");
                }

                // Room to come down from one jump (or slide) before the next.
                if (Low(ordered[i - 1]) && Low(ordered[i]))
                {
                    double room = Start(ordered[i]) - End(ordered[i - 1]);
                    double needed = JumpClearSeconds * RunnerTuning.SpeedAt(ordered[i].S) + JumpClearBlocks;
                    if (room < needed - 1e-6)
                    {
                        problems.Add($"{section.Pattern}: {ordered[i - 1].Obstacle} and {ordered[i].Obstacle} in lane {lane.Key} only {room:0.0} apart at s={ordered[i].S:0.0} (needs {needed:0.0})");
                    }
                }
            }
        }

        // Pickups float where a runner can reach them, never inside an obstacle.
        foreach (LayoutItem pickup in items.Where(item => !item.IsObstacle))
        {
            foreach (LayoutItem obstacle in obstacles.Where(o => o.Lane == pickup.Lane && pickup.S >= Start(o) - 0.3 && pickup.S <= End(o) + 0.3))
            {
                if (Inside(pickup, obstacle))
                {
                    problems.Add($"{section.Pattern}: {pickup.Type} at s={pickup.S:0.0} h={pickup.Height:0.0} lane {pickup.Lane} is inside a {obstacle.Obstacle}");
                }
            }
        }
    }

    private static bool Low(LayoutItem o) => ObstacleCatalog.Pass(o.Obstacle) is Passage.Jump or Passage.Slide;

    private static double Start(LayoutItem o) => o.S - ObstacleCatalog.Length(o.Obstacle) / 2;

    private static double End(LayoutItem o) => o.S + ObstacleCatalog.Length(o.Obstacle) / 2;

    private static bool Inside(LayoutItem pickup, LayoutItem obstacle)
    {
        const double radius = 0.3;
        switch (ObstacleCatalog.Pass(obstacle.Obstacle))
        {
            case Passage.Slide:
                return pickup.Height + radius > ObstacleCatalog.ArchBeamBottom && pickup.Height - radius < ObstacleCatalog.Height(obstacle.Obstacle);
            case Passage.Jump:
                return pickup.Height - radius < ObstacleCatalog.Height(obstacle.Obstacle);
            default:
                return pickup.Height - radius < ObstacleCatalog.SurfaceAt(obstacle.Obstacle, Math.Clamp(pickup.S - obstacle.S,
                    -ObstacleCatalog.Length(obstacle.Obstacle) / 2, ObstacleCatalog.Length(obstacle.Obstacle) / 2));
        }
    }
}
