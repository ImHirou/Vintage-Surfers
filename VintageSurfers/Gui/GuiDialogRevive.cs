using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace VintageSurfers.Gui;

/// <summary> After a crash: spend temporal gears to keep running? Declines by itself after a few seconds. </summary>
internal sealed class GuiDialogRevive : GuiDialog
{
    private const string Domain = VintageSurfersModSystem.Domain;
    public const float Seconds = 4f;

    private Action? accept;
    private Action? decline;
    private float remaining;
    private long listener;
    private bool answered;

    public GuiDialogRevive(ICoreClientAPI capi) : base(capi)
    {
    }

    public override string? ToggleKeyCombinationCode => null;

    public void Show(int cost, int bank, Action onAccept, Action onDecline)
    {
        accept = onAccept;
        decline = onDecline;
        remaining = Seconds;
        answered = false;

        ElementBounds textBounds = ElementBounds.Fixed(0, 30, 340, 60);
        ElementBounds yesBounds = ElementBounds.Fixed(0, 100, 160, 30);
        ElementBounds noBounds = ElementBounds.Fixed(180, 100, 160, 30);
        ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        background.BothSizing = ElementSizing.FitToChildren;
        background.WithChildren(textBounds, yesBounds, noBounds);

        SingleComposer = capi.Gui.CreateCompo(Domain + "-revive", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
            .AddShadedDialogBG(background)
            .AddDialogTitleBar(Lang.Get($"{Domain}:revive-title"), () => Answer(false))
            .BeginChildElements(background)
                .AddDynamicText(Text(cost, bank), CairoFont.WhiteSmallishText(), textBounds, "text")
                .AddSmallButton(Lang.Get($"{Domain}:revive-yes", cost), () => Answer(true), yesBounds)
                .AddSmallButton(Lang.Get($"{Domain}:revive-no"), () => Answer(false), noBounds)
            .EndChildElements()
            .Compose();
        TryOpen();

        listener = capi.Event.RegisterGameTickListener(dt =>
        {
            remaining -= dt;
            SingleComposer?.GetDynamicText("text")?.SetNewText(Text(cost, bank));
            if (remaining <= 0)
            {
                Answer(false);
            }
        }, 100);
    }

    private string Text(int cost, int bank) => Lang.Get($"{Domain}:revive-text", cost, bank, Math.Max(0, (int)Math.Ceiling(remaining)));

    private bool Answer(bool yes)
    {
        if (answered)
        {
            return true;
        }

        answered = true;
        capi.Event.UnregisterGameTickListener(listener);
        TryClose();
        (yes ? accept : decline)?.Invoke();
        return true;
    }

    public override bool OnEscapePressed()
    {
        Answer(false);
        return true;
    }
}
