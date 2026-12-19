using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using VintageSurfers.Economy;

namespace VintageSurfers.Gui;

/// <summary>
/// The shop: categories on the left, a page of items in the middle, the Seraph on the right. Skin parts can be tried on
/// by clicking their name (a local preview, undone when the shop closes); buying or wearing goes through the server.
/// </summary>
internal sealed class GuiDialogShop : GuiDialog
{
    private const string Domain = VintageSurfersModSystem.Domain;
    private const int RowsPerPage = 9;
    private const double RowHeight = 40;

    private static readonly ShopCategory[] Categories = Enum.GetValues<ShopCategory>();

    private readonly Func<ShopCatalog?> catalogSource;
    private readonly Action<string> buy;
    private readonly Action<string, bool> equip;
    private readonly Dictionary<string, string> tryOnOriginals = new();
    private ShopCategory category = ShopCategory.Hair;
    private string clothSlot = "UpperBody";
    private int page;
    private string status = "";
    private float yaw = -1.27f;
    private bool rotating;
    private ElementBounds? previewBounds;
    private long refreshListener;

    public GuiDialogShop(ICoreClientAPI capi, Func<ShopCatalog?> catalog, Action<string> buy, Action<string, bool> equip) : base(capi)
    {
        catalogSource = catalog;
        this.buy = buy;
        this.equip = equip;
    }

    public override string? ToggleKeyCombinationCode => null;

    public override bool PrefersUngrabbedMouse => true;

    public override void OnGuiOpened()
    {
        base.OnGuiOpened();
        Compose();
        // Bank and worn items arrive from the server: keep the page current.
        refreshListener = capi.Event.RegisterGameTickListener(_ => Compose(), 500);
    }

    public override void OnGuiClosed()
    {
        base.OnGuiClosed();
        capi.Event.UnregisterGameTickListener(refreshListener);
        UndoTryOn();
    }

    public void ShowResult(string message)
    {
        status = message;
        tryOnOriginals.Clear();
        if (IsOpened())
        {
            Compose();
        }
    }

