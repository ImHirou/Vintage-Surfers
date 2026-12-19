using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using VintageSurfers.Entities;
using VintageSurfers.Track;

namespace VintageSurfers.Run;

/// <summary>
/// Drives the chasing shiver from the server, Subway Surfers style: right behind the runner at the start, then it falls
/// back out of sight; after a stumble it catches up and stays close while another stumble would be fatal; on a crash it
/// pounces. It runs on top of whatever obstacle is under it (a ray down through the Collision API), so it scrambles over
/// barricades and wagons. Clients interpolate its position like any other creature.
/// </summary>
internal sealed class ChaserDirector
{
    public const double Hidden = 30;
    public const double Close = 2.2;
    public const double Pounce = 0.8;
    public const double Opening = 3;
    /// <summary> Beside the runner's lane rather than straight behind, so it never hides the runner from the camera. </summary>
    public const double SideOffset = 1.1;

    private readonly ICoreServerAPI sapi;
    private readonly TrackPath track;
    private readonly List<CollisionHit> hits = new();
    private double gap = Close + 1;
    private double lateral = double.NaN;
    private double height = double.NaN;
    private double openingLeft = Opening;
    private double sinceStumble = double.PositiveInfinity;
    private bool pounce;
    private string animation = "";

    public ChaserDirector(ICoreServerAPI sapi, TrackPath track)
    {
        this.sapi = sapi;
        this.track = track;
    }

    public void OnStumble() => sinceStumble = 0;

    public void OnCrash() => pounce = true;

    public void OnRevive()
    {
        pounce = false;
        sinceStumble = double.PositiveInfinity;
    }

    public void Update(float dt, EntityTrackChaser chaser, Entity runner)
    {
        openingLeft = Math.Max(0, openingLeft - dt);
        sinceStumble += dt;
        double target = pounce ? Pounce : openingLeft > 0 || sinceStumble < RunnerController.StumbleMemory ? Close : Hidden;
        double rate = target < gap ? 16 : 5;
        gap = target < gap ? Math.Max(target, gap - rate * dt) : Math.Min(target, gap + rate * dt);

        (double s, double runnerLateral) = track.Project(runner.Pos.X, runner.Pos.Z);
        double wanted = runnerLateral + (runnerLateral > 0 ? -SideOffset : SideOffset) * (pounce ? 0 : 1);
        lateral = double.IsNaN(lateral) ? wanted : lateral + (wanted - lateral) * Math.Min(1, dt * 4);

        TrackFrame frame = track.FrameAt(s - gap);
        double x = frame.PointX(lateral), z = frame.PointZ(lateral);
        double ground = Surface(x, z, chaser.Pos.Dimension);
        height = double.IsNaN(height) || Math.Abs(ground - height) > 6 ? ground : height + (ground - height) * Math.Min(1, dt * 10);

        chaser.Pos.SetPos(x, height, z);
        chaser.Pos.Yaw = frame.Yaw;
        Animate(chaser, pounce ? "bite" : "run");
    }

    /// <summary> Top of the obstacles under a point, or the deck. </summary>
    private double Surface(double x, double z, int dimension)
    {
        double deck = track.DeckY + 1;
        var filter = new CollisionQueryFilter(CollisionLayer.Entity, EntityBehaviorTrackCollider.ObstacleLayer);
        sapi.World.CollisionScene.Raycast(new FastVec3d(x, deck + 5, z), new FastVec3d(0, -5, 0), dimension, hits, filter);
        double top = deck;
        foreach (CollisionHit hit in hits)
        {
            top = Math.Max(top, deck + 5 - 5 * hit.Fraction);
        }

        return top;
    }

    private void Animate(EntityTrackChaser chaser, string code)
    {
        if (animation == code)
        {
            return;
        }

        if (animation.Length > 0)
        {
            chaser.AnimManager.StopAnimation(animation);
        }

        animation = code;
        chaser.AnimManager.StartAnimation(code);
    }
}
