using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using VintageSurfers.Run;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.Layout;

/// <summary> A hand-made arrangement of obstacles and gears across the three lanes (config/patterns.json). </summary>
public sealed class PatternDef
{
    [JsonProperty("code")] public string Code = "";
    [JsonProperty("minDifficulty")] public double MinDifficulty;
    [JsonProperty("maxDifficulty")] public double MaxDifficulty = 1;
    [JsonProperty("weight")] public double Weight = 1;
    /// <summary> Blocks along the track, obstacles included. </summary>
    [JsonProperty("length")] public double Length = 12;
    /// <summary>
    /// shuffle: lanes a, b, c go to the three lanes in any order. mirror: a is a side lane, b the centre, c the other
    /// side (left and right swapped at random), for patterns whose roofs must be neighbours.
    /// </summary>
    [JsonProperty("lanes")] public string Lanes = "shuffle";
    [JsonProperty("items")] public PatternItemDef[] Items = Array.Empty<PatternItemDef>();
}

public sealed class PatternItemDef
{
    /// <summary> obstacle | gears | booster | temporal </summary>
    [JsonProperty("type")] public string Type = "obstacle";
    [JsonProperty("kind")] public string? Kind;
    /// <summary> a, b or c: three different lanes, shuffled per placement. all: every lane. </summary>
    [JsonProperty("lane")] public string Lane = "a";
    [JsonProperty("at")] public double At;
    /// <summary> Obstacles: how many in a row (caravan wagons). </summary>
    [JsonProperty("count")] public int Count = 1;
    [JsonProperty("from")] public double From;
    [JsonProperty("to")] public double To;
    /// <summary> Gears: surface (follow ground, ramps and roofs), jump (arc over <see cref="Over"/>), slide (low). </summary>
    [JsonProperty("profile")] public string Profile = "surface";
    [JsonProperty("over")] public double Over;
    [JsonProperty("chance")] public double Chance = 1;
}

/// <summary>
/// The obstacles, gears and boosters of one run: an endless, deterministic sequence of pattern placements driven by the run
/// seed, so client and server build the same layout without sending it. Sections are generated lazily in order.
/// Difficulty grows with the distance; the gap between sections grows with the speed, leaving time to react.
/// </summary>
public sealed class RunLayout
{
    public const double FirstSectionAt = 60;
    public const double GearSpacing = 1.5;
    public const double GearHeight = 1.0;
    public const double SlideGearHeight = 0.5;
    public const double JumpArcHeight = 1.5;
    public const double JumpArcHalfLength = 3.5;
    public const double BoosterInterval = 300;

    private static readonly int[][] Permutations =
    {
        new[] { -1, 0, 1 }, new[] { -1, 1, 0 }, new[] { 0, -1, 1 }, new[] { 0, 1, -1 }, new[] { 1, -1, 0 }, new[] { 1, 0, -1 }
    };

    private readonly long seed;
    private readonly PatternDef[] patterns;
    private readonly List<Section> sections = new();
    private readonly object generateLock = new();
    private double nextStart = FirstSectionAt;
    private double lastBooster = 0;
    private int nextId = 1;

    public RunLayout(long seed, IReadOnlyList<PatternDef> patterns)
    {
        this.seed = seed;
        this.patterns = patterns.Where(pattern => pattern.Weight > 0 && pattern.Length > 0).ToArray();
        if (this.patterns.Length == 0)
        {
            throw new ArgumentException("No obstacle patterns.", nameof(patterns));
        }
    }

    public sealed record Section(int Index, double Start, double End, string Pattern, LayoutItem[] Items);

    public static double Difficulty(double s) => Math.Clamp(s / 2500, 0, 1);

    /// <summary> Open deck between sections: room to change lanes and to land from a roof (see <see cref="RouteMap"/>). </summary>
    public static double Gap(double s) => 5 + 0.3 * RunnerTuning.SpeedAt(s);

    /// <summary> Sections overlapping [s0, s1], in order. </summary>
    public IReadOnlyList<Section> SectionsBetween(double s0, double s1)
    {
        lock (generateLock)
        {
            while (nextStart <= s1)
            {
                Generate();
            }

            var result = new List<Section>();
            foreach (Section section in sections)
            {
                if (section.End >= s0 && section.Start <= s1)
                {
                    result.Add(section);
                }
            }

            return result;
        }
    }

    public IEnumerable<LayoutItem> ItemsBetween(double s0, double s1) =>
        SectionsBetween(s0, s1).SelectMany(section => section.Items).Where(item => item.S >= s0 && item.S <= s1);

