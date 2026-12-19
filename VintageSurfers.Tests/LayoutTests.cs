using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using VintageSurfers.Entities;
using VintageSurfers.Layout;

internal static partial class Tests
{
    public static void PrintLayout(long seed, double from, double to)
    {
        string assets = typeof(Tests).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>().First(attribute => attribute.Key == "AssetsDirectory").Value!;
        var layout = new RunLayout(seed, LoadPatterns(assets));
        foreach (RunLayout.Section section in layout.SectionsBetween(from, to))
        {
            Console.WriteLine($"section {section.Index} {section.Pattern} {section.Start:0.0}..{section.End:0.0}");
            foreach (LayoutItem item in section.Items.Where(item => item.Type != LayoutItemType.Gear))
            {
                Console.WriteLine($"  {item.Type} {(item.IsObstacle ? item.Obstacle.ToString() : item.Booster.ToString())} s={item.S:0.0} lane={item.Lane}");
            }
        }
    }

    private static PatternDef[] LoadPatterns(string assets) =>
        JsonConvert.DeserializeObject<PatternDef[]>(File.ReadAllText(Path.Combine(assets, "vintagesurfers/config/patterns.json")))!;

    private static void LayoutDeterminism(string assets)
    {
        PatternDef[] patterns = LoadPatterns(assets);
        var a = new RunLayout(777, patterns);
        var b = new RunLayout(777, patterns);
        // Different query orders must not change the result.
        b.SectionsBetween(5000, 6000);
        LayoutItem[] first = a.ItemsBetween(0, 6000).ToArray();
        LayoutItem[] second = b.ItemsBetween(0, 6000).ToArray();
        Check(first.Length > 500, $"plenty of items in 6 km ({first.Length})");
        Check(first.SequenceEqual(second), "same seed, same layout");
        LayoutItem[] other = new RunLayout(778, patterns).ItemsBetween(0, 6000).ToArray();
        Check(!first.SequenceEqual(other), "another seed, another layout");
    }

    private static void LayoutFairness(string assets)
    {
        PatternDef[] patterns = LoadPatterns(assets);
        var used = new Dictionary<string, int>();
        int boosters = 0, temporal = 0, gears = 0;
        const int seeds = 2000;
        const double length = 6000;
        for (int seed = 1; seed <= seeds; seed++)
        {
            var layout = new RunLayout(seed * 104729L, patterns);
            List<string> problems = LayoutValidator.Check(layout, length);
            Check(problems.Count == 0, $"seed {seed}: " + string.Join("; ", problems.Take(5)));
            foreach (RunLayout.Section section in layout.SectionsBetween(0, length))
            {
                used[section.Pattern] = used.GetValueOrDefault(section.Pattern) + 1;
                boosters += section.Items.Count(item => item.Type == LayoutItemType.Booster);
                temporal += section.Items.Count(item => item.Type == LayoutItemType.TemporalGear);
                gears += section.Items.Count(item => item.Type == LayoutItemType.Gear);
            }
        }

        foreach (PatternDef pattern in patterns)
        {
            Check(used.GetValueOrDefault(pattern.Code) > 0, $"pattern {pattern.Code} is used");
        }

        double boostersPerKm = boosters / (seeds * length / 1000);
        double gearsPerKm = gears / (seeds * length / 1000);
        Check(boostersPerKm is > 0.5 and < 4, $"boosters per km {boostersPerKm:0.00}");
        Check(gearsPerKm is > 100 and < 600, $"gears per km {gearsPerKm:0}");
        Check(temporal > 0, "temporal gears appear now and then");
        Console.WriteLine($"  layout: {boostersPerKm:0.00} boosters/km, {gearsPerKm:0} gears/km, {temporal} temporal gears in {seeds} runs");
    }

