using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace VintageSurfers.Gui;

/// <summary>
/// The hotbar and the health and satiety bars have nothing to show in a runner with no items, no damage and no hunger.
/// They refuse to close (TryClose returns false), so their drawing is skipped instead. The block info and the
/// interaction help are simply closed whenever they open. Chat, debug screen and everything else stay.
/// </summary>
internal static class VanillaHudHider
{
    private static readonly string[] Drawless = { "Vintagestory.Client.NoObf.HudHotbar", "Vintagestory.Client.NoObf.HudStatbar" };
    private static readonly string[] Closed = { "HudElementBlockAndEntityInfo", "HudElementInteractionHelp" };

    public static void Install(ICoreClientAPI capi, Harmony harmony, ILogger logger)
    {
        foreach (string typeName in Drawless)
        {
            var render = AccessTools.Method(AccessTools.TypeByName(typeName), nameof(GuiDialog.OnRenderGUI));
            if (render == null)
            {
                logger.Warning("Could not hide {0}: OnRenderGUI not found.", typeName);
                continue;
            }

            harmony.Patch(render, prefix: new HarmonyMethod(typeof(VanillaHudHider), nameof(SkipRender)));
        }

        capi.Event.RegisterGameTickListener(_ =>
        {
            foreach (GuiDialog dialog in capi.Gui.OpenedGuis.Where(dialog => Closed.Contains(dialog.GetType().Name)).ToArray())
            {
                dialog.TryClose();
            }
        }, 500);
    }

    private static bool SkipRender() => false;
}
