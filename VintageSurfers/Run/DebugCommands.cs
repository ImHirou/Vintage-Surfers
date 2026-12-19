using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using VintageSurfers.Entities;
using VintageSurfers.Layout;
using VintageSurfers.Track;
using VintageSurfers.WorldGen;

namespace VintageSurfers.Run;

/// <summary>
/// <c>/vsurf debug obstacles|colliders|clear [seed] [from] [to]</c>: lays out a run's obstacles without a runner and checks
/// that their Collision API colliders sit where the layout says, turned with the track. Used by the server smoke test.
/// </summary>
internal static class DebugCommands
{
    private static readonly List<long> Spawned = new();

    public static void Register(ICoreServerAPI api, Func<TrackPath> track, Func<PatternDef[]> patterns, ILogger logger)
    {
        CommandArgumentParsers parsers = api.ChatCommands.Parsers;
        api.ChatCommands.GetOrCreate("vsurf")
            .BeginSubCommand("debug")
                .WithDescription("Layout and collider checks without a runner")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("obstacles")
                    .WithArgs(parsers.OptionalLong("seed", 4242), parsers.OptionalDouble("from", 60), parsers.OptionalDouble("to", 300))
                    .HandleWith(args =>
                    {
                        var layout = new RunLayout((long)args[0], patterns());
                        SpawnLoading(api, track(), layout, (double)args[1], (double)args[2], logger);
                        return TextCommandResult.Success("[vintagesurfers] spawning obstacles, results go to the server log");
                    })
                .EndSubCommand()
                .BeginSubCommand("colliders")
                    .WithArgs(parsers.OptionalLong("seed", 4242), parsers.OptionalDouble("from", 60), parsers.OptionalDouble("to", 300))
                    .HandleWith(args =>
                    {
                        var layout = new RunLayout((long)args[0], patterns());
                        string result = CheckColliders(api.World, track(), layout, (double)args[1], (double)args[2]);
                        logger.Notification(result);
                        return TextCommandResult.Success(result);
                    })
                .EndSubCommand()
                .BeginSubCommand("clear")
                    .HandleWith(_ =>
                    {
                        foreach (long id in Spawned)
                        {
                            api.World.DespawnNow(id);
                        }

                        int count = Spawned.Count;
                        Spawned.Clear();
                        return TextCommandResult.Success($"[vintagesurfers] removed {count} debug obstacles");
                    })
                .EndSubCommand()
            .EndSubCommand();
    }

    private static void SpawnLoading(ICoreServerAPI api, TrackPath track, RunLayout layout, double from, double to, ILogger logger)
    {
        LayoutItem[] obstacles = layout.ItemsBetween(from, to).Where(item => item.IsObstacle).ToArray();
        (int x1, int z1, int x2, int z2) = TrackChunkLoader.SliceRectangle(track, from - 8, to + 8);
        api.WorldManager.LoadChunkColumnPriority(x1, z1, x2, z2, new ChunkLoadOptions
        {
            OnLoaded = () =>
            {
                int spawned = 0;
                foreach (LayoutItem item in obstacles)
                {
                    Entity? entity = ObstacleSpawner.Spawn(api, track, item, -1, logger);
                    if (entity != null)
                    {
                        Spawned.Add(entity.EntityId);
                        spawned++;
                    }
                }

                logger.Notification("debug obstacles: spawned {0} of {1} between {2:0} and {3:0}", spawned, obstacles.Length, from, to);
            }
        });
    }