    private void Compose()
    {
        ShopCatalog? catalog = catalogSource();
        EntityPlayer? player = capi.World.Player?.Entity;
        if (catalog == null || player == null)
        {
            return;
        }

        var profile = new SurferProfile(player);
        List<ShopItem> items = ItemsShown(catalog, profile);
        int pages = Math.Max(1, (int)Math.Ceiling(items.Count / (double)RowsPerPage));
        page = Math.Clamp(page, 0, pages - 1);

        ElementBounds bankBounds = ElementBounds.Fixed(0, 30, 700, 30);
        ElementBounds categoryColumn = ElementBounds.Fixed(0, 70, 170, 420);
        ElementBounds listColumn = ElementBounds.Fixed(185, 70, 470, 420);
        previewBounds = ElementBounds.Fixed(670, 70, 265, 420);
        ElementBounds statusBounds = ElementBounds.Fixed(0, 500, 935, 30);
        ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        background.BothSizing = ElementSizing.FitToChildren;
        background.WithChildren(bankBounds, categoryColumn, listColumn, previewBounds, statusBounds);

        GuiComposer composer = capi.Gui.CreateCompo(Domain + "-shop", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
            .AddShadedDialogBG(background)
            .AddDialogTitleBar(Lang.Get($"{Domain}:shop-title"), () => TryClose())
            .BeginChildElements(background)
            .AddStaticText(Lang.Get($"{Domain}:shop-bank", profile.Gears, profile.TemporalGears), CairoFont.WhiteSmallishText(), bankBounds);

        for (int i = 0; i < Categories.Length; i++)
        {
            ShopCategory target = Categories[i];
            string label = (target == category ? "» " : "") + Lang.Get($"{Domain}:shop-cat-{target.ToString().ToLowerInvariant()}");
            composer.AddSmallButton(label, () => { category = target; page = 0; Compose(); return true; },
                ElementBounds.Fixed(0, 70 + i * 44, 170, 34));
        }

        double listY = 70;
        if (category == ShopCategory.Clothes)
        {
            string[] slots = catalog.InCategory(ShopCategory.Clothes).Select(item => item.Group).Distinct().OrderBy(slot => slot).ToArray();
            string[] names = slots.Select(slot => Lang.Get($"{Domain}:shop-slot-{slot.ToLowerInvariant()}")).ToArray();
            int selected = Math.Max(0, Array.IndexOf(slots, clothSlot));
            composer.AddDropDown(slots, names, selected, (code, _) => { clothSlot = code; page = 0; Compose(); },
                ElementBounds.Fixed(185, listY, 300, 30), "slot");
            listY += 40;
        }

        foreach ((ShopItem item, int row) in items.Skip(page * RowsPerPage).Take(RowsPerPage).Select((item, row) => (item, row)))
        {
            AddRow(composer, item, profile, player, 185, listY + row * RowHeight);
        }

        if (pages > 1)
        {
            double pagerY = listY + RowsPerPage * RowHeight + 4;
            composer.AddSmallButton("<", () => { page--; Compose(); return true; }, ElementBounds.Fixed(185, pagerY, 50, 28))
                .AddStaticText($"{page + 1} / {pages}", CairoFont.WhiteSmallText().WithOrientation(EnumTextOrientation.Center), ElementBounds.Fixed(245, pagerY + 4, 100, 24))
                .AddSmallButton(">", () => { page++; Compose(); return true; }, ElementBounds.Fixed(355, pagerY, 50, 28));
        }

        composer.AddInset(previewBounds, 2)
            .AddStaticText(status, CairoFont.WhiteSmallText(), statusBounds)
            .EndChildElements();
        SingleComposer = composer.Compose();
    }

    private List<ShopItem> ItemsShown(ShopCatalog catalog, SurferProfile profile)
    {
        IEnumerable<ShopItem> items = catalog.InCategory(category);
        if (category == ShopCategory.Clothes)
        {
            items = items.Where(item => item.Group == clothSlot);
        }
        else if (category == ShopCategory.Upgrades)
        {
            // Only the next level of each upgrade is for sale.
            items = items.Where(item => int.Parse(item.Code) == Math.Min(Layout.BoosterTuning.MaxLevel, profile.UpgradeLevel(item.Group) + 1));
        }

        return items.OrderBy(item => item.Group).ThenBy(item => ShopCatalog.IsStarter(item) ? 0 : 1).ThenBy(item => item.Price).ThenBy(item => item.Name).ToList();
    }

    private void AddRow(GuiComposer composer, ShopItem item, SurferProfile profile, EntityPlayer player, double x, double y)
    {
        bool owned = ShopCatalog.IsStarter(item) || profile.Owns(item.Id);
        CairoFont font = CairoFont.WhiteSmallText();
        string name = item.Kind == ShopItemKind.SkinPart
            ? Lang.Get($"{Domain}:shop-part-{item.Group}") + ": " + item.Name
            : item.Name;

        if (item.Kind == ShopItemKind.SkinPart)
        {
            composer.AddSmallButton(name, () => { TryOn(player, item); return true; }, ElementBounds.Fixed(x, y, 290, 32));
        }
        else
        {
            composer.AddStaticText(name, font, ElementBounds.Fixed(x, y + 6, 290, 32));
        }

        ElementBounds button = ElementBounds.Fixed(x + 300, y, 165, 32);
        switch (item.Kind)
        {
            case ShopItemKind.Upgrade when profile.UpgradeLevel(item.Group) >= int.Parse(item.Code):
                composer.AddStaticText(Lang.Get($"{Domain}:shop-max"), font, ElementBounds.Fixed(x + 300, y + 6, 165, 32));
                break;
            case ShopItemKind.Upgrade:
            case ShopItemKind.TemporalGear:
                composer.AddSmallButton(Lang.Get($"{Domain}:shop-buy", item.Price), () => { buy(item.Id); return true; }, button);
                break;
            default:
                bool worn = IsWorn(item, player);
                if (!owned)
                {
                    composer.AddSmallButton(Lang.Get($"{Domain}:shop-buy", item.Price), () => { buy(item.Id); return true; }, button);
                }
                else if (worn && item.Kind == ShopItemKind.Cloth)
                {
                    composer.AddSmallButton(Lang.Get($"{Domain}:shop-remove"), () => { equip(item.Id, true); return true; }, button);
                }
                else if (worn)
                {
                    composer.AddStaticText(Lang.Get($"{Domain}:shop-worn-label"), font, ElementBounds.Fixed(x + 300, y + 6, 165, 32));
                }
                else
                {
                    composer.AddSmallButton(Lang.Get($"{Domain}:shop-wear"), () => { equip(item.Id, false); return true; }, button);
                }

                break;
        }
    }

    private bool IsWorn(ShopItem item, EntityPlayer player)
    {
        if (item.Kind == ShopItemKind.SkinPart)
        {
            var skinnable = player.GetBehavior<EntityBehaviorExtraSkinnable>();
            string current = tryOnOriginals.TryGetValue(item.Group, out string? original)
                ? original
                : skinnable?.AppliedSkinParts.FirstOrDefault(part => part.PartCode == item.Group)?.Code ?? "";
            return current == item.Code;
        }

        IInventory? clothes = capi.World.Player.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);
        return clothes != null && Enum.TryParse(item.Group, out EnumCharacterDressType slot) && (int)slot < clothes.Count &&
               clothes[(int)slot]?.Itemstack?.Collectible?.Code?.ToString() == item.Code;
    }

