using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using VintageSurfers.Economy;
using VintageSurfers.Layout;
using VintageSurfers.Network;
using VintageSurfers.Track;
using static VintageSurfers.Run.RunnerTuning;

namespace VintageSurfers.Run;

/// <summary>
/// The local runner. Its <see cref="PhysicsStep"/> runs inside the player's fixed 1/60 s physics steps, after the vanilla
/// modules and before collision: it sets the horizontal motion along the track and towards the lane, triggers jumps,
/// slides, fast falls and the glider flight. Vanilla gravity, collision against terrain and the Collision API colliders,
/// step-up and landing on obstacle roofs all stay untouched.
/// </summary>
public sealed class RunnerController
{
    /// <summary> A second stumble within this many seconds of the first gets the runner caught. </summary>
    public const double StumbleMemory = 8;

    private readonly ICoreClientAPI capi;
    private readonly TrackPath track;
    private readonly Action<RunEvent> send;
    private readonly BlockPos probe = new(0);
    private readonly CrashDetector detector = new();
    private readonly List<(double From, double To)> clearedZones = new();

    private PatternDef[] patterns = Array.Empty<PatternDef>();
    private double lastSentS;
    private float progressTimer;
    private float jumpBuffer;
    private float coyote;
    private float slideTimer;
    private int blockedTicks;
    private float stumbleCooldown;
    private double lastStumbleTime = double.NegativeInfinity;
    private double runTime;

    public RunnerController(ICoreClientAPI capi, TrackPath track, Action<RunEvent> send)
    {
        this.capi = capi;
        this.track = track;
        this.send = send;
    }

    public RunPhase Phase { get; private set; } = RunPhase.Lobby;
    public int RunId { get; private set; }
    public long Seed { get; private set; }
    /// <summary> This run's obstacles and pickups (the same the server builds from the seed). </summary>
    public RunLayout? Layout { get; private set; }
    public int ReviveCost { get; private set; } = 1;

    /// <summary> Arc length of the runner. </summary>
    public double S { get; private set; } = TrackConstants.SpawnS;
    public double Lateral { get; private set; }
    public int Lane { get; private set; }
    public int PreviousLane { get; private set; }
    /// <summary> Current forward speed, blocks per second. </summary>
    public double Speed { get; private set; }
    public double Distance { get; private set; }
    public double Score { get; private set; }
    public int BaseMultiplier { get; private set; } = 1;
    public int Multiplier => BaseMultiplier * (MultiplierTime > 0 ? 2 : 1);
    public int Gears { get; private set; }
    public int TemporalFound { get; private set; }
    public bool WaitingForChunks { get; private set; }
    public bool Sliding => slideTimer > 0;

    // Boosters
    public float MagnetTime { get; private set; }
    public float BootsTime { get; private set; }
    public float MultiplierTime { get; private set; }
    public float FlightTime { get; private set; }
    public bool Flying => FlightTime > 0;
    public bool MagnetActive => MagnetTime > 0;
    /// <summary> Where the current flight began and ends; air gears float in between. </summary>
    public (double From, double To) FlightSpan { get; private set; }

    /// <summary> Seconds since the last stumble (infinity if none this run). </summary>
    public double SinceStumble => runTime - lastStumbleTime;

    public RunEnded? LastResult { get; private set; }

    public event Action? PhaseChanged;
    public event Action? Crashed;
    /// <summary> Clipped an obstacle sideways and bounced back to the previous lane. </summary>
    public event Action? Stumbled;
    /// <summary> Something was picked up; the HUD and sounds react. </summary>
    public event Action<LayoutItem, string?>? Collected;
    public event Action? FlightStarted;

    public void SetPatterns(PatternDef[] loaded) => patterns = loaded;

    /// <summary> Obstacles were removed here (glider landing, revive); roof pickups above them vanish too. </summary>
    public bool IsCleared(double s) => clearedZones.Exists(zone => s >= zone.From && s <= zone.To);

    #region Run lifecycle

