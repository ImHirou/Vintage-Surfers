using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using VintageSurfers.Entities;
using VintageSurfers.Layout;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.Run;

/// <summary> Places layout obstacles on the track as entities, turned to the track heading where they stand. </summary>
public static class ObstacleSpawner
{
    /// <summary> World position of a layout item's foot point (lane centre, on the deck). </summary>
    public static Vec3d FootPoint(TrackPath track, double s, int lane, double height = 0)
    {
        TrackFrame frame = track.FrameAt(s);
        double lateral = LaneOffset(lane);
        return new Vec3d(frame.PointX(lateral), track.DeckY + 1 + height, frame.PointZ(lateral));
    }

    /// <summary> Spawns the obstacle; returns the entity, or null when its chunk is not loaded yet (try again later). </summary>
    public static Entity? Spawn(ICoreServerAPI sapi, TrackPath track, LayoutItem item, int runId, ILogger logger)
    {
        Vec3d foot = FootPoint(track, item.S, item.Lane);
        // An entity only needs its own chunk (IsFullyLoadedChunk also wants all eight neighbours).
        if (sapi.World.BlockAccessor.GetChunkAtBlockPos(new BlockPos((int)Math.Floor(foot.X), (int)foot.Y, (int)Math.Floor(foot.Z))) == null)
        {
            return null;
        }

        string code = ObstacleCatalog.EntityCode(item.Obstacle);
        EntityProperties? type = sapi.World.GetEntityType(new AssetLocation(code));
        if (type == null)
        {
            logger.Error("Missing obstacle entity type {0}", code);
            return null;
        }

        Entity entity = sapi.World.ClassRegistry.CreateEntity(type);
        entity.Pos.SetPos(foot);
        entity.Pos.Yaw = track.FrameAt(item.S).Yaw;
        if (entity is EntityTrackObstacle obstacle)
        {
            obstacle.RunId = runId;
        }

        sapi.World.SpawnEntity(entity);
        return entity;
    }
}
