using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using VintageSurfers.Economy;
using VintageSurfers.Gui;
using VintageSurfers.Layout;
using VintageSurfers.Network;
using VintageSurfers.Pickups;

namespace VintageSurfers.Run;

/// <summary>
/// Client side of the runner: controller, input, camera, physics hook, pickups, HUD and the revive and results dialogs.
/// </summary>
public sealed class RunClient : ModSystem
{
    private const string Domain = VintageSurfersModSystem.Domain;

    private ICoreClientAPI? capi;
    private IClientNetworkChannel? channel;
    private RunnerInput? input;
    private ChaseCamera? camera;
    private PickupRenderer? pickupRenderer;
    private HudSurfers? hud;
    private GuiDialogResults? results;
    private GuiDialogRevive? revive;
    private Harmony? harmony;
    private double trackReadyUpTo;

    public RunnerController? Runner { get; private set; }

    public PickupField? Pickups { get; private set; }


    /// <summary> Opens the shop (set by the shop system). </summary>
    public System.Action? OpenShop { get; set; }

    /// <summary> Closes the shop (set by the shop system): a run never starts behind it. </summary>
    public System.Action? CloseShop { get; set; }

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        capi = api;
        channel = api.Network.GetChannel(Domain)
            .SetMessageHandler<RunStarted>(OnRunStarted)
            .SetMessageHandler<RunEnded>(OnRunEnded)
            .SetMessageHandler<TrackStatus>(status => trackReadyUpTo = status.ReadyUpTo);