    /// <summary> Lobby key press. The server answers with <see cref="OnRunStarted"/>. </summary>
    public void RequestStart()
    {
        if (Phase == RunPhase.Lobby)
        {
            SetPhase(RunPhase.Starting);
        }
    }

    public void OnRunStarted(RunStarted started)
    {
        EntityPos pos = capi.World.Player.Entity.Pos;
        (S, Lateral) = track.Project(pos.X, pos.Z);
        ReviveCost = started.ReviveCost;
        if (started.Revived)
        {
            clearedZones.Add((S - 8, S + 30));
            // The server despawns these too, but its despawns may arrive after this packet: without their colliders
            // gone the runner would crash into the very obstacle it just crashed into.
            RemoveObstaclesLocally(S - 8, S + 30);
            // A fresh start: an old stumble does not count towards being caught.
            lastStumbleTime = double.NegativeInfinity;
        }
        else
        {
            RunId = started.RunId;
            Seed = started.Seed;
            Layout = new RunLayout(started.Seed, patterns);
            clearedZones.Clear();
            Distance = Score = 0;
            Gears = TemporalFound = 0;
            Lane = PreviousLane = 0;
            MagnetTime = BootsTime = MultiplierTime = FlightTime = 0;
            runTime = 0;
            lastStumbleTime = double.NegativeInfinity;
            BaseMultiplier = 1 + new SurferProfile(capi.World.Player.Entity).UpgradeLevel(BoosterTuning.ScoreUpgradeKey);
        }

        lastSentS = S;
        Speed = 0;
        blockedTicks = 0;
        stumbleCooldown = 0;
        jumpBuffer = slideTimer = 0;
        SetPhase(RunPhase.Running);
    }

    private void RemoveObstaclesLocally(double s0, double s1)
    {
        EntityPos pos = capi.World.Player.Entity.Pos;
        foreach (Entity obstacle in capi.World.GetEntitiesAround(pos.XYZ, 48, 12, entity => entity is Entities.EntityTrackObstacle))
        {
            (double s, _) = track.Project(obstacle.Pos.X, obstacle.Pos.Z, S);
            double half = obstacle.Properties.Attributes?["obstacleKind"].AsString() is { } kind &&
                          Enum.TryParse(kind, true, out ObstacleKind parsed) ? ObstacleCatalog.Length(parsed) / 2 : 4;
            if (s + half >= s0 && s - half <= s1)
            {
                obstacle.GetBehavior<Entities.EntityBehaviorTrackCollider>()?.RemoveColliders();
            }
        }
    }

    public void OnRunEnded(RunEnded ended)
    {
        LastResult = ended;
        FlightTime = 0;
        SetPhase(RunPhase.Ended);
    }

    /// <summary> Back on the lobby plaza (teleported by the server), ready for another run. </summary>
    public void ReturnToLobby()
    {
        if (Phase is RunPhase.Ended or RunPhase.Starting)
        {
            SetPhase(RunPhase.Lobby);
        }
    }

    /// <summary> What the runner hit last (obstacle code), or why it stopped. For logs. </summary>
    public string LastHit { get; private set; } = "";

    /// <summary> Body state at the last crash, for logs: height above the deck, on ground, vertical speed, since the last jump. </summary>
    public string LastCrashState { get; private set; } = "";

    /// <summary> Raised when a jump actually leaves the ground (s, whether the runner stood on something). For logs. </summary>
    public event Action<double>? Jumped;

    private double lastJumpTime = double.NegativeInfinity;
    private EntityPos? lastPos;
    private Entity? lastEntity;

    public void Crash()
    {
        if (Phase != RunPhase.Running)
        {
            return;
        }

        LastHit = capi.World.GetEntityById(detector.LastObstacleEntityId)?.Code?.ToShortString() ?? "terrain or unloaded chunk";
        if (lastPos != null && lastEntity != null)
        {
            LastCrashState = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "height {0:0.00}, onGround {1}, motionY {2:0.000}, since jump {3:0.00}s, sliding {4}, jumpBuffer {5:0.00}",
                lastPos.Y - (track.DeckY + 1), lastEntity.OnGround, lastPos.Motion.Y, runTime - lastJumpTime, Sliding, jumpBuffer);
        }