    private void Generate()
    {
        int index = sections.Count;
        TrackRng rng = TrackRng.For(seed, 0x1A70, index);
        double start = nextStart;
        PatternDef pattern = Pick(ref rng, Difficulty(start));
        int[] lanes = pattern.Lanes == "mirror"
            ? rng.Chance(0.5) ? new[] { MinLane, 0, MaxLane } : new[] { MaxLane, 0, MinLane }
            : Permutations[rng.NextInt(Permutations.Length)];
        var items = new List<LayoutItem>();

        foreach (PatternItemDef item in pattern.Items.Where(item => item.Type == "obstacle"))
        {
            if (!rng.Chance(item.Chance) || !Enum.TryParse(item.Kind, true, out ObstacleKind kind))
            {
                continue;
            }

            foreach (int lane in Lanes(item.Lane, lanes))
            {
                for (int n = 0; n < Math.Max(1, item.Count); n++)
                {
                    items.Add(new LayoutItem(nextId++, LayoutItemType.Obstacle, start + item.At + n * ObstacleCatalog.WagonSpacing, lane, 0, kind, default));
                }
            }
        }

        LayoutItem[] obstacles = items.ToArray();
        foreach (PatternItemDef item in pattern.Items.Where(item => item.Type != "obstacle"))
        {
            if (!rng.Chance(item.Chance))
            {
                continue;
            }

            foreach (int lane in Lanes(item.Lane, lanes))
            {
                switch (item.Type)
                {
                    case "gears":
                        for (double offset = item.From; offset <= item.To + 1e-9; offset += GearSpacing)
                        {
                            double s = start + offset;
                            items.Add(new LayoutItem(nextId++, LayoutItemType.Gear, s, lane, GearProfile(item, s, start, lane, obstacles), default, default));
                        }

                        break;
                    case "temporal":
                        items.Add(new LayoutItem(nextId++, LayoutItemType.TemporalGear, start + item.At, lane,
                            SurfaceUnder(obstacles, start + item.At, lane) + GearHeight, default, default));
                        break;
                    case "booster":
                        items.Add(new LayoutItem(nextId++, LayoutItemType.Booster, start + item.At, lane,
                            SurfaceUnder(obstacles, start + item.At, lane) + GearHeight, default, PickBooster(ref rng)));
                        break;
                }
            }
        }

        // Every few hundred blocks a booster, in a lane that is clear where it floats.
        if (start - lastBooster >= BoosterInterval && rng.Chance(0.35))
        {
            int lane = lanes.FirstOrDefault(candidate => IsClear(obstacles, start + 1, candidate), int.MinValue);
            if (lane != int.MinValue)
            {
                items.Add(new LayoutItem(nextId++, LayoutItemType.Booster, start + 1, lane, GearHeight, default, PickBooster(ref rng)));
                lastBooster = start;
            }
        }

        sections.Add(new Section(index, start, start + pattern.Length, pattern.Code, items.OrderBy(item => item.S).ToArray()));
        nextStart = start + pattern.Length + Gap(start + pattern.Length);
    }

    private PatternDef Pick(ref TrackRng rng, double difficulty)
    {
        PatternDef[] eligible = patterns.Where(p => difficulty >= p.MinDifficulty && difficulty <= p.MaxDifficulty).ToArray();
        if (eligible.Length == 0)
        {
            eligible = patterns;
        }

        double roll = rng.NextDouble() * eligible.Sum(p => p.Weight);
        foreach (PatternDef pattern in eligible)
        {
            roll -= pattern.Weight;
            if (roll < 0)
            {
                return pattern;
            }
        }

        return eligible[^1];
    }

    private static BoosterKind PickBooster(ref TrackRng rng)
    {
        double roll = rng.NextDouble();
        return roll switch
        {
            < 0.25 => BoosterKind.Glider,
            < 0.50 => BoosterKind.Magnet,
            < 0.70 => BoosterKind.Boots,
            < 0.90 => BoosterKind.Multiplier,
            _ => BoosterKind.Box
        };
    }

    private static IEnumerable<int> Lanes(string code, int[] lanes) => code switch
    {
        "a" => new[] { lanes[0] },
        "b" => new[] { lanes[1] },
        "c" => new[] { lanes[2] },
        "all" => lanes,
        _ => Array.Empty<int>()
    };

    private static double GearProfile(PatternItemDef item, double s, double start, int lane, LayoutItem[] obstacles) => item.Profile switch
    {
        "jump" => GearHeight + JumpArcHeight * Math.Max(0, 1 - Math.Pow((s - start - item.Over) / JumpArcHalfLength, 2)),
        "slide" => SlideGearHeight,
        _ => SurfaceUnder(obstacles, s, lane) + GearHeight
    };

    /// <summary>
    /// Height of the highest obstacle surface under a point of a lane (0 on the open deck). Surfaces reach a little past
    /// their ends, so a row of gears stays up across the gaps between the wagons of a caravan.
    /// </summary>
    public static double SurfaceUnder(IEnumerable<LayoutItem> obstacles, double s, int lane)
    {
        const double bridge = 0.35;
        double surface = 0;
        foreach (LayoutItem obstacle in obstacles)
        {
            if (obstacle.IsObstacle && obstacle.Lane == lane && ObstacleCatalog.Pass(obstacle.Obstacle) is Passage.Dodge or Passage.Climb)
            {
                double half = ObstacleCatalog.Length(obstacle.Obstacle) / 2;
                double along = s - obstacle.S;
                if (Math.Abs(along) <= half + bridge)
                {
                    surface = Math.Max(surface, ObstacleCatalog.SurfaceAt(obstacle.Obstacle, Math.Clamp(along, -half, half)));
                }
            }
        }

        return surface;
    }

    private static bool IsClear(IEnumerable<LayoutItem> obstacles, double s, int lane) =>
        obstacles.All(o => o.Lane != lane || Math.Abs(o.S - s) > ObstacleCatalog.Length(o.Obstacle) / 2 + 2);
}
