using System;
using System.Linq;
using Vintagestory.API.Client;
using VintageSurfers.Layout;
using VintageSurfers.Track;

namespace VintageSurfers.Run;

/// <summary>
/// Development aid: plays the runner from the layout it knows, so runs can be watched and logged without a player at the
/// keyboard. Enabled only by the VINTAGESURFERS_AUTOPILOT=1 environment variable; starts a run, reads the obstacles ahead
/// and jumps, slides or changes lanes in time, and starts the next run after each one ends.
/// </summary>
internal sealed class Autopilot
{
    public const string Variable = "VINTAGESURFERS_AUTOPILOT";

    private readonly ICoreClientAPI capi;
    private readonly RunnerController runner;
    private double lastActionS = double.NegativeInfinity;
    private float idle;
    private float resultsShown;

    public Autopilot(ICoreClientAPI capi, RunnerController runner)
    {
        this.capi = capi;
        this.runner = runner;
    }

    public static bool Requested => Environment.GetEnvironmentVariable(Variable) == "1";

    public void Update(float dt)
    {
        switch (runner.Phase)
        {
            case RunPhase.Lobby:
                // The results of the last run: a look, then on with the next one.
                if (capi.Gui.OpenedGuis.FirstOrDefault(dialog => dialog is Gui.GuiDialogResults) is { } results)
                {
                    resultsShown += dt;
                    if (resultsShown > 3)
                    {
                        resultsShown = 0;
                        results.TryClose();
                    }

                    idle = 0;
                    return;
                }

                // Someone is looking at the shop: wait.
                if (capi.Gui.OpenedGuis.Any(dialog => dialog is not HudElement && dialog.DialogType == EnumDialogType.Dialog))
                {
                    idle = 0;
                    return;
                }

                idle += dt;
                if (idle > 4)
                {
                    idle = 0;
                    capi.Logger.Notification("[vintagesurfers] autopilot: starting a run");
                    runner.RequestStart();
                }

                return;
            case RunPhase.Running:
                idle = 0;
                Steer();
                return;
            default:
                idle = 0;
                return;
        }
    }

    /// <summary> How far ahead the way is planned. </summary>
    private const double PlanAhead = 70;

    private RouteMap? map;
    private double[,,]? costs;
    private double plannedAt = double.NegativeInfinity;

    /// <summary>
    /// Follows the way with the fewest lane changes through the obstacles ahead (the same route grid the layout is
    /// validated with: up ramps, across roofs, down where there is room to land), and jumps or slides in time on the deck.
    /// </summary>
    private void Steer()
    {
        RunLayout? layout = runner.Layout;
        if (layout == null || runner.Flying)
        {
            map = null;
            return;
        }

        double s = runner.S;
        if (map == null || costs == null || s - plannedAt > 2 || s < plannedAt)
        {
            LayoutItem[] obstacles = layout.ItemsBetween(s - 20, s + PlanAhead + 10)
                .Where(item => item.IsObstacle && !runner.IsCleared(item.S)).ToArray();
            map = new RouteMap(obstacles, s - 1, s + PlanAhead);
            costs = map.Costs();
            plannedAt = s;
        }

        int step = map.StepAt(s);
        double height = capi.World.Player.Entity.Pos.Y - (capi.ModLoader.GetModSystem<VintageSurfersModSystem>()!.Track.DeckY + 1);
        bool up = height > 2.2 || (height > 0.3 && map.IsRoof(step, runner.Lane));
        var state = new RouteState(runner.Lane, up ? RouteLevel.Roof : RouteLevel.Ground);
        if (map.BestMove(costs, step, state) is { LaneChange: true } move && move.State.Lane != runner.Lane)
        {
            capi.Logger.Notification("[vintagesurfers] autopilot: lane {0} -> {1} ({2} -> {3}) at s={4:0.0}", runner.Lane, move.State.Lane,
                state.Level, move.State.Level, s);
            if (move.State.Lane < runner.Lane)
            {
                runner.MoveLeft();
            }
            else
            {
                runner.MoveRight();
            }

            return;
        }

        if (up)
        {
            return;
        }

        // On the deck: jump or slide for the next low obstacle in the lane.
        double speed = Math.Max(runner.Speed, 6);
        LayoutItem? next = layout.ItemsBetween(s - 2, s + speed + 4)
            .Where(item => item.IsObstacle && item.Lane == runner.Lane && !runner.IsCleared(item.S) &&
                           item.S + ObstacleCatalog.Length(item.Obstacle) / 2 > s)
            .OrderBy(item => item.S).Cast<LayoutItem?>().FirstOrDefault();
        if (next is not { } obstacle)
        {
            return;
        }

        double front = obstacle.S - ObstacleCatalog.Length(obstacle.Obstacle) / 2;
        double time = (front - s) / speed;
        switch (ObstacleCatalog.Pass(obstacle.Obstacle))
        {
            case Passage.Jump when time < 0.28 && time > 0 && Once(front):
                capi.Logger.Notification("[vintagesurfers] autopilot: jump for {0}@{1:0.0} at s={2:0.0}", obstacle.Obstacle, obstacle.S, s);
                runner.Jump();
                break;
            case Passage.Slide when time < 0.22 && time > 0 && Once(front):
                capi.Logger.Notification("[vintagesurfers] autopilot: slide for {0}@{1:0.0} at s={2:0.0}", obstacle.Obstacle, obstacle.S, s);
                runner.Slide();
                break;
        }
    }

    private bool Once(double front)
    {
        if (Math.Abs(front - lastActionS) < 0.5)
        {
            return false;
        }

        lastActionS = front;
        return true;
    }
}
