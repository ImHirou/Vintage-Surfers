using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using VintageSurfers.Economy;
using VintageSurfers.Run;

namespace VintageSurfers.Gui;

/// <summary>
/// Always-open overlay: score, distance and multiplier top left, gears top right, a hint line at the bottom.
/// Not focusable and blind to input, so it never takes the keyboard from the runner.
/// </summary>
internal sealed class HudSurfers : HudElement
{
    private const string Domain = VintageSurfersModSystem.Domain;

    private readonly Func<RunnerController?> runnerSource;
    private readonly Func<double> trackReady;
    private long listener;

    public HudSurfers(ICoreClientAPI capi, Func<RunnerController?> runner, Func<double> trackReady) : base(capi)
    {
        runnerSource = runner;
        this.trackReady = trackReady;
    }

    public override bool Focusable => false;

    public override bool ShouldReceiveKeyboardEvents() => false;

    public override bool ShouldReceiveMouseEvents() => false;

    public override string? ToggleKeyCombinationCode => null;

    /// <summary> Composes and opens the overlay. Called once the world is loaded: mod dialogs get no player-data callback. </summary>
    public void Start()
    {
        if (listener != 0)
        {
            return;
        }

        Compose();
        TryOpen(false);
        listener = capi.Event.RegisterGameTickListener(_ => Refresh(), 100);
    }

    private void Compose()
    {
        CairoFont big = CairoFont.WhiteMediumText().WithFontSize(30).WithWeight(Cairo.FontWeight.Bold);
        CairoFont small = CairoFont.WhiteSmallishText();
        CairoFont hint = CairoFont.WhiteSmallishText().WithOrientation(EnumTextOrientation.Center);

        ElementBounds scoreBounds = ElementBounds.Fixed(0, 0, 260, 40);
        ElementBounds infoBounds = ElementBounds.Fixed(0, 42, 260, 50);
        ElementBounds left = ElementBounds.Fixed(EnumDialogArea.LeftTop, 20, 20, 270, 100);
        left.WithChildren(scoreBounds, infoBounds);

        // Top centre: the minimap and the coordinates own the right corner.
        ElementBounds gearsBounds = ElementBounds.Fixed(0, 0, 500, 40);
        ElementBounds boostersBounds = ElementBounds.Fixed(0, 40, 500, 110);
        ElementBounds right = ElementBounds.Fixed(EnumDialogArea.CenterTop, 0, 16, 500, 150);
        right.WithChildren(gearsBounds, boostersBounds);

        ElementBounds toastBounds = ElementBounds.Fixed(0, 0, 700, 40);
        ElementBounds top = ElementBounds.Fixed(EnumDialogArea.CenterTop, 0, 170, 700, 40);
        top.WithChildren(toastBounds);

        ElementBounds hintBounds = ElementBounds.Fixed(0, 0, 700, 60);
        ElementBounds bottom = ElementBounds.Fixed(EnumDialogArea.CenterBottom, 0, -150, 700, 60);
        bottom.WithChildren(hintBounds);

        ElementBounds root = ElementBounds.Fill;
        root.WithChildren(left, right, bottom, top);
        SingleComposer = capi.Gui.CreateCompo(Domain + "-hud", root)
            .BeginChildElements(left)
                .AddDynamicText("", big, scoreBounds, "score")
                .AddDynamicText("", small, infoBounds, "info")
            .EndChildElements()
            .BeginChildElements(right)
                .AddDynamicText("", big.Clone().WithOrientation(EnumTextOrientation.Center), gearsBounds, "gears")
                .AddDynamicText("", small.Clone().WithOrientation(EnumTextOrientation.Center), boostersBounds, "boosters")
            .EndChildElements()
            .BeginChildElements(top)
                .AddDynamicText("", big.Clone().WithFontSize(24).WithOrientation(EnumTextOrientation.Center), toastBounds, "toast")
            .EndChildElements()
            .BeginChildElements(bottom)
                .AddDynamicText("", hint, hintBounds, "hint")
            .EndChildElements()
            .Compose();
    }

    private void Refresh()
    {
        RunnerController? runner = runnerSource();
        if (SingleComposer == null || runner == null || capi.World.Player?.Entity == null)
        {
            return;
        }

        var profile = new SurferProfile(capi.World.Player.Entity);
        bool running = runner.Phase is RunPhase.Running or RunPhase.Crashed;
        Set("score", running ? ((long)runner.Score).ToString() : "");
        Set("info", running
            ? Lang.Get($"{Domain}:hud-info", (int)runner.Distance, runner.Multiplier, runner.Speed.ToString("0"))
            : Lang.Get($"{Domain}:hud-best", profile.BestScore));
        Set("gears", running
            ? Lang.Get($"{Domain}:hud-gears-run", runner.Gears)
            : Lang.Get($"{Domain}:hud-gears-bank", profile.Gears, profile.TemporalGears));
        Set("boosters", running ? BoosterText(runner) : "");
        Set("hint", HintText(runner));
        toastTime -= 0.1f;
        Set("toast", toastTime > 0 ? toast : "");
    }

    private string toast = "";
    private float toastTime;

    /// <summary> A short message in the middle of the screen (booster picked up, box contents...). </summary>
    public void Toast(string message)
    {
        toast = message;
        toastTime = 2.5f;
    }

    private static string BoosterText(RunnerController runner)
    {
        var lines = new System.Collections.Generic.List<string>();
        void Add(string key, float time)
        {
            if (time > 0)
            {
                lines.Add(Lang.Get($"{Domain}:hud-booster-{key}", Math.Ceiling(time)));
            }
        }

        Add("glider", runner.FlightTime);
        Add("magnet", runner.MagnetTime);
        Add("boots", runner.BootsTime);
        Add("multiplier", runner.MultiplierTime);
        if (runner.SinceStumble < RunnerController.StumbleMemory)
        {
            lines.Add(Lang.Get($"{Domain}:hud-careful"));
        }

        return string.Join("\n", lines);
    }

    private string HintText(RunnerController runner)
    {
        switch (runner.Phase)
        {
            case RunPhase.Lobby:
                double ready = trackReady();
                return ready < WorldGen.TrackServer.PregenerateOnStart
                    ? Lang.Get($"{Domain}:hud-lobby-preparing", (int)Math.Max(0, ready), (int)WorldGen.TrackServer.PregenerateOnStart)
                    : Lang.Get($"{Domain}:hud-lobby");
            case RunPhase.Starting:
                return Lang.Get($"{Domain}:hud-starting");
            case RunPhase.Running:
                return runner.WaitingForChunks ? Lang.Get($"{Domain}:hud-loading") : "";
            case RunPhase.Crashed:
                return Lang.Get($"{Domain}:hud-crashed");
            default:
                return "";
        }
    }

    private void Set(string key, string text)
    {
        GuiElementDynamicText? element = SingleComposer.GetDynamicText(key);
        if (element != null && element.GetText() != text)
        {
            element.SetNewText(text);
        }
    }

    public override void Dispose()
    {
        capi.Event.UnregisterGameTickListener(listener);
        base.Dispose();
    }
}