    /// <summary>
    /// Probes points in each obstacle's own frame, turned into world space with the track frame: inside the body, just
    /// beside it, and just inside and outside its front corners. A collider that was not turned with the track misses
    /// the corner probes of a long obstacle on a diagonal.
    /// </summary>
    private static string CheckColliders(IWorldAccessor world, TrackPath track, RunLayout layout, double from, double to)
    {
        var filter = new CollisionQueryFilter(CollisionLayer.Entity, EntityBehaviorTrackCollider.ObstacleLayer);
        int obstacles = 0, inside = 0, insideOk = 0, outside = 0, outsideOk = 0, corners = 0, cornersOk = 0;
        double maxHeading = 0;
        var failures = new List<string>();

        bool Solid(LayoutItem item, double lx, double ly, double lz)
        {
            TrackFrame frame = track.FrameAt(item.S);
            Vec3d foot = ObstacleSpawner.FootPoint(track, item.S, item.Lane);
            // Collider local +Z is the track forward, local +X is the runner's left (-R).
            double x = foot.X + frame.Fx * lz - frame.Rx * lx;
            double z = foot.Z + frame.Fz * lz - frame.Rz * lx;
            double y = foot.Y + ly;
            return world.CollisionScene.IntersectsAny(new Cuboidd(x - 0.02, y - 0.02, z - 0.02, x + 0.02, y + 0.02, z + 0.02), 0, false, filter);
        }

        void Expect(bool actual, bool expected, LayoutItem item, string what, ref int count, ref int ok)
        {
            count++;
            if (actual == expected)
            {
                ok++;
            }
            else if (failures.Count < 8)
            {
                failures.Add($"{item.Obstacle}@{item.S:0.0}/{item.Lane} {what}");
            }
        }

        LayoutItem[] placed = layout.ItemsBetween(from - 16, to + 16).Where(item => item.IsObstacle).ToArray();
        foreach (LayoutItem item in layout.ItemsBetween(from, to).Where(item => item.IsObstacle))
        {
            obstacles++;
            maxHeading = Math.Max(maxHeading, Math.Abs(track.HeadingAt(item.S)));
            double half = ObstacleCatalog.Length(item.Obstacle) / 2;
            double body = item.Obstacle switch
            {
                ObstacleKind.Arch => 1.8,
                ObstacleKind.Ramp => 0.3,
                _ => Math.Min(0.5, ObstacleCatalog.Height(item.Obstacle) / 2)
            };
            double bodyZ = item.Obstacle == ObstacleKind.Ramp ? 2.5 : 0;

            Expect(Solid(item, 0, body, bodyZ), true, item, "body", ref inside, ref insideOk);
            Expect(Solid(item, 1.5, body, bodyZ), false, item, "left of it (mid-gap)", ref outside, ref outsideOk);
            Expect(Solid(item, -1.5, body, bodyZ), false, item, "right of it (mid-gap)", ref outside, ref outsideOk);
            if (item.Obstacle is ObstacleKind.Wagon or ObstacleKind.Wall)
            {
                double cornerZ = -half + 0.12;
                Expect(Solid(item, 1.18, body, cornerZ), true, item, "front-left corner", ref corners, ref cornersOk);
                Expect(Solid(item, -1.18, body, cornerZ), true, item, "front-right corner", ref corners, ref cornersOk);
                // In a caravan the space before a wagon is the previous wagon, and a ramp leads up to the first one.
                double front = item.S - half;
                bool blockedInFront = placed.Any(other => other.Id != item.Id && other.Lane == item.Lane &&
                    other.S - ObstacleCatalog.Length(other.Obstacle) / 2 < front && other.S + ObstacleCatalog.Length(other.Obstacle) / 2 > front - 0.6);
                if (!blockedInFront)
                {
                    Expect(Solid(item, 1.18, body, -half - 0.3), false, item, "before the front-left corner", ref corners, ref cornersOk);
                    Expect(Solid(item, -1.18, body, -half - 0.3), false, item, "before the front-right corner", ref corners, ref cornersOk);
                }
            }
        }

        return string.Format(CultureInfo.InvariantCulture,
            "collider check {0:0}..{1:0}: obstacles={2} inside={3}/{4} outside={5}/{6} corners={7}/{8} maxHeading={9:0.0}° {10}",
            from, to, obstacles, insideOk, inside, outsideOk, outside, cornersOk, corners, maxHeading * 180 / Math.PI,
            failures.Count == 0 ? "ok" : "failures: " + string.Join("; ", failures));
    }
}
