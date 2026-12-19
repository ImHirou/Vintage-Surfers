using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using VintageSurfers.Economy;
using VintageSurfers.Entities;
using VintageSurfers.Layout;
using VintageSurfers.Network;
using VintageSurfers.Track;
using VintageSurfers.WorldGen;
using static VintageSurfers.Track.TrackConstants;

namespace VintageSurfers.Run;

/// <summary>
/// Server side of a run: hands out run seeds, keeps the world generating ahead of the runner, banks the gears and the
/// record when the run ends and puts the runner back in the lobby. The runner's movement itself is client-side, like all
/// player movement in the game; the server only sanity-checks what the client reports.
/// </summary>
public sealed class RunDirector : ModSystem
{
    /// <summary> The corridor is generated this far ahead of a runner. </summary>
    public const double GenerateAhead = 512;
    /// <summary> Obstacles appear this far ahead (beyond the 128 block entity tracking range, so they are there in time). </summary>
    public const double SpawnAhead = 150;
    public const double DespawnBehind = 40;
    private const int ReturnDelayMs = 1500;

    private readonly Dictionary<string, ServerRun> runs = new();
    private readonly Random random = new();
    private ICoreServerAPI? sapi;
    private IServerNetworkChannel? channel;
    private TrackServer? trackServer;
    private int nextRunId = 1;
    private PatternDef[] patterns = Array.Empty<PatternDef>();

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    // After TrackServer (0.1), which owns the chunk loader.
    public override double ExecuteOrder() => 0.3;

    private sealed class ServerRun
    {
        public int Id;
        public long Seed;
        public double S;
        public int Gears;
        public long Score;
        public bool Crashed;
        public int Revives;
        public int ReviveCost = 1;
        public double LastTemporalS = double.NegativeInfinity;
        /// <summary> The backpack bag slot holding the booster glider, or -1. </summary>
        public int GliderSlot = -1;
        public long ChaserId;
        public ChaserDirector? Chaser;
        public RunLayout Layout = null!;
        /// <summary> Layout item id → obstacle entity id. </summary>
        public readonly Dictionary<int, long> Spawned = new();
        /// <summary> Items that must not appear any more (cleared for a revive or a glider landing). </summary>
        public readonly HashSet<int> Suppressed = new();
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        sapi = api;
        trackServer = api.ModLoader.GetModSystem<TrackServer>();
        patterns = PatternLibrary.Load(api);
        channel = api.Network.GetChannel(VintageSurfersModSystem.Domain)
            .SetMessageHandler<RunStartRequest>(OnStartRequest)
            .SetMessageHandler<RunEvent>(OnRunEvent);
        api.Event.PlayerNowPlaying += OnPlayerNowPlaying;
        api.Event.PlayerDisconnect += player =>
        {
            if (runs.Remove(player.PlayerUID, out ServerRun? run))
            {
                DespawnAll(run);
            }
        };
        api.Event.RegisterGameTickListener(_ => GenerateAheadOfRunners(), 500);
        api.Event.RegisterGameTickListener(_ => UpdateObstacles(), 200);
        api.Event.RegisterGameTickListener(UpdateChasers, 50);
        if (trackServer?.Loader != null)
        {
            trackServer.Loader.Progressed += BroadcastTrackStatus;
        }

        DebugCommands.Register(api, () => Track, () => patterns, Mod.Logger);
    }

    private TrackPath Track => trackServer!.Track!;

    private void OnPlayerNowPlaying(IServerPlayer player)
    {
        runs.Remove(player.PlayerUID);
        if (player.Entity != null && !InLobby(player))
        {
            ReturnToLobby(player);
        }

        if (trackServer?.Loader != null)
        {
            channel!.SendPacket(new TrackStatus { ReadyUpTo = trackServer.Loader.ReadyUpTo, Target = trackServer.Loader.Target }, player);
        }
    }

    private void OnStartRequest(IServerPlayer player, RunStartRequest request)
    {
        if (runs.ContainsKey(player.PlayerUID))
        {
            return;
        }

        if (runs.Count > 0)
        {
            player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get(VintageSurfersModSystem.Domain + ":run-busy"), EnumChatType.Notification);
            return;
        }

