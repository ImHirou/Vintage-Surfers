using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using VintageSurfers.Entities;
using VintageSurfers.Track;

namespace VintageSurfers.Run;

/// <summary>
/// Tells a head-on crash from a side bump. After each physics step (vanilla collision has already stopped the runner at
/// the obstacle) the runner's box is swept a little forward and sideways through the Collision API, against obstacle
/// colliders only. A hit's normal, turned into the obstacle's own frame, says which face was touched: the front face
/// (local -Z, vertical) is a crash; a side face (±X) while changing lanes is a stumble. Walkable faces — roofs and the
/// ramp slope — are neither. Sliding along a face produces no hit at all. Only the body above step height counts: a
/// face lower than that is a step the vanilla physics climbs (its step-up is 0.6) — the seam where a ramp meets a
/// roof, wagons of a caravan meeting on a curve, the low start of a ramp beside the runner. On a diagonal the runner's
/// box (axis aligned) pokes out further ahead than its half width, so such seams do get touched.
/// </summary>
internal sealed class CrashDetector
{
    public enum Contact
    {
        None,
        Front,
        Side
    }

    private const double ProbeDistance = 0.08;
    private const double FaceAlignment = 0.8;
    private const double MaxVerticalNormal = 0.35;
    /// <summary> Faces no taller than this above the feet are steps. Every obstacle to be jumped is 0.9 or taller. </summary>
    public const double StepTolerance = 0.45;

    private readonly List<CollisionHit> hits = new();
    private readonly Cuboidd box = new();
    private readonly Cuboidd upper = new();

    /// <summary> The obstacle entity behind the last front or side contact, for the crash log. </summary>
    public long LastObstacleEntityId { get; private set; }

    public Contact Probe(IWorldAccessor world, Entity entity, EntityPos pos, TrackFrame frame, int lateralDirection)
    {
        LastObstacleEntityId = 0;
        var filter = new CollisionQueryFilter(CollisionLayer.Entity, EntityBehaviorTrackCollider.ObstacleLayer, 0, entity.EntityId);
        box.SetAndTranslate(entity.CollisionBox, pos.X, pos.Y, pos.Z);
        // The body above step height: the bottom lifted, the top kept (lifting the whole box could push it into a beam overhead).
        upper.Set(box.X1, box.Y1 + StepTolerance, box.Z1, box.X2, box.Y2, box.Z2);

        if (Touches(world, filter, pos.Dimension, frame.Fx, frame.Fz, front: true))
        {
            return Contact.Front;
        }

        if (lateralDirection != 0 && Touches(world, filter, pos.Dimension, frame.Rx * lateralDirection, frame.Rz * lateralDirection, front: false))
        {
            return Contact.Side;
        }

        return Contact.None;
    }

    /// <summary> Whether a short sweep along a direction meets a front face (or a side face) with the body above step height. </summary>
    private bool Touches(IWorldAccessor world, CollisionQueryFilter filter, int dimension, double dx, double dz, bool front)
    {
        // The cheap test first: anything at all in the way of the whole box.
        world.CollisionScene.Sweep(box, dx * ProbeDistance, 0, dz * ProbeDistance, dimension, hits, filter);
        if (FaceHit(front) == 0)
        {
            return false;
        }

        world.CollisionScene.Sweep(upper, dx * ProbeDistance, 0, dz * ProbeDistance, dimension, hits, filter);
        long obstacle = FaceHit(front);
        if (obstacle == 0)
        {
            return false;
        }

        LastObstacleEntityId = obstacle;
        return true;
    }

    /// <summary> The owner of the first hit on a vertical front face (local -Z) or side face (local ±X); 0 when none. </summary>
    private long FaceHit(bool front)
    {
        foreach (CollisionHit hit in hits)
        {
            Local(hit, out double lx, out double ly, out double lz);
            bool face = front ? lz < -FaceAlignment : Math.Abs(lx) > FaceAlignment;
            if (face && Math.Abs(ly) < MaxVerticalNormal)
            {
                return hit.Collider.OwnerEntityId;
            }
        }

        return 0;
    }

    private static void Local(CollisionHit hit, out double x, out double y, out double z) =>
        hit.Collider.Transform.InverseTransformDirection(hit.Normal.X, hit.Normal.Y, hit.Normal.Z, out x, out y, out z);
}
