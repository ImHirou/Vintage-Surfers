using Vintagestory.API.Client;
using Vintagestory.API.Common;
using VintageSurfers.Gui;
using VintageSurfers.Network;
using VintageSurfers.Run;

namespace VintageSurfers.Economy;

/// <summary> Client side of the shop: the B key in the lobby and the results dialog open it. Not during a run. </summary>
public sealed class ShopClient : ModSystem
{
    public const string HotKey = VintageSurfersModSystem.Domain + "-shop";

    private ICoreClientAPI? capi;
    private IClientNetworkChannel? channel;
    private GuiDialogShop? dialog;
    private ShopCatalog? catalog;
    private ShopRules rules = new();

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

    public override double ExecuteOrder() => 0.3;

    public override void StartClientSide(ICoreClientAPI api)
    {
        if (!SurfersMode.IsActive(api))
        {
            return;
        }

        capi = api;
        rules = ShopRules.Load(api);
        channel = api.Network.GetChannel(VintageSurfersModSystem.Domain)
            .SetMessageHandler<ShopResult>(result => dialog?.ShowResult(result.Message));
        dialog = new GuiDialogShop(api, Catalog,
            itemId => channel.SendPacket(new ShopBuy { ItemId = itemId }),
            (itemId, remove) => channel.SendPacket(new ShopEquip { ItemId = itemId, Remove = remove }));

        api.Input.RegisterHotKey(HotKey, "Vintage Surfers: shop", GlKeys.B, HotkeyType.GUIOrOtherControls);
        api.Input.SetHotKeyHandler(HotKey, _ => Toggle());
        api.Event.LevelFinalize += () =>
        {
            if (api.ModLoader.GetModSystem<RunClient>() is { } run)
            {
                run.OpenShop = () => Open();
                run.CloseShop = () => dialog?.TryClose();
            }
        };
    }

    /// <summary> Built on first use: the skin parts come from the local player entity. </summary>
    private ShopCatalog? Catalog()
    {
        if (catalog == null && capi?.World.Player?.Entity is { } player)
        {
            catalog = new ShopCatalog(capi, player, rules);
        }

        return catalog;
    }

    private bool Toggle()
    {
        if (dialog?.IsOpened() == true)
        {
            dialog.TryClose();
        }
        else
        {
            Open();
        }

        return true;
    }

    private void Open()
    {
        RunnerController? runner = capi?.ModLoader.GetModSystem<RunClient>()?.Runner;
        if (runner is { Phase: RunPhase.Running or RunPhase.Crashed or RunPhase.Starting })
        {
            return;
        }

        dialog?.TryOpen();
    }
}