        hud = new HudSurfers(api, () => Runner, () => trackReadyUpTo);
        results = new GuiDialogResults(api, () => OpenShop?.Invoke());
        revive = new GuiDialogRevive(api);
        api.Event.LevelFinalize += OnLevelFinalize;
        api.Event.PlayerEntitySpawn += player =>
        {
            if (Runner != null && player.PlayerUID == api.World.Player?.PlayerUID)
            {
                RunnerPhysicsModule.Attach(player.Entity, Runner);
            }
        };
    }

    /// <summary> Development aid for recording previews: hides the minimap and the runner's own name tag. </summary>
    public const string CaptureVariable = "VINTAGESURFERS_CAPTURE";
    private const string MinimapSetting = "showMinimapHud";
    private bool? minimapBefore;

    private void StartCapture(ICoreClientAPI api)
    {
        minimapBefore = !api.Settings.Bool.Exists(MinimapSetting) || api.Settings.Bool[MinimapSetting];
        api.Settings.Bool[MinimapSetting] = false;
        // The tag flag lives in the watched attributes, which the server may send again: keep setting it.
        api.Event.RegisterGameTickListener(_ =>
        {
            if (api.World.Player?.Entity?.GetBehavior<EntityBehaviorNameTag>() is { ShowOnlyWhenTargeted: false } tag)
            {
                tag.ShowOnlyWhenTargeted = true;
            }
        }, 1000);
        Mod.Logger.Notification("Capture mode ({0}=1): minimap and own name tag hidden until the world is left.", CaptureVariable);
    }

    private void OnLevelFinalize()
    {
        ICoreClientAPI api = capi!;
        if (Environment.GetEnvironmentVariable(CaptureVariable) == "1")
        {
            StartCapture(api);
        }

        var track = api.ModLoader.GetModSystem<VintageSurfersModSystem>()!.Track;
        Runner = new RunnerController(api, track, runEvent => channel!.SendPacket(runEvent));
        Runner.SetPatterns(PatternLibrary.Load(api));
        Runner.PhaseChanged += OnPhaseChanged;
        Runner.Crashed += OnCrashed;
        Runner.Crashed += () => Mod.Logger.Notification("crash at s={0:0.0} lane={1} into {2}, score={3:0}; {4}", Runner.S, Runner.Lane, Runner.LastHit, Runner.Score, Runner.LastCrashState);
        Runner.Jumped += s => Mod.Logger.Debug("jump at s={0:0.0}", s);
        Runner.Stumbled += () => Mod.Logger.Notification("stumble at s={0:0.0} lane={1}", Runner.S, Runner.Lane);
        Runner.PhaseChanged += () => Mod.Logger.Notification("phase {0} at s={1:0.0}", Runner.Phase, Runner.S);
        Runner.Collected += (_, message) =>
        {
            if (message != null)
            {
                hud?.Toast(message);
            }
        };

        Pickups = new PickupField(api, track, Runner);
        Runner.Stumbled += () => Growl("game:sounds/creature/shiver/aggro");
        Runner.Crashed += () => Growl("game:sounds/creature/shiver/aggro");
        input = new RunnerInput(api, Runner);
        camera = new ChaseCamera(api, track, Runner);
        pickupRenderer = new PickupRenderer(api, Pickups);
        api.Event.RegisterRenderer(input, EnumRenderStage.Before, Domain + "-input");
        api.Event.RegisterRenderer(camera, EnumRenderStage.Before, Domain + "-camera");
        api.Event.RegisterRenderer(pickupRenderer, EnumRenderStage.Opaque, Domain + "-pickups");
        Autopilot? autopilot = Autopilot.Requested ? new Autopilot(api, Runner) : null;
        if (autopilot != null)
        {
            Mod.Logger.Notification("Autopilot on ({0}=1): runs start and play by themselves, until a run key is pressed.", Autopilot.Variable);
            // The player takes over: the autopilot steps aside for the rest of the session instead of fighting the keys.
            input.ManualInput += () =>
            {
                if (autopilot != null)
                {
                    autopilot = null;
                    Mod.Logger.Notification("Autopilot off: the player took the controls.");
                }
            };
        }

        api.Event.RegisterGameTickListener(dt =>
        {
            autopilot?.Update(dt);
            Runner.OnFrame(dt);
            Pickups.Update(dt);
        }, 20);

        hud?.Start();

        SlidePatches.Runner = Runner;
        harmony = new Harmony(Domain + ".client");
        SlidePatches.Install(harmony, Mod.Logger);
        VanillaHudHider.Install(api, harmony, Mod.Logger);

        if (api.World.Player?.Entity != null)
        {
            RunnerPhysicsModule.Attach(api.World.Player.Entity, Runner);
        }
    }

    private void Growl(string sound) =>
        capi!.World.PlaySoundAt(new AssetLocation(sound), capi.World.Player.Entity, null, true, 24, 0.8f);

    private void OnRunStarted(RunStarted started)
    {
        if (!started.Revived)
        {
            Growl("game:sounds/creature/shiver/idle1");
        }

        revive?.TryClose();
        Runner?.OnRunStarted(started);
    }

    private void OnPhaseChanged()
    {
        if (Runner?.Phase is RunPhase.Starting or RunPhase.Running)
        {
            CloseShop?.Invoke();
        }

        if (Runner?.Phase == RunPhase.Starting)
        {
            channel!.SendPacket(new RunStartRequest());
        }
    }

    /// <summary> Offer a revive when the bank holds enough temporal gears, otherwise end the run after a beat. </summary>
    private void OnCrashed()
    {
        if (Runner == null || capi?.World.Player?.Entity == null)
        {
            return;
        }

        int bank = new SurferProfile(capi.World.Player.Entity).TemporalGears;
        if (bank >= Runner.ReviveCost)
        {
            capi.Event.RegisterCallback(_ => revive?.Show(Runner.ReviveCost, bank, Runner.AcceptRevive, Runner.Finish), 600);
        }
        else
        {
            capi.Event.RegisterCallback(_ => Runner.Finish(), 1200);
        }
    }

    private void OnRunEnded(RunEnded ended)
    {
        if (Runner == null || capi?.World.Player?.Entity == null)
        {
            return;
        }

        revive?.TryClose();
        Runner.OnRunEnded(ended);
        int bank = new SurferProfile(capi.World.Player.Entity).Gears;
        results?.Show(ended, bank);
        // The server teleports the runner back to the lobby; by the time the dialog closes they are there.
        capi.Event.RegisterCallback(_ => Runner.ReturnToLobby(), 1600);
    }

    public override void Dispose()
    {
        if (minimapBefore is bool minimap && capi != null)
        {
            capi.Settings.Bool[MinimapSetting] = minimap;
        }

        SlidePatches.Runner = null;
        harmony?.UnpatchAll(harmony.Id);
        input?.Dispose();
        camera?.Dispose();
    }
}
