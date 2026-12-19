using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using VintageSurfers.Layout;
using VintageSurfers.Run;
using VintageSurfers.Track;

namespace VintageSurfers.Pickups;

/// <summary>
/// The gears, temporal gears and boosters around the local runner. They live on the client only: their positions come
/// from the run layout both sides share, they are picked up the moment the runner touches them, and the server only
/// receives the totals. While the glider flies, a ribbon of gears floats along the lanes at flight altitude.
/// </summary>
public sealed class PickupField
{
    public const double VisibleBehind = 4;
    public const double VisibleAhead = 110;
    private const double ReachHorizontal = 1.0;
    private const double ReachVertical = 1.25;
    private const double AirGearSpacing = 2;

    private readonly ICoreClientAPI capi;
    private readonly TrackPath track;
    private readonly RunnerController runner;
    private readonly HashSet<int> collected = new();
    private readonly Dictionary<int, Vec3d> pulled = new();
    private readonly List<Pickup> visible = new();
    private readonly List<LayoutItem> airGears = new();
    private int nextAirId = -1;
    private int runId = -1;

    public PickupField(ICoreClientAPI capi, TrackPath track, RunnerController runner)
    {
        this.capi = capi;
        this.track = track;
        this.runner = runner;
        runner.FlightStarted += AddAirGears;
    }

    public readonly record struct Pickup(LayoutItem Item, Vec3d Position);

    public IReadOnlyList<Pickup> Visible => visible;

    public void Update(float dt)
    {
        visible.Clear();
        if (runner.Layout == null || runner.Phase is not (RunPhase.Running or RunPhase.Crashed))
        {
            return;
        }

        if (runId != runner.RunId)
        {
            runId = runner.RunId;
            collected.Clear();
            pulled.Clear();
            airGears.Clear();
        }

        var player = capi.World.Player.Entity.Pos.XYZ.Add(0, 0.9, 0);
        double s = runner.S;
        foreach (LayoutItem item in runner.Layout.ItemsBetween(s - VisibleBehind, s + VisibleAhead))
        {
            // Roof pickups over obstacles that were cleared away (glider landings, revives) would float in the air.
            if (!item.IsObstacle && !(item.Height > 1.5 && runner.IsCleared(item.S)))
            {
                Consider(item, player, dt);
            }
        }

        foreach (LayoutItem item in airGears)
        {
            if (item.S > s - VisibleBehind && item.S < s + VisibleAhead)
            {
                Consider(item, player, dt);
            }
        }
    }

    private void Consider(LayoutItem item, Vec3d player, float dt)
    {
        if (collected.Contains(item.Id))
        {
            return;
        }

        Vec3d position = pulled.TryGetValue(item.Id, out Vec3d? moving)
            ? moving
            : ObstacleSpawner.FootPoint(track, item.S, item.Lane, item.Height);

        if (runner.MagnetActive && item.Type == LayoutItemType.Gear && position.DistanceTo(player) < BoosterTuning.MagnetRadius)
        {
            double pull = Math.Min(1, dt * 9);
            position = new Vec3d(position.X + (player.X - position.X) * pull, position.Y + (player.Y - position.Y) * pull,
                position.Z + (player.Z - position.Z) * pull);
            pulled[item.Id] = position;
        }

        double dx = position.X - player.X, dz = position.Z - player.Z;
        if (dx * dx + dz * dz < ReachHorizontal * ReachHorizontal && Math.Abs(position.Y - player.Y) < ReachVertical)
        {
            collected.Add(item.Id);
            pulled.Remove(item.Id);
            runner.Collect(item);
            return;
        }

        visible.Add(new Pickup(item, position));
    }

    /// <summary> A weaving line of gears along the flight, at the altitude the glider holds. </summary>
    private void AddAirGears()
    {
        (double from, double to) = runner.FlightSpan;
        double height = BoosterTuning.FlightAltitude;
        int lane = runner.Lane;
        int step = 0;
        for (double s = from + 12; s < to - 14; s += AirGearSpacing, step++)
        {
            // Change lanes every 12 gears, so the flight still asks for steering.
            if (step > 0 && step % 12 == 0)
            {
                lane = lane == TrackConstants.MaxLane ? lane - 1 : lane == TrackConstants.MinLane ? lane + 1 : lane + (step / 12 % 2 == 0 ? 1 : -1);
            }

            airGears.Add(new LayoutItem(nextAirId--, LayoutItemType.Gear, s, lane, height, default, default));
        }
    }
}
