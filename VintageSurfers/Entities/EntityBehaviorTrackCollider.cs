using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace VintageSurfers.Entities;

/// <summary>
/// Registers an obstacle's collision geometry in the 1.23 Collision API, rotated to the obstacle's yaw — which is the
/// track heading where it stands, up to 10° off the world axes. Registered once on each side (client and server keep
/// separate collision scenes) and never updated: obstacles do not move, so they cost nothing per frame. The engine drops
/// the collider when the entity despawns.
/// <para>Local frame: +Z forward along the track, +X lateral, origin at the entity position on the deck.</para>
/// </summary>
public sealed class EntityBehaviorTrackCollider : EntityBehavior
{
    public const string Code = "vintagesurfers.trackcollider";

    /// <summary> Marks obstacle colliders, so the runner's crash probes can query them alone. </summary>
    public const CollisionLayer ObstacleLayer = (CollisionLayer)(1UL << 40);

    private Cuboidd[] boxes = Array.Empty<Cuboidd>();
    private long colliderId;

    public EntityBehaviorTrackCollider(Entity entity) : base(entity)
    {
    }

    public override string PropertyName() => Code;

    /// <summary> The registered collider, or 0. </summary>
    public long ColliderId => colliderId;

    public override void Initialize(EntityProperties properties, JsonObject attributes)
    {
        base.Initialize(properties, attributes);
        boxes = ReadBoxes(attributes);
    }

    public static Cuboidd[] ReadBoxes(JsonObject attributes)
    {
        var result = new List<Cuboidd>();
        foreach (Cuboidf? box in attributes["boxes"].AsArray<Cuboidf>() ?? Array.Empty<Cuboidf>())
        {
            if (box != null)
            {
                result.Add(box.ToDouble());
            }
        }

        foreach (JsonObject ramp in attributes["ramps"].AsArray() ?? Array.Empty<JsonObject>())
        {
            result.Add(Ramp(ramp["x1"].AsDouble(), ramp["x2"].AsDouble(), ramp["z1"].AsDouble(), ramp["z2"].AsDouble(),
                ramp["height"].AsDouble(), ramp["thickness"].AsDouble(3)));
        }

        return result.ToArray();
    }

    /// <summary>
    /// A solid slope rising from the deck at <paramref name="z1"/> to <paramref name="height"/> at <paramref name="z2"/>:
    /// a thick slab pivoted on its front edge. Its top face is the walkable slope (the player walks up surfaces up to 45°);
    /// the slab is thick enough to fill the space under the slope, so nobody slips beneath the high end.
    /// </summary>
    public static RotatedCuboidd Ramp(double x1, double x2, double z1, double z2, double height, double thickness)
    {
        double run = z2 - z1;
        double length = Math.Sqrt(run * run + height * height);
        double angle = Math.Atan2(height, run);
        double[] rotation = Quaterniond.Create();
        // Rotating about X by -angle lifts the slab's far (+Z) end.
        Quaterniond.RotateX(rotation, rotation, -angle);
        var slab = new Cuboidd(x1, -thickness, z1, x2, 0, z1 + length);
        return new RotatedCuboidd(slab, new Vec3d(0, 0, z1), rotation);
    }

    /// <summary> Where an obstacle's colliders sit: at its foot point, turned about Y by its yaw, so local +Z is the track forward. </summary>
    public static ColliderTransform TransformAt(double x, double y, double z, double yaw)
    {
        double[] rotation = Quaterniond.Create();
        Quaterniond.RotateY(rotation, rotation, yaw);
        return new ColliderTransform(x, y, z, rotation[0], rotation[1], rotation[2], rotation[3]);
    }

    public override void AfterInitialized(bool onFirstSpawn)
    {
        base.AfterInitialized(onFirstSpawn);
        Register();
    }

    private void Register()
    {
        if (colliderId != 0 || boxes.Length == 0)
        {
            return;
        }

        EntityPos pos = entity.Pos;
        colliderId = entity.World.CollisionScene.RegisterTransformedCollider(pos.Dimension, boxes, TransformAt(pos.X, pos.Y, pos.Z, pos.Yaw),
            false, entity.EntityId, "main", false, CollisionLayer.Solid | ObstacleLayer, CollisionLayer.All, null, null);
    }

    /// <summary> Takes the colliders out now, before the despawn (a revive clears the way on the client at once). </summary>
    public void RemoveColliders()
    {
        if (colliderId != 0)
        {
            entity.World.CollisionScene.UnregisterCollider(colliderId);
            colliderId = 0;
        }
    }

    public override void OnEntityDespawn(EntityDespawnData despawn)
    {
        if (colliderId != 0)
        {
            entity.World.CollisionScene.UnregisterCollider(colliderId);
            colliderId = 0;
        }

        base.OnEntityDespawn(despawn);
    }
}