        var run = new ServerRun { Id = nextRunId++, Seed = random.NextInt64() };
        run.Layout = new RunLayout(run.Seed, patterns);
        runs[player.PlayerUID] = run;
        (run.S, _) = Track.Project(player.Entity.Pos.X, player.Entity.Pos.Z);
        trackServer?.Loader?.RequestUpTo(run.S + GenerateAhead);
        SpawnChaser(player, run);
        channel!.SendPacket(new RunStarted { RunId = run.Id, Seed = run.Seed, StartS = run.S, ReviveCost = run.ReviveCost }, player);
        Mod.Logger.Notification("run {0} started for {1} (seed {2})", run.Id, player.PlayerName, run.Seed);
    }

    private void OnRunEvent(IServerPlayer player, RunEvent runEvent)
    {
        if (!runs.TryGetValue(player.PlayerUID, out ServerRun? run) || run.Id != runEvent.RunId)
        {
            return;
        }

        // The client runs the physics; keep what it reports plausible.
        run.S = Math.Max(run.S, Math.Min(runEvent.S, run.S + 4096));
        run.Gears = Math.Clamp(runEvent.Gears, run.Gears, MaxGearsAt(run.S));
        run.Score = Math.Clamp(runEvent.Score, run.Score, (long)(Math.Max(0, run.S) * 20) + 1000);

        switch (runEvent.Kind)
        {
            case RunEventKind.Crash:
                run.Crashed = true;
                run.Chaser?.OnCrash();
                break;
            case RunEventKind.Stumble:
                run.Chaser?.OnStumble();
                break;
            case RunEventKind.Finish:
                EndRun(player, run);
                break;
            case RunEventKind.Temporal:
                // Rare by design: at most one every 60 blocks, whatever the client says.
                if (runEvent.S - run.LastTemporalS >= 60)
                {
                    run.LastTemporalS = runEvent.S;
                    var profile = new SurferProfile(player.Entity);
                    profile.TemporalGears += 1;
                }

                break;
            case RunEventKind.FlightStart:
                // Target is the landing point (S stays the runner's position).
                ClearObstacles(run, runEvent.Target - BoosterTuning.LandingClearBefore, runEvent.Target + BoosterTuning.LandingClearAfter);
                GiveGlider(player, run);
                break;
            case RunEventKind.FlightEnd:
                // Keep it until the landing is over: vanilla stops the glide on the first touch anyway.
                sapi!.Event.RegisterCallback(_ => TakeGlider(player, run), 1500);
                break;
            case RunEventKind.ReviveAccept:
                Revive(player, run);
                break;
        }
    }

    private static int MaxGearsAt(double s) => (int)Math.Max(0, s) + 400;

    private void Revive(IServerPlayer player, ServerRun run)
    {
        var profile = new SurferProfile(player.Entity);
        if (!run.Crashed || profile.TemporalGears < run.ReviveCost)
        {
            EndRun(player, run);
            return;
        }

        profile.TemporalGears -= run.ReviveCost;
        run.Revives++;
        run.ReviveCost *= 2;
        run.Crashed = false;
        run.Chaser?.OnRevive();
        ClearObstacles(run, run.S - 8, run.S + 30);
        channel!.SendPacket(new RunStarted { RunId = run.Id, Seed = run.Seed, StartS = run.S, ReviveCost = run.ReviveCost, Revived = true }, player);
        Mod.Logger.Notification("run {0}: {1} revived at {2:0} (next revive costs {3})", run.Id, player.PlayerName, run.S, run.ReviveCost);
    }

    /// <summary>
    /// The glider booster is a real vanilla glider in a bag slot: only then does the game unfold it on the runner's back
    /// and play the glide animation.
    /// </summary>
    private void GiveGlider(IServerPlayer player, ServerRun run)
    {
        if (run.GliderSlot >= 0)
        {
            return;
        }

        IInventory? bags = player.InventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
        Item? glider = sapi!.World.GetItem(new AssetLocation("game:glider"));
        if (bags == null || glider == null)
        {
            return;
        }

        for (int i = 0; i < Math.Min(4, bags.Count); i++)
        {
            if (bags[i] is { Empty: true } slot)
            {
                slot.Itemstack = new ItemStack(glider);
                slot.MarkDirty();
                run.GliderSlot = i;
                return;
            }
        }
    }

    private void TakeGlider(IServerPlayer player, ServerRun run)
    {
        if (run.GliderSlot < 0)
        {
            return;
        }

        IInventory? bags = player.InventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
        if (bags != null && run.GliderSlot < bags.Count && bags[run.GliderSlot] is { } slot && slot.Itemstack?.Collectible?.Code?.Path == "glider")
        {
            slot.Itemstack = null;
            slot.MarkDirty();
        }

        run.GliderSlot = -1;
    }

    private void EndRun(IServerPlayer player, ServerRun run)
    {
        runs.Remove(player.PlayerUID);
        DespawnAll(run);
        TakeGlider(player, run);
        var profile = new SurferProfile(player.Entity);
        bool record = run.Score > profile.BestScore;
        profile.Gears += run.Gears;
        profile.Runs += 1;
        if (record)
        {
            profile.BestScore = run.Score;
        }

        profile.BestDistance = Math.Max(profile.BestDistance, run.S);
        channel!.SendPacket(new RunEnded
        {
            RunId = run.Id,
            Score = run.Score,
            Gears = run.Gears,
            Distance = Math.Max(0, run.S),
            BestScore = profile.BestScore,
            NewRecord = record
        }, player);
        Mod.Logger.Notification("run {0} ended for {1}: score {2}, {3} gears, {4:0} blocks", run.Id, player.PlayerName,
            run.Score, run.Gears, run.S);
        sapi!.Event.RegisterCallback(_ => ReturnToLobby(player), ReturnDelayMs);
    }

    private bool InLobby(IServerPlayer player)
    {
        (double s, double l) = Track.Project(player.Entity.Pos.X, player.Entity.Pos.Z);
        return s >= LobbyStart && s <= StartLine && Math.Abs(l) < RoadHalfWidth && Math.Abs(player.Entity.Pos.Y - (Track.DeckY + 1)) < 3;
    }

    private void ReturnToLobby(IServerPlayer player)
    {
        if (player.Entity == null || runs.ContainsKey(player.PlayerUID))
        {
            return;
        }

        PlayerSpawnPos spawn = TrackServer.LobbySpawn(Track);
        player.Entity.TeleportToDouble(spawn.x + 0.5, spawn.y!.Value, spawn.z + 0.5, () =>
        {
            player.Entity.Pos.Yaw = spawn.yaw ?? 0;
        });
    }

    private void GenerateAheadOfRunners()
    {
        if (sapi == null || trackServer?.Loader == null)
        {
            return;
        }

        foreach ((string uid, ServerRun run) in runs)
        {
            if (sapi.World.PlayerByUid(uid) is IServerPlayer { Entity: not null } player)
            {
                (double s, _) = Track.Project(player.Entity.Pos.X, player.Entity.Pos.Z, run.S);
                run.S = Math.Max(run.S, s);
                trackServer.Loader.RequestUpTo(run.S + GenerateAhead);
            }
        }
    }

    /// <summary> Keeps the obstacles of every run in a window around its runner. </summary>
    private void UpdateObstacles()
    {
        if (sapi == null)
        {
            return;
        }

        foreach ((string uid, ServerRun run) in runs)
        {
            if (sapi.World.PlayerByUid(uid) is not IServerPlayer { Entity: not null } player)
            {
                continue;
            }

            (double s, _) = Track.Project(player.Entity.Pos.X, player.Entity.Pos.Z, run.S);
            foreach (LayoutItem item in run.Layout.ItemsBetween(s - DespawnBehind, s + SpawnAhead))
            {
                if (item.IsObstacle && !run.Spawned.ContainsKey(item.Id) && !run.Suppressed.Contains(item.Id) &&
                    item.S - ObstacleCatalog.Length(item.Obstacle) / 2 > s + 2)
                {
                    SpawnObstacle(run, item);
                }
            }

            var gone = new List<int>();
            foreach ((int itemId, long entityId) in run.Spawned)
            {
                LayoutItem? item = FindItem(run, itemId, s);
                if (item == null || item.Value.S + ObstacleCatalog.Length(item.Value.Obstacle) / 2 < s - DespawnBehind)
                {
                    sapi.World.DespawnNow(entityId);
                    gone.Add(itemId);
                }
            }

            foreach (int itemId in gone)
            {
                run.Spawned.Remove(itemId);
            }
        }
    }

    private static LayoutItem? FindItem(ServerRun run, int itemId, double s)
    {
        foreach (LayoutItem item in run.Layout.ItemsBetween(s - DespawnBehind - 64, s + SpawnAhead))
        {
            if (item.Id == itemId)
            {
                return item;
            }
        }

        return null;
    }

    private void SpawnObstacle(ServerRun run, LayoutItem item)
    {
        Entity? entity = ObstacleSpawner.Spawn(sapi!, Track, item, run.Id, Mod.Logger);
        if (entity != null)
        {
            run.Spawned[item.Id] = entity.EntityId;
        }
    }

    /// <summary> Removes the obstacles standing in an interval and keeps them from coming back (revives, glider landings). </summary>
    private void ClearObstacles(ServerRun run, double s0, double s1)
    {
        foreach (LayoutItem item in run.Layout.ItemsBetween(s0 - 16, s1 + 16))
        {
            if (!item.IsObstacle || item.S + ObstacleCatalog.Length(item.Obstacle) / 2 < s0 || item.S - ObstacleCatalog.Length(item.Obstacle) / 2 > s1)
            {
                continue;
            }

            run.Suppressed.Add(item.Id);
            if (run.Spawned.Remove(item.Id, out long entityId))
            {
                sapi!.World.DespawnNow(entityId);
            }
        }
    }

    /// <summary> The shiver: spawned behind the runner in the lobby, scripted from then on. </summary>
    private void SpawnChaser(IServerPlayer player, ServerRun run)
    {
        EntityProperties? type = sapi!.World.GetEntityType(new AssetLocation(EntityTrackChaser.EntityCode));
        if (type == null || sapi.World.ClassRegistry.CreateEntity(type) is not EntityTrackChaser chaser)
        {
            Mod.Logger.Error("Missing chaser entity type {0}", EntityTrackChaser.EntityCode);
            return;
        }

        TrackFrame frame = Track.FrameAt(run.S - 3);
        chaser.Pos.SetPos(frame.X, Track.DeckY + 1, frame.Z);
        chaser.Pos.Yaw = frame.Yaw;
        chaser.OwnerUid = player.PlayerUID;
        sapi.World.SpawnEntity(chaser);
        run.ChaserId = chaser.EntityId;
        run.Chaser = new ChaserDirector(sapi, Track);
    }

    private void UpdateChasers(float dt)
    {
        foreach ((string uid, ServerRun run) in runs)
        {
            if (run.Chaser != null && sapi!.World.GetEntityById(run.ChaserId) is EntityTrackChaser chaser &&
                sapi.World.PlayerByUid(uid)?.Entity is { } runner)
            {
                run.Chaser.Update(dt, chaser, runner);
            }
        }
    }

    private void DespawnAll(ServerRun run)
    {
        if (run.ChaserId != 0)
        {
            sapi?.World.DespawnNow(run.ChaserId);
            run.ChaserId = 0;
        }

        foreach (long entityId in run.Spawned.Values)
        {
            sapi?.World.DespawnNow(entityId);
        }

        run.Spawned.Clear();
    }

    private void BroadcastTrackStatus()
    {
        if (sapi == null || trackServer?.Loader == null)
        {
            return;
        }

        var status = new TrackStatus { ReadyUpTo = trackServer.Loader.ReadyUpTo, Target = trackServer.Loader.Target };
        channel!.BroadcastPacket(status);
    }
}
