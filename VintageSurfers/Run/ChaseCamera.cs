using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using VintageSurfers.Entities;
using VintageSurfers.Track;
using static VintageSurfers.Run.RunnerTuning;

namespace VintageSurfers.Run;

/// <summary>
/// Third-person chase camera locked to the track: behind and slightly above the runner, turning with the track a few blocks
/// ahead. Mouse look is off. The view is the same in the lobby, which also keeps it inside the generation frustum.
/// The vanilla camera only keeps out of blocks; the obstacles are colliders, so a ray at camera height back along the
/// track pulls the camera in front of anything behind the runner (a wall in the lane it just moved into) and lets it
/// ease back out after. It rides high enough to pass over arches and trains.
/// </summary>
internal sealed class ChaseCamera : IRenderer
{
    private static readonly AccessTools.FieldRef<Camera, EnumCameraMode> CameraMode =
        AccessTools.FieldRefAccess<Camera, EnumCameraMode>("CameraMode");
    private static readonly AccessTools.FieldRef<PlayerCamera, float> TargetDistance =
        AccessTools.FieldRefAccess<PlayerCamera, float>("targetCameraDistance");

    private readonly ICoreClientAPI capi;
    private readonly TrackPath track;
    private readonly RunnerController runner;
    private float yaw = float.NaN;
    private double distance = CameraDistance;
    private readonly List<CollisionHit> hits = new();

    public ChaseCamera(ICoreClientAPI capi, TrackPath track, RunnerController runner)
    {
        this.capi = capi;
        this.track = track;
        this.runner = runner;
        // F5 would cycle to first person or the overhead view.
        capi.Input.SetHotKeyHandler("cyclecamera", _ => true);
    }

    /// <summary> After the mouse is read and before the player physics (0.02) and the camera (0.03) use the angles. </summary>
    public double RenderOrder => 0.015;

    public int RenderRange => 0;

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (capi.World is not ClientMain game || game.EntityPlayer == null || game.MainCamera == null)
        {
            return;
        }

        PlayerCamera camera = game.MainCamera;
        CameraMode(camera) = EnumCameraMode.ThirdPerson;
        game.AllowCameraControl = false;

        var pos = game.EntityPlayer.Pos;
        (double s, _) = track.Project(pos.X, pos.Z, runner.S);
        double clear = ClearDistance(game.EntityPlayer, s);
        // In at once, out gently.
        distance = clear < distance ? clear : distance + (clear - distance) * Math.Min(1, deltaTime * 2.5);
        // The limits are whole blocks; the distance itself is set exactly (vanilla eases it towards its target).
        camera.TppCameraDistanceMin = 1;
        camera.TppCameraDistanceMax = CameraDistance;
        camera.Tppcameradistance = (float)distance;
        TargetDistance(camera) = (float)distance;
        float target = track.FrameAt(s + CameraLookAhead).Yaw;
        yaw = float.IsNaN(yaw) ? target : yaw + GameMath.AngleRadDistance(yaw, target) * Math.Min(1f, deltaTime * 6f);

        capi.Input.MouseYaw = yaw;
        capi.Input.MousePitch = CameraPitch;
        // The mouse pitch is re-read from the entity every frame.
        pos.Pitch = CameraPitch;
    }

    /// <summary> How far back the camera can sit before an obstacle collider is in the way, along the track at camera height. </summary>
    private double ClearDistance(Vintagestory.API.Common.Entities.Entity player, double s)
    {
        double tilt = CameraPitch - Math.PI;
        double back = CameraDistance * Math.Cos(tilt);
        double height = player.Pos.Y + player.Properties.EyeHeight + CameraDistance * Math.Sin(tilt);
        TrackFrame frame = track.FrameAt(s);
        var filter = new CollisionQueryFilter(CollisionLayer.Entity, EntityBehaviorTrackCollider.ObstacleLayer, 0, player.EntityId);
        capi.World.CollisionScene.Raycast(new FastVec3d(player.Pos.X, height, player.Pos.Z),
            new FastVec3d(-frame.Fx * back, 0, -frame.Fz * back), player.Pos.Dimension, hits, filter);
        double fraction = 1;
        foreach (CollisionHit hit in hits)
        {
            fraction = Math.Min(fraction, hit.Fraction);
        }

        return fraction >= 1 ? CameraDistance : Math.Max(1.2, CameraDistance * fraction - 0.5);
    }

    public void Dispose()
    {
        if (capi.World is ClientMain game)
        {
            game.AllowCameraControl = true;
        }
    }
}