    /// <summary>
    /// The yards are the Subway Surfers part: wherever they come up, at any speed, the deck alone leads nowhere and the
    /// way through goes up a ramp and over the roofs.
    /// </summary>
    private static void YardsNeedTheRoofs(string assets)
    {
        PatternDef[] patterns = LoadPatterns(assets);
        var seen = new Dictionary<string, int>();
        for (int seed = 1; seed <= 2000; seed++)
        {
            var layout = new RunLayout(seed * 7919L, patterns);
            foreach (RunLayout.Section section in layout.SectionsBetween(0, 6000).Where(section => section.Pattern.StartsWith("yard")))
            {
                seen[section.Pattern] = seen.GetValueOrDefault(section.Pattern) + 1;
                Check(LayoutValidator.Passable(section), $"{section.Pattern} at {section.Start:0}: a way over the roofs");
                Check(!LayoutValidator.Passable(section, allowRoofs: false), $"{section.Pattern} at {section.Start:0}: no way along the deck alone");
            }
        }

        foreach (PatternDef pattern in patterns.Where(pattern => pattern.Code.StartsWith("yard")))
        {
            Check(seen.GetValueOrDefault(pattern.Code) > 50, $"{pattern.Code} comes up often ({seen.GetValueOrDefault(pattern.Code)} times)");
        }

        Console.WriteLine("  yards: " + string.Join(", ", seen.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}")));
    }

    /// <summary> The route grid on hand-made cases. </summary>
    private static void Routes()
    {
        LayoutItem Item(ObstacleKind kind, double s, int lane) => new(0, LayoutItemType.Obstacle, s, lane, 0, kind, default);
        RouteState[] anyLane = Enumerable.Range(-1, 3).Select(lane => new RouteState(lane, RouteLevel.Ground)).ToArray();

        var walls = new[] { Item(ObstacleKind.Wall, 10, -1), Item(ObstacleKind.Wall, 10, 0), Item(ObstacleKind.Wall, 10, 1) };
        Check(!new RouteMap(walls, 0, 20).Passable(anyLane), "three walls in a row: no way");
        Check(new RouteMap(walls.Take(2), 0, 20).Passable(anyLane), "two walls: the third lane");
        Check(new RouteMap(new[] { Item(ObstacleKind.Barricade, 10, -1), Item(ObstacleKind.Barricade, 10, 0), Item(ObstacleKind.Barricade, 10, 1) }, 0, 20)
            .Passable(anyLane), "a row of barricades is jumped");

        // Trains in every lane, a ramp before one: up the ramp or nowhere.
        var yard = new List<LayoutItem> { Item(ObstacleKind.Ramp, 6, 1) };
        foreach (int lane in new[] { -1, 0, 1 })
        {
            yard.Add(Item(ObstacleKind.Wagon, 13.5, lane));
            yard.Add(Item(ObstacleKind.Wagon, 21.7, lane));
        }

        Check(new RouteMap(yard, 0, 30).Passable(anyLane), "a yard is passed over the roofs");
        Check(!new RouteMap(yard, 0, 30, allowRoofs: false).Passable(anyLane), "a yard is not passed along the deck");
        Check(!new RouteMap(yard, 0, 30).Passable(new[] { new RouteState(-1, RouteLevel.Ground) }), "a yard is not passed from the far lane, too late to reach the ramp");

        // A roof ending over a wall: cross to the next roof, or fail if there is none.
        var shortRoof = new List<LayoutItem> { Item(ObstacleKind.Ramp, 6, 1), Item(ObstacleKind.Wagon, 13.5, 1), Item(ObstacleKind.Wall, 21.5, 1),
            Item(ObstacleKind.Wagon, 13.5, 0), Item(ObstacleKind.Wagon, 21.7, 0), Item(ObstacleKind.Wagon, 13.5, -1), Item(ObstacleKind.Wagon, 21.7, -1) };
        RouteState onRamp = new(1, RouteLevel.Ground);
        Check(new RouteMap(shortRoof, 0, 30).Passable(new[] { onRamp }), "a short roof is left for the neighbouring one");
        var noNeighbour = shortRoof.Where(o => !(o.Lane == 0 && o.Obstacle == ObstacleKind.Wagon)).ToList();
        Check(new RouteMap(noNeighbour, 0, 30).Passable(new[] { onRamp }), "a short roof beside open deck: step off sideways");
        noNeighbour.Add(Item(ObstacleKind.Wall, 12, 0));
        noNeighbour.Add(Item(ObstacleKind.Wall, 22, 0));
        Check(!new RouteMap(noNeighbour, 0, 30).Passable(new[] { onRamp }),
            "a short roof ending over a wall, with no roof and no room to land beside it, is a dead end");
    }

    private static void RampCollider()
    {
        double height = ObstacleCatalog.Height(ObstacleKind.Ramp);
        Check(height > ObstacleCatalog.Height(ObstacleKind.Wagon) + 0.05 && height < ObstacleCatalog.Height(ObstacleKind.Wagon) + 0.3,
            "the ramp ends a little above the wagon roof");
        RotatedCuboidd ramp = EntityBehaviorTrackCollider.Ramp(-1.3, 1.3, -3.5, 3.5, height, 3);
        double Slope(double z) => height * (z + 3.5) / 7;
        foreach (double z in new[] { -3.0, -1.5, 0, 1.5, 3.0, 3.45 })
        {
            Check(ramp.Contains(0, Slope(z) - 0.08, z), $"under the slope at z={z}");
            Check(!ramp.Contains(0, Slope(z) + 0.08, z), $"above the slope at z={z}");
            Check(ramp.Contains(0, 0.05, z), $"solid down to the deck at z={z}");
        }

        Check(!ramp.Contains(0, 0.3, -3.8), "nothing in front of the ramp");
        Check(!ramp.Contains(1.5, 1.0, 0), "nothing beside the ramp");
    }

    private static void ObstacleDefinitions(string assets)
    {
        foreach (ObstacleKind kind in Enum.GetValues<ObstacleKind>())
        {
            string path = Path.Combine(assets, "vintagesurfers/entities/obstacle", kind.ToString().ToLowerInvariant() + ".json");
            JObject entity = JObject.Parse(File.ReadAllText(path));
            Check(entity["code"]!.ToString() == "obstacle-" + kind.ToString().ToLowerInvariant(), $"{kind} entity code");
            var config = new JsonObject(entity["behaviorConfigs"]![EntityBehaviorTrackCollider.Code]!);
            Cuboidd[] boxes = EntityBehaviorTrackCollider.ReadBoxes(config);
            Check(boxes.Length > 0, $"{kind} has colliders");
            double minZ = double.MaxValue, maxZ = double.MinValue, maxY = 0;
            foreach (Cuboidd box in boxes)
            {
                Cuboidd bounds = box is RotatedCuboidd rotated ? rotated.GetAABB() : box;
                minZ = Math.Min(minZ, bounds.Z1);
                maxZ = Math.Max(maxZ, bounds.Z2);
                maxY = Math.Max(maxY, bounds.Y2);
                Check(bounds.X1 >= -1.5 - 1e-9 && bounds.X2 <= 1.5 + 1e-9, $"{kind} stays inside its lane");
            }

            if (kind != ObstacleKind.Ramp)
            {
                Near(maxZ - minZ, ObstacleCatalog.Length(kind), 1e-6, $"{kind} length matches the catalog");
            }

            Near(maxY, ObstacleCatalog.Height(kind), 1e-6, $"{kind} height matches the catalog");
            Check(kind is ObstacleKind.Log or ObstacleKind.Ramp || ObstacleCatalog.Height(kind) >= 0.9 - 1e-9,
                $"{kind} is too tall to be stepped onto (step-up is 0.6)");
            Check(File.Exists(Path.Combine(assets, "vintagesurfers/shapes/entity/obstacle", kind.ToString().ToLowerInvariant() + ".json")),
                $"{kind} has a model");
        }
    }
}
