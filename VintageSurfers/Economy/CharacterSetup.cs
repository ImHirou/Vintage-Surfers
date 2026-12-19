using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace VintageSurfers.Economy;

/// <summary>
/// No character creation in a Vintage Surfers world: every Seraph starts as a bald, naked commoner and buys everything else
/// in the shop. Runs before the vanilla CharacterSystem (0.1), whose PlayerJoin handler then sees the selection as done and
/// tells the client to skip the dialog. The clothes inventory is locked so worn items only change through the shop.
/// </summary>
public sealed class CharacterSetup : ModSystem
{
    public const string ClassCode = "commoner";
    private const string InitializedKey = VintageSurfersModSystem.Domain + ":initialized";

    /// <summary> The starting look. Underwear "none" is the mod's transparent variant (config/seraphskinnableparts.json). </summary>
    public static readonly IReadOnlyDictionary<string, string> StartingSkin = new Dictionary<string, string>
    {
        ["baseskin"] = "skin10",
        ["eyecolor"] = "azure",
        ["underwear"] = "none",
        ["hairbase"] = "bald",
        ["hairextra"] = "none",
        ["haircolor"] = "lightgray",
        ["mustache"] = "none",
        ["beard"] = "none",
        ["facialexpression"] = "neutral",
        ["voicetype"] = "altoflute",
        ["voicepitch"] = "medium"
    };

    private ICoreServerAPI? sapi;
    private ICoreClientAPI? capi;

    public override double ExecuteOrder() => 0.05;

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        sapi = api;
        api.Event.PlayerJoin += OnPlayerJoin;
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        capi = api;
        api.Event.PlayerEntitySpawn += player =>
        {
            if (player.PlayerUID == api.World.Player?.PlayerUID)
            {
                LockClothes(player);
            }
        };
    }

    private void OnPlayerJoin(IServerPlayer player)
    {
        if (sapi == null || player.Entity == null)
        {
            return;
        }

        player.SetModdata("createCharacter", SerializerUtil.Serialize(true));
        player.ServerData.LastCharacterSelectionDate ??= DateTime.UtcNow.ToString("O");
        sapi.ModLoader.GetModSystem<CharacterSystem>()?.setCharacterClass(player.Entity, ClassCode, initializeGear: false);

        if (!SerializerUtil.Deserialize(player.GetModdata(InitializedKey), false))
        {
            ApplySkin(player.Entity, StartingSkin);
            ClearClothes(player);
            player.SetModdata(InitializedKey, SerializerUtil.Serialize(true));
            Mod.Logger.Notification("Set up {0} as a bald, naked Seraph.", player.PlayerName);
        }

        LockClothes(player);
    }

    /// <summary> Server side. Applies skin parts and syncs them to every client. Unknown parts or variants are skipped. </summary>
    public static void ApplySkin(Entity entity, IReadOnlyDictionary<string, string> parts)
    {
        var skinnable = entity.GetBehavior<EntityBehaviorExtraSkinnable>();
        if (skinnable == null)
        {
            return;
        }

        foreach ((string part, string variant) in parts)
        {
            if (skinnable.AvailableSkinPartsByCode.TryGetValue(part, out SkinnablePart? skinPart) &&
                skinPart.VariantsByCode.ContainsKey(variant))
            {
                skinnable.selectSkinPart(part, variant, retesselateShape: false, playVoice: false);
            }
        }

        entity.WatchedAttributes.MarkPathDirty("skinConfig");
    }

    private static void ClearClothes(IPlayer player)
    {
        IInventory? clothes = player.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);
        if (clothes == null)
        {
            return;
        }

        foreach (ItemSlot slot in clothes)
        {
            if (slot.Itemstack != null)
            {
                slot.Itemstack = null;
                slot.MarkDirty();
            }
        }
    }

    /// <summary> Neither flag is saved or synced, so both sides set them on every join. The shop writes slots directly. </summary>
    private static void LockClothes(IPlayer player)
    {
        if (player.InventoryManager?.GetOwnInventory(GlobalConstants.characterInvClassName) is InventoryBase clothes)
        {
            clothes.TakeLocked = true;
            clothes.PutLocked = true;
        }
    }
}
