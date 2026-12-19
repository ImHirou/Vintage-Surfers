using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using VintageSurfers.Network;

namespace VintageSurfers.Economy;

/// <summary>
/// Server side of the shop: checks prices against its own catalog, spends the runner's rusty gears, records what they own
/// and dresses them. Clothes are written straight into the (locked) clothes inventory.
/// </summary>
public sealed class ShopServer : ModSystem
{
    private const string Domain = VintageSurfersModSystem.Domain;

    private ICoreServerAPI? sapi;
    private IServerNetworkChannel? channel;
    private ShopRules rules = new();
    private ShopCatalog? catalog;

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    public override double ExecuteOrder() => 0.3;

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        sapi = api;
        rules = ShopRules.Load(api);
        channel = api.Network.GetChannel(Domain)
            .SetMessageHandler<ShopBuy>(OnBuy)
            .SetMessageHandler<ShopEquip>(OnEquip);
        RegisterCommands(api);
    }

    /// <summary> Skin parts come from the player entity type, the same for everyone: built from the first player. </summary>
    private ShopCatalog Catalog(IServerPlayer player) => catalog ??= new ShopCatalog(sapi!, player.Entity, rules);

    private void OnBuy(IServerPlayer player, ShopBuy request)
    {
        ShopItem? item = Catalog(player).Get(request.ItemId);
        if (item == null || player.Entity == null)
        {
            Reply(player, false, "shop-unknown");
            return;
        }

        var profile = new SurferProfile(player.Entity);
        if (item.Kind is ShopItemKind.SkinPart or ShopItemKind.Cloth && (ShopCatalog.IsStarter(item) || profile.Owns(item.Id)))
        {
            Equip(player, item, false);
            return;
        }

        if (item.Kind == ShopItemKind.Upgrade && profile.UpgradeLevel(item.Group) != int.Parse(item.Code) - 1)
        {
            Reply(player, false, "shop-upgrade-order");
            return;
        }

        if (profile.Gears < item.Price)
        {
            Reply(player, false, "shop-poor", item.Price - profile.Gears);
            return;
        }

        profile.Gears -= item.Price;
        switch (item.Kind)
        {
            case ShopItemKind.Upgrade:
                profile.SetUpgradeLevel(item.Group, int.Parse(item.Code));
                break;
            case ShopItemKind.TemporalGear:
                profile.TemporalGears += 1;
                break;
            default:
                profile.AddOwned(item.Id);
                Equip(player, item, false);
                break;
        }

        Mod.Logger.Notification("{0} bought {1} for {2} gears", player.PlayerName, item.Id, item.Price);
        Reply(player, true, "shop-bought", item.Name);
    }

    private void OnEquip(IServerPlayer player, ShopEquip request)
    {
        ShopItem? item = Catalog(player).Get(request.ItemId);
        if (item == null || player.Entity == null || item.Kind is not (ShopItemKind.SkinPart or ShopItemKind.Cloth))
        {
            Reply(player, false, "shop-unknown");
            return;
        }

        if (!ShopCatalog.IsStarter(item) && !new SurferProfile(player.Entity).Owns(item.Id))
        {
            Reply(player, false, "shop-not-owned");
            return;
        }

        Equip(player, item, request.Remove);
    }

    private void Equip(IServerPlayer player, ShopItem item, bool remove)
    {
        if (item.Kind == ShopItemKind.SkinPart)
        {
            CharacterSetup.ApplySkin(player.Entity, new Dictionary<string, string> { [item.Group] = item.Code });
            Reply(player, true, "shop-worn", item.Name);
            return;
        }

        IInventory? clothes = player.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);
        if (clothes == null || !Enum.TryParse(item.Group, out EnumCharacterDressType slotType) || (int)slotType >= clothes.Count)
        {
            Reply(player, false, "shop-unknown");
            return;
        }

        ItemSlot? slot = clothes[(int)slotType];
        Item? cloth = sapi!.World.GetItem(new AssetLocation(item.Code));
        if (slot == null || cloth == null)
        {
            Reply(player, false, "shop-unknown");
            return;
        }

        // Written directly: the slots are locked against the player, not against the shop.
        slot.Itemstack = remove ? null : new ItemStack(cloth);
        slot.MarkDirty();
        Reply(player, true, remove ? "shop-removed" : "shop-worn", item.Name);
    }

    private void Reply(IServerPlayer player, bool ok, string key, params object[] args) =>
        channel!.SendPacket(new ShopResult { Ok = ok, Message = Lang.GetL(player.LanguageCode, $"{Domain}:{key}", args) }, player);

    /// <summary> <c>/vsurf gears add N</c>, <c>/vsurf profile reset</c> — for testing the shop. </summary>
    private void RegisterCommands(ICoreServerAPI api)
    {
        CommandArgumentParsers parsers = api.ChatCommands.Parsers;
        api.ChatCommands.GetOrCreate("vsurf")
            .BeginSubCommand("gears")
                .WithDescription("Give rusty (and temporal) gears to yourself")
                .RequiresPrivilege(Privilege.controlserver)
                .RequiresPlayer()
                .WithArgs(parsers.Int("rusty"), parsers.OptionalInt("temporal", 0))
                .HandleWith(args =>
                {
                    var profile = new SurferProfile(args.Caller.Entity!);
                    profile.Gears += (int)args[0];
                    profile.TemporalGears += (int)args[1];
                    return TextCommandResult.Success($"[vintagesurfers] bank: {profile.Gears} rusty, {profile.TemporalGears} temporal");
                })
            .EndSubCommand()
            .BeginSubCommand("resetprofile")
                .WithDescription("Forget your bank, record, purchases and upgrades")
                .RequiresPrivilege(Privilege.controlserver)
                .RequiresPlayer()
                .HandleWith(args =>
                {
                    args.Caller.Entity!.WatchedAttributes.RemoveAttribute(SurferProfile.TreeKey);
                    args.Caller.Entity.WatchedAttributes.MarkAllDirty();
                    return TextCommandResult.Success("[vintagesurfers] profile cleared");
                })
            .EndSubCommand();
    }
}
