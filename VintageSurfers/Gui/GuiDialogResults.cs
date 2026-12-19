using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using VintageSurfers.Network;

namespace VintageSurfers.Gui;

/// <summary> End of a run: score, distance, gears earned, the record. Closing it means "run again". </summary>
internal sealed class GuiDialogResults : GuiDialog
{
    private const string Domain = VintageSurfersModSystem.Domain;

    private readonly Action? openShop;

    public GuiDialogResults(ICoreClientAPI capi, Action? openShop) : base(capi)
    {
        this.openShop = openShop;
    }

    public override string? ToggleKeyCombinationCode => null;

    public void Show(RunEnded result, int bankedGears)
    {
        string text = Lang.Get($"{Domain}:results-score", result.Score) + (result.NewRecord ? "  " + Lang.Get($"{Domain}:results-record") : "") + "\n" +
                      Lang.Get($"{Domain}:results-distance", (int)result.Distance) + "\n" +
                      Lang.Get($"{Domain}:results-gears", result.Gears, bankedGears) + "\n" +
                      Lang.Get($"{Domain}:results-best", result.BestScore);
        if (result.TemporalGears > 0)
        {
            text += "\n" + Lang.Get($"{Domain}:results-temporal", result.TemporalGears);
        }

        ElementBounds textBounds = ElementBounds.Fixed(0, 30, 360, 130);
        ElementBounds againBounds = ElementBounds.Fixed(0, 175, 170, 30);
        ElementBounds shopBounds = ElementBounds.Fixed(190, 175, 170, 30);
        ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        background.BothSizing = ElementSizing.FitToChildren;
        background.WithChildren(textBounds, againBounds, shopBounds);
        ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

        SingleComposer = capi.Gui.CreateCompo(Domain + "-results", dialog)
            .AddShadedDialogBG(background)
            .AddDialogTitleBar(Lang.Get($"{Domain}:results-title"), () => TryClose())
            .BeginChildElements(background)
                .AddStaticText(text, CairoFont.WhiteSmallishText(), textBounds)
                .AddSmallButton(Lang.Get($"{Domain}:results-again"), () => TryClose(), againBounds)
                .AddSmallButton(Lang.Get($"{Domain}:results-shop"), () =>
                {
                    TryClose();
                    openShop?.Invoke();
                    return true;
                }, shopBounds)
            .EndChildElements()
            .Compose();
        TryOpen();
    }
}
