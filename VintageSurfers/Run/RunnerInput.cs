using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace VintageSurfers.Run;

/// <summary>
/// Keyboard for the runner. The vanilla movement flags are held still (the runner module drives them), and presses are
/// read from the hotkeys themselves, so rebinding works and typing in chat does not steer: lanes on walk left/right and the
/// arrow keys, jump on jump/walk forward/up, slide on sneak/walk backward/down.
/// </summary>
internal sealed class RunnerInput : IRenderer
{
    public const string LeftKey = VintageSurfersModSystem.Domain + "-left";
    public const string RightKey = VintageSurfersModSystem.Domain + "-right";
    public const string UpKey = VintageSurfersModSystem.Domain + "-up";
    public const string DownKey = VintageSurfersModSystem.Domain + "-down";

    private readonly ICoreClientAPI capi;
    private readonly RunnerController runner;
    private readonly Edge left = new("walkleft", LeftKey);
    private readonly Edge right = new("walkright", RightKey);
    private readonly Edge jump = new("jump", "walkforward", UpKey);
    private readonly Edge slide = new("sneak", "walkbackward", DownKey);

    public RunnerInput(ICoreClientAPI capi, RunnerController runner)
    {
        this.capi = capi;
        this.runner = runner;
        capi.Input.RegisterHotKey(LeftKey, "Vintage Surfers: lane left", GlKeys.Left, HotkeyType.MovementControls);
        capi.Input.RegisterHotKey(RightKey, "Vintage Surfers: lane right", GlKeys.Right, HotkeyType.MovementControls);
        capi.Input.RegisterHotKey(UpKey, "Vintage Surfers: jump", GlKeys.Up, HotkeyType.MovementControls);
        capi.Input.RegisterHotKey(DownKey, "Vintage Surfers: slide", GlKeys.Down, HotkeyType.MovementControls);
        capi.Input.InWorldAction += OnInWorldAction;
    }

    /// <summary> Before the player physics (0.02) so a press acts in this frame's steps. </summary>
    public double RenderOrder => 0.012;

    public int RenderRange => 0;

    /// <summary> Raised when the player presses a run key (lane, jump or slide). </summary>
    public event Action? ManualInput;

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (capi.IsGamePaused || !capi.Input.MouseGrabbed)
        {
            left.Reset(capi);
            right.Reset(capi);
            jump.Reset(capi);
            slide.Reset(capi);
            return;
        }

        if (left.Pressed(capi))
        {
            ManualInput?.Invoke();
            runner.MoveLeft();
        }

        if (right.Pressed(capi))
        {
            ManualInput?.Invoke();
            runner.MoveRight();
        }

        if (jump.Pressed(capi))
        {
            ManualInput?.Invoke();
            runner.Jump();
        }

        if (slide.Pressed(capi))
        {
            ManualInput?.Invoke();
            runner.Slide();
        }
    }

    /// <summary> No walking, strafing, jumping, sneaking, gliding or clicking of our own: the runner module sets the flags. </summary>
    private void OnInWorldAction(EnumEntityAction action, bool on, ref EnumHandling handled)
    {
        switch (action)
        {
            case EnumEntityAction.Forward:
            case EnumEntityAction.Backward:
            case EnumEntityAction.Left:
            case EnumEntityAction.Right:
            case EnumEntityAction.Jump:
            case EnumEntityAction.Sneak:
            case EnumEntityAction.Sprint:
            case EnumEntityAction.Glide:
            case EnumEntityAction.FloorSit:
            case EnumEntityAction.LeftMouseDown:
            case EnumEntityAction.RightMouseDown:
            case EnumEntityAction.InWorldLeftMouseDown:
            case EnumEntityAction.InWorldRightMouseDown:
                handled = EnumHandling.PreventDefault;
                break;
        }
    }

    public void Dispose()
    {
        capi.Input.InWorldAction -= OnInWorldAction;
    }

    /// <summary> Rising edge of any of several hotkeys. </summary>
    private sealed class Edge
    {
        private readonly string[] codes;
        private bool wasDown;

        public Edge(params string[] codes)
        {
            this.codes = codes;
        }

        public bool Pressed(ICoreClientAPI capi)
        {
            bool down = Down(capi);
            bool pressed = down && !wasDown;
            wasDown = down;
            return pressed;
        }

        public void Reset(ICoreClientAPI capi) => wasDown = Down(capi);

        private bool Down(ICoreClientAPI capi)
        {
            foreach (string code in codes)
            {
                if (capi.Input.GetHotKeyByCode(code) != null && capi.Input.IsHotKeyPressed(code))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
