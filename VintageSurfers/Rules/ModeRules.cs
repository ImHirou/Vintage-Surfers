using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.GameContent;
using VintageSurfers.Track;
using static VintageSurfers.Track.TrackConstants;
using VintageSurfers.Entities;

namespace VintageSurfers.Rules;

/// <summary>
/// Server rules of a Vintage Surfers world: runners take no damage and never get hungry or cold (they start naked),
/// the clock stands still at mid-morning, the world cannot be dug up or built on, and nothing spawns or loiters on the road.
/// </summary>
public sealed class ModeRules : ModSystem
{
    private const string TimeModifier = VintageSurfersModSystem.Domain;
    private const float FrozenHour = 10f;

    private ICoreServerAPI? sapi;
    private TrackPath? track;

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        sapi = api;
        track = api.ModLoader.GetModSystem<VintageSurfersModSystem>()!.Track;

        api.Event.PlayerJoin += OnPlayerEntityReady;
        api.Event.PlayerRespawn += OnPlayerEntityReady;
        api.Event.CanPlaceOrBreakBlock += CanPlaceOrBreak;
        api.Event.OnTrySpawnEntity += OnTrySpawnEntity;
        api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, FreezeTime);
        api.Event.RegisterGameTickListener(KeepComfortable, 2000);
        api.Event.RegisterGameTickListener(ClearRoad, 1000);
    }

    private static void OnPlayerEntityReady(IServerPlayer player)
    {
        EntityBehaviorHealth? health = player.Entity?.GetBehavior<EntityBehaviorHealth>();
        if (health != null)
        {
            health.onDamaged += (_, _) => 0f;
        }
    }

    private static bool CanPlaceOrBreak(IServerPlayer byPlayer, BlockSelection blockSel, out string claimant)
    {
        claimant = "Vintage Surfers";
        return byPlayer.WorldData.CurrentGameMode == EnumGameMode.Creative;
    }

    private bool OnTrySpawnEntity(IBlockAccessor blockAccessor, ref EntityProperties properties, Vec3d spawnPosition, long herdId)
    {
        if (track == null || properties.Code.Domain == VintageSurfersModSystem.Domain)
        {
            return true;
        }

        (double s, double l) = track.Project(spawnPosition.X, spawnPosition.Z);
        return s < GateStart - CreatureGuard || Math.Abs(l) > CreatureGuard;
    }

    /// <summary> Stops the clock: the time speed modifiers add up, so ours cancels all the others. </summary>
    private void FreezeTime()
    {
        if (sapi?.World.Calendar is not GameCalendar calendar)
        {
            return;
        }

        float hours = (FrozenHour - calendar.HourOfDay + calendar.HoursPerDay) % calendar.HoursPerDay;
        if (hours > 0.01f)
        {
            calendar.Add(hours);
        }

        float others = calendar.TimeSpeedModifiers.Where(pair => pair.Key != TimeModifier).Sum(pair => pair.Value);
        calendar.SetTimeSpeedModifier(TimeModifier, -others);
    }

    private void KeepComfortable(float dt)
    {
        if (sapi == null)
        {
            return;
        }

        foreach (IPlayer player in sapi.World.AllOnlinePlayers)
        {
            EntityPlayer? entity = player.Entity;
            if (entity == null)
            {
                continue;
            }

            if (entity.GetBehavior<EntityBehaviorHunger>() is { } hunger && hunger.Saturation < hunger.MaxSaturation * 0.95f)
            {
                hunger.Saturation = hunger.MaxSaturation;
            }

            if (entity.GetBehavior<EntityBehaviorBodyTemperature>() is { } temperature &&
                Math.Abs(temperature.CurBodyTemperature - temperature.NormalBodyTemperature) > 0.5f)
            {
                temperature.CurBodyTemperature = temperature.NormalBodyTemperature;
            }

            if (entity.GetBehavior<EntityBehaviorHealth>() is { } health && health.Health < health.MaxHealth)
            {
                health.Health = health.MaxHealth;
            }
        }

        FreezeTime();
    }

    /// <summary> Animals that wander onto the road near a player vanish before they block a lane. </summary>
    private void ClearRoad(float dt)
    {
        if (sapi == null || track == null)
        {
            return;
        }

        foreach (IPlayer player in sapi.World.AllOnlinePlayers)
        {
            if (player.Entity == null)
            {
                continue;
            }

            Entity[] strays = sapi.World.GetEntitiesAround(player.Entity.Pos.XYZ, 160, 24, entity =>
                entity is EntityAgent and not EntityPlayer && entity.Alive &&
                entity.Code.Domain != VintageSurfersModSystem.Domain);
            foreach (Entity stray in strays)
            {
                (double s, double l) = track.Project(stray.Pos.X, stray.Pos.Z);
                if (s >= GateStart && Math.Abs(l) <= RoadHalfWidth + 2)
                {
                    sapi.World.DespawnNow(stray);
                }
            }
        }
    }
}