    /// <summary> Local preview only: the server never hears of it, and closing the shop puts the old part back. </summary>
    private void TryOn(EntityPlayer player, ShopItem item)
    {
        var skinnable = player.GetBehavior<EntityBehaviorExtraSkinnable>();
        if (skinnable == null)
        {
            return;
        }

        if (!tryOnOriginals.ContainsKey(item.Group))
        {
            tryOnOriginals[item.Group] = skinnable.AppliedSkinParts.FirstOrDefault(part => part.PartCode == item.Group)?.Code ?? "";
        }

        skinnable.selectSkinPart(item.Group, item.Code, true, item.Group.StartsWith("voice"));
        Compose();
    }

    private void UndoTryOn()
    {
        var skinnable = capi.World.Player?.Entity?.GetBehavior<EntityBehaviorExtraSkinnable>();
        if (skinnable != null)
        {
            foreach ((string part, string variant) in tryOnOriginals)
            {
                if (variant.Length > 0)
                {
                    skinnable.selectSkinPart(part, variant, true, false);
                }
            }
        }

        tryOnOriginals.Clear();
    }

    public override void OnMouseDown(MouseEvent args)
    {
        base.OnMouseDown(args);
        rotating = previewBounds != null && previewBounds.PointInside(args.X, args.Y);
    }

    public override void OnMouseUp(MouseEvent args)
    {
        base.OnMouseUp(args);
        rotating = false;
    }

    public override void OnMouseMove(MouseEvent args)
    {
        base.OnMouseMove(args);
        if (rotating)
        {
            yaw -= args.DeltaX / 100f;
            args.Handled = true;
        }
    }

    /// <summary> The Seraph in the inset, as the vanilla character dialog draws it. </summary>
    public override void OnRenderGUI(float deltaTime)
    {
        base.OnRenderGUI(deltaTime);
        if (previewBounds == null || capi.World.Player?.Entity == null)
        {
            return;
        }

        if (!rotating)
        {
            yaw += deltaTime * 0.3f;
        }

        double pad = GuiElement.scaled(GuiElementItemSlotGridBase.unscaledSlotPadding);
        capi.Render.GlPushMatrix();
        if (focused)
        {
            capi.Render.GlTranslate(0f, 0f, 150f);
        }

        capi.Render.GlRotate(-14f, 1f, 0f, 0f);
        capi.Render.PushScissor(previewBounds);
        capi.Render.RenderEntityToGui(deltaTime, capi.World.Player.Entity, previewBounds.renderX + pad - GuiElement.scaled(195),
            previewBounds.renderY + pad, GuiElement.scaled(230), yaw, (float)GuiElement.scaled(330), ColorUtil.WhiteArgb);
        capi.Render.PopScissor();
        capi.Render.GlPopMatrix();
    }
}
