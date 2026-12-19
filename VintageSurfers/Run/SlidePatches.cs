using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using static VintageSurfers.Run.RunnerTuning;

namespace VintageSurfers.Run;

/// <summary>
/// The slide's collision box for the local runner: it drops to 0.9 at once (vanilla only eases a sneak down to 0.8 of
/// the standing height, which does not fit under a beam). The slide pose is a client-side animation the runner plays
/// (RunnerController.ShowSlidePose); the slide is no longer a sneak, so no vanilla edge protection holds the runner on
/// a roof either.
/// </summary>
internal static class SlidePatches
{
    /// <summary> The local runner; null outside a Vintage Surfers world. </summary>
    public static RunnerController? Runner;

    public static bool Install(Harmony harmony, ILogger logger)
    {
        var eyeHeight = AccessTools.Method(typeof(EntityPlayer), "updateEyeHeight");
        if (eyeHeight == null)
        {
            logger.Warning("Slide patch: EntityPlayer.updateEyeHeight not found, slides keep the standing collision box.");
            return false;
        }

        harmony.Patch(eyeHeight, postfix: new HarmonyMethod(typeof(SlidePatches), nameof(AfterEyeHeight)));
        return true;
    }

    private static bool IsLocalRunner(Entity entity) =>
        Runner != null && entity.Api is { Side: EnumAppSide.Client } && entity is EntityPlayer player &&
        player.PlayerUID == ((Vintagestory.API.Client.ICoreClientAPI)entity.Api).World.Player?.PlayerUID;

    private static void AfterEyeHeight(EntityPlayer __instance)
    {
        if (Runner is not { Sliding: true } || !IsLocalRunner(__instance))
        {
            return;
        }

        __instance.CollisionBox.Y2 = __instance.OriginCollisionBox.Y2 = SlideCollisionHeight;
        __instance.SelectionBox.Y2 = __instance.OriginSelectionBox.Y2 = SlideCollisionHeight;
        // The eyes stay where they are: the chase camera pivots on them, and it must stay above the arches.
    }

}
