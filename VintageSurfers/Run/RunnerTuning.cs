using System;

namespace VintageSurfers.Run;

public enum RunPhase
{
    /// <summary> Standing on the lobby plaza, waiting for the start key. </summary>
    Lobby,
    /// <summary> Start requested, waiting for the server's run seed. </summary>
    Starting,
    Running,
    /// <summary> Hit an obstacle; the revive window is open. </summary>
    Crashed,
    /// <summary> The run is over; results are shown until the runner is back in the lobby. </summary>
    Ended
}

/// <summary> Feel of the runner. Speeds are in blocks per second; the physics works in blocks per 1/60 s tick. </summary>
public static class RunnerTuning
{
    public const double StartSpeed = 10;
    public const double SpeedGain = 12;
    public const double SpeedScale = 2500;
    public const double SpeedCap = 22;
    /// <summary> How quickly the runner reaches the target speed (start, after a stop for loading chunks). </summary>
    public const double Acceleration = 24;
    public const double Braking = 40;

    /// <summary> Lane changes: proportional pull towards the lane centre, capped. About 0.2 s per lane. </summary>
    public const double LaneGain = 16;
    public const double LaneSpeed = 16;

    /// <summary> 9 b/s clears about 1.7 blocks with vanilla gravity and drag; the boots clear 4.3 (walls, roofs). </summary>
    public const double JumpSpeed = 9.0;
    public const double SuperJumpSpeed = 14.0;
    public const float JumpBuffer = 0.15f;
    public const float CoyoteTime = 0.1f;

    public const float SlideSeconds = 0.65f;
    public const float SlideCollisionHeight = 0.9f;
    /// <summary> The slide pose: a client-side animation added to the Seraph shape by assets/vintagesurfers/patches/seraph-slide.json. </summary>
    public const string SlideAnimationCode = "vsurfslide";
    /// <summary> How far behind the runner's feet the slide pose carries the back of the head (blocks). </summary>
    public const double SlideHeadLag = 0.45;
    public const double FastFallSpeed = 16;

    /// <summary> The runner slows to a stop rather than hit a chunk that is not loaded yet (it is solid to physics). </summary>
    public const double ChunkLookAhead = 24;

    public const int CameraDistance = 6;
    /// <summary> π is level; a little more looks down at the road ahead. </summary>
    public const float CameraPitch = (float)(Math.PI + 0.23);
    /// <summary> The camera turns with the track this far ahead of the runner. </summary>
    public const double CameraLookAhead = 8;

    /// <summary> Target running speed at an arc length. Depends only on s, so both sides agree on it. </summary>
    public static double SpeedAt(double s) => Math.Min(SpeedCap, StartSpeed + SpeedGain * (1 - Math.Exp(-Math.Max(0, s) / SpeedScale)));
}