        Speed = 0;
        FlightTime = 0;
        SetPhase(RunPhase.Crashed);
        Send(RunEventKind.Crash);
        Crashed?.Invoke();
    }

    /// <summary> Spends temporal gears to continue (the server checks the bank and answers with a revived start). </summary>
    public void AcceptRevive()
    {
        if (Phase == RunPhase.Crashed)
        {
            Send(RunEventKind.ReviveAccept);
        }
    }

    /// <summary> Ends a crashed run (no revive). </summary>
    public void Finish()
    {
        if (Phase is RunPhase.Crashed or RunPhase.Running)
        {
            Send(RunEventKind.Finish);
        }
    }

    private void SetPhase(RunPhase phase)
    {
        if (Phase == phase)
        {
            return;
        }

        Phase = phase;
        PhaseChanged?.Invoke();
    }

    private void Send(RunEventKind kind, int value = 0, double? s = null, double target = 0) =>
        send(new RunEvent { RunId = RunId, Kind = kind, S = s ?? S, Gears = Gears, Score = (long)Score, Value = value, Target = target });

    #endregion

    #region Input

    public void MoveLeft() => ChangeLane(-1);

    public void MoveRight() => ChangeLane(1);

    private void ChangeLane(int direction)
    {
        int lane = Math.Clamp(Lane + direction, TrackConstants.MinLane, TrackConstants.MaxLane);
        if (Phase != RunPhase.Running || lane == Lane)
        {
            return;
        }

        PreviousLane = Lane;
        Lane = lane;
        PlaySound("game:sounds/effect/swoosh", 0.35f);
    }

    /// <summary> Bounces back to the lane the runner came from (side hit). </summary>
    public void RevertLane() => (Lane, PreviousLane) = (PreviousLane, Lane);

    public void Jump()
    {
        if (Phase == RunPhase.Lobby)
        {
            RequestStart();
        }
        else if (Phase == RunPhase.Running && !Flying)
        {
            jumpBuffer = JumpBuffer;
        }
    }

    public void Slide()
    {
        if (Phase == RunPhase.Running && !Flying)
        {
            slideTimer = SlideSeconds;
        }
    }

    #endregion

    #region Pickups and boosters

    /// <summary> Called by the pickup field when the runner touches a gear, a temporal gear or a booster. </summary>
    public void Collect(LayoutItem item)
    {
        if (Phase != RunPhase.Running)
        {
            return;
        }

        string? message = null;
        switch (item.Type)
        {
            case LayoutItemType.Gear:
                Gears++;
                PlaySound("game:sounds/player/coin" + (1 + Math.Abs(item.Id) % 6), 0.5f);
                break;
            case LayoutItemType.TemporalGear:
                TemporalFound++;
                Send(RunEventKind.Temporal, 1, item.S);
                PlaySound("game:sounds/held/ui-inventory/temporalgear/ui-temporalgear1", 0.8f);
                message = Lang.Get(VintageSurfersModSystem.Domain + ":pickup-temporal");
                break;
            case LayoutItemType.Booster:
                message = Activate(item);
                break;
        }

        Collected?.Invoke(item, message);
    }

    private string? Activate(LayoutItem item)
    {
        const string domain = VintageSurfersModSystem.Domain;
        float duration = BoosterTuning.Duration(item.Booster, UpgradeLevel(item.Booster));
        PlaySound("game:sounds/effect/gears", 0.6f);
        Send(RunEventKind.Booster, (int)item.Booster, item.S);
        switch (item.Booster)
        {
            case BoosterKind.Magnet:
                MagnetTime = Math.Max(MagnetTime, duration);
                break;
            case BoosterKind.Boots:
                BootsTime = Math.Max(BootsTime, duration);
                break;
            case BoosterKind.Multiplier:
                MultiplierTime = Math.Max(MultiplierTime, duration);
                break;
            case BoosterKind.Glider:
                StartFlight(duration);
                break;
            case BoosterKind.Box:
                return OpenBox(item);
        }

        return Lang.Get($"{domain}:booster-{item.Booster.ToString().ToLowerInvariant()}");
    }

    private void StartFlight(float duration)
    {
        if (Flying)
        {
            FlightTime += duration;
            FlightSpan = (FlightSpan.From, BoosterTuning.LandingS(S, FlightTime));
            Send(RunEventKind.FlightStart, target: FlightSpan.To);
            clearedZones.Add((FlightSpan.To - BoosterTuning.LandingClearBefore, FlightSpan.To + BoosterTuning.LandingClearAfter));
            return;
        }

        FlightTime = duration;
        slideTimer = 0;
        double landing = BoosterTuning.LandingS(S, duration);
        FlightSpan = (S, landing);
        clearedZones.Add((landing - BoosterTuning.LandingClearBefore, landing + BoosterTuning.LandingClearAfter));
        // The server clears the landing zone and puts a glider in the first free bag slot, so it unfolds on the back.
        Send(RunEventKind.FlightStart, target: landing);
        PlaySound("game:sounds/effect/gliding", 0.7f);
        FlightStarted?.Invoke();
    }

    /// <summary> A crate: mostly gears, sometimes a temporal gear. Rolled from the run seed, like everything else. </summary>
    private string OpenBox(LayoutItem item)
    {
        const string domain = VintageSurfersModSystem.Domain;
        TrackRng rng = TrackRng.For(Seed, 0xB0C5, item.Id);
        if (rng.Chance(0.1))
        {
            TemporalFound++;
            Send(RunEventKind.Temporal, 1, item.S);
            return Lang.Get($"{domain}:box-temporal");
        }

        int gears = 20 + rng.NextInt(131);
        Gears += gears;
        return Lang.Get($"{domain}:box-gears", gears);
    }

    private int UpgradeLevel(BoosterKind kind) =>
        new SurferProfile(capi.World.Player.Entity).UpgradeLevel(BoosterTuning.UpgradeKey(kind));

    private void TickBoosters(float dt)
    {
        MagnetTime = Math.Max(0, MagnetTime - dt);
        BootsTime = Math.Max(0, BootsTime - dt);
        MultiplierTime = Math.Max(0, MultiplierTime - dt);
    }

    #endregion

    /// <summary> Per render frame: progress reports and bookkeeping that need no physics step. </summary>
    public void OnFrame(float dt)
    {
        if (Phase != RunPhase.Running)
        {
            return;
        }

        progressTimer += dt;
        if (progressTimer >= 1f)
        {
            progressTimer = 0;
            if (Math.Abs(S - lastSentS) > 0.5)
            {
                lastSentS = S;
                Send(RunEventKind.Progress);
            }
        }
    }

    /// <summary> One 1/60 s physics step of the local player, after the vanilla modules and before collision. </summary>
    public void PhysicsStep(float dt, Entity entity, EntityPos pos, EntityControls controls)
    {
        bool running = Phase == RunPhase.Running;
        controls[EnumEntityAction.Forward] = running;
        controls[EnumEntityAction.Sprint] = running && !Sliding;
        // On the ground only (with the coyote grace for bumps): a slide pressed in the air is a fast drop, and the
        // leaning-back pose in mid-air reads as being knocked back. The vanilla falling animation shows until landing.
        ShowSlidePose(entity, running && Sliding && (entity.OnGround || coyote > 0));
        if (!running)
        {
            // In the lobby, while starting, after a crash: stand still.
            pos.Motion.X = 0;
            pos.Motion.Z = 0;
            controls.WalkVector.Set(0, 0, 0);
            controls[EnumEntityAction.Glide] = false;
            return;
        }

        lastPos = pos;
        lastEntity = entity;
        (double s, double lateral) = track.Project(pos.X, pos.Z, S);
        double advanced = s - S;
        S = s;
        Lateral = lateral;
        if (advanced > 0)
        {
            Distance += advanced;
            Score += advanced * Multiplier;
        }

        runTime += dt;
        stumbleCooldown -= dt;
        TickBoosters(dt);

        TrackFrame frame = track.FrameAt(s);
        double towardsLane = TrackConstants.LaneOffset(Lane) - lateral;
        int lateralDirection = Math.Abs(towardsLane) > 0.15 ? Math.Sign(towardsLane) : 0;
        switch (detector.Probe(capi.World, entity, pos, frame, lateralDirection))
        {
            case CrashDetector.Contact.Front:
                Crash();
                return;
            case CrashDetector.Contact.Side when stumbleCooldown <= 0:
                Stumble();
                if (Phase != RunPhase.Running)
                {
                    return;
                }

                break;
        }

        DetectBlocked(advanced, dt);
        if (Phase != RunPhase.Running)
        {
            return;
        }

        WaitingForChunks = !ChunkLoaded(s + ChunkLookAhead);
        double target = WaitingForChunks ? 0 : SpeedAt(s);
        Speed = target > Speed ? Math.Min(target, Speed + Acceleration * dt) : Math.Max(target, Speed - Braking * dt);

        double toLane = TrackConstants.LaneOffset(Lane) - lateral;
        double lateralSpeed = Math.Clamp(toLane * LaneGain, -LaneSpeed, LaneSpeed);
        double motionX = (Speed * frame.Fx + lateralSpeed * frame.Rx) * dt;
        double motionZ = (Speed * frame.Fz + lateralSpeed * frame.Rz) * dt;
        pos.Motion.X = motionX;
        pos.Motion.Z = motionZ;
        // Step-up onto low ledges follows the walk vector.
        controls.WalkVector.Set(motionX, 0, motionZ);

        if (Flying)
        {
            Fly(dt, pos, controls);
            return;
        }

        controls[EnumEntityAction.Glide] = false;
        coyote = entity.OnGround ? CoyoteTime : coyote - dt;
        if (jumpBuffer > 0)
        {
            jumpBuffer -= dt;
            if (coyote > 0)
            {
                pos.Motion.Y = (BootsTime > 0 ? SuperJumpSpeed : JumpSpeed) * dt;
                coyote = 0;
                jumpBuffer = 0;
                slideTimer = 0;
                lastJumpTime = runTime;
                Jumped?.Invoke(S);
            }
        }

        if (slideTimer > 0)
        {
            slideTimer -= dt;
            // Keep sliding while still under a beam: standing up there would push the head into its collider.
            if (slideTimer <= 0 && ObstacleOverhead(pos))
            {
                slideTimer = 2 * dt;
            }

            if (!entity.OnGround && pos.Motion.Y > -FastFallSpeed * dt)
            {
                pos.Motion.Y = -FastFallSpeed * dt;
            }
        }
    }

    private static readonly string[] SlidePoseElements =
    {
        "LowerTorso", "UpperTorso", "Head", "UpperArmR", "LowerArmR", "UpperArmL", "LowerArmL", "UpperFootL", "LowerFootL", "UpperFootR", "LowerFootR"
    };

    /// <summary> The slide pose, weighted to override the running animations on every element it moves. </summary>
    private static readonly AnimationMetaData SlidePose = new AnimationMetaData
    {
        Code = SlideAnimationCode,
        Animation = SlideAnimationCode,
        ClientSide = true,
        BlendMode = EnumAnimationBlendMode.Average,
        EaseInSpeed = 14,
        EaseOutSpeed = 8,
        ElementWeight = SlidePoseElements.ToDictionary(name => name, _ => 80f),
        ElementBlendMode = SlidePoseElements.ToDictionary(name => name, _ => EnumAnimationBlendMode.Average, StringComparer.OrdinalIgnoreCase)
    }.Init();

    private bool slidePoseShown;

    private void ShowSlidePose(Entity entity, bool show)
    {
        if (show == slidePoseShown || entity.AnimManager == null)
        {
            return;
        }

        slidePoseShown = show;
        if (show)
        {
            entity.AnimManager.StartAnimation(SlidePose);
        }
        else
        {
            entity.AnimManager.StopAnimation(SlidePose.Code);
        }
    }

    private readonly Cuboidd overhead = new();

    /// <summary>
    /// Whether standing up now would meet an obstacle: the standing box, stretched back to where the slide pose
    /// carries the head (a little behind the feet), so the drawn head never rises into a beam either.
    /// </summary>
    private bool ObstacleOverhead(EntityPos pos)
    {
        TrackFrame frame = track.FrameAt(S);
        double backX = pos.X - frame.Fx * SlideHeadLag, backZ = pos.Z - frame.Fz * SlideHeadLag;
        overhead.Set(Math.Min(pos.X, backX) - 0.3, pos.Y + SlideCollisionHeight, Math.Min(pos.Z, backZ) - 0.3,
            Math.Max(pos.X, backX) + 0.3, pos.Y + 1.9, Math.Max(pos.Z, backZ) + 0.3);
        var filter = new CollisionQueryFilter(CollisionLayer.Entity, Entities.EntityBehaviorTrackCollider.ObstacleLayer);
        return capi.World.CollisionScene.IntersectsAny(overhead, pos.Dimension, false, filter);
    }

    /// <summary> Climb to the flight altitude, hold it, sink for the last second. The glider is drawn by vanilla. </summary>
    private void Fly(float dt, EntityPos pos, EntityControls controls)
    {
        FlightTime -= dt;
        double ground = track.DeckY + 1;
        double target = FlightTime > BoosterTuning.DescentSeconds ? ground + BoosterTuning.FlightAltitude : ground;
        double vertical = Math.Clamp((target - pos.Y) * 3.5, -6, 9);
        pos.Motion.Y = vertical * dt;

        bool gliding = HasGlider() && pos.Y > ground + 1.5;
        controls[EnumEntityAction.Glide] = gliding;
        if (gliding)
        {
            controls.IsFlying = true;
        }

        if (FlightTime <= 0)
        {
            FlightTime = 0;
            controls[EnumEntityAction.Glide] = false;
            Send(RunEventKind.FlightEnd);
        }
    }

    private bool HasGlider()
    {
        IInventory? bags = capi.World.Player.InventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
        if (bags == null)
        {
            return false;
        }

        for (int i = 0; i < Math.Min(4, bags.Count); i++)
        {
            if (bags[i]?.Itemstack?.Collectible is ItemGlider)
            {
                return true;
            }
        }

        return false;
    }

    private void Stumble()
    {
        stumbleCooldown = 0.6f;
        RevertLane();
        bool caught = SinceStumble < StumbleMemory;
        lastStumbleTime = runTime;
        Send(RunEventKind.Stumble, caught ? 1 : 0);
        PlaySound("game:sounds/thud", 0.7f);
        Stumbled?.Invoke();
        if (caught)
        {
            Crash();
        }
    }

    /// <summary> Fallback crash: the runner pushes forward but hardly moves, whatever stops it. </summary>
    private void DetectBlocked(double advanced, float dt)
    {
        double expected = Speed * dt;
        if (expected > 3 * dt && advanced < expected * 0.2)
        {
            if (++blockedTicks >= 6)
            {
                blockedTicks = 0;
                Crash();
                LastHit += " (blocked)";
            }
        }
        else
        {
            blockedTicks = 0;
        }
    }

    private bool ChunkLoaded(double aheadS)
    {
        TrackFrame ahead = track.FrameAt(aheadS);
        probe.Set((int)Math.Floor(ahead.X), track.DeckY + 1, (int)Math.Floor(ahead.Z));
        return capi.World.BlockAccessor.GetChunkAtBlockPos(probe) != null;
    }

    private void PlaySound(string location, float volume) =>
        capi.World.PlaySoundAt(new AssetLocation(location), capi.World.Player.Entity, null, true, 16, volume);
}
