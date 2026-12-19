using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.GameContent;
using VintageSurfers.Layout;

namespace VintageSurfers.Economy;

public enum ShopCategory
{
    Hair,
    Beard,
    Face,
    Body,
    Clothes,
    Upgrades,
    Extras
}

public enum ShopItemKind
{
    SkinPart,
    Cloth,
    Upgrade,
    TemporalGear
}

/// <summary>
/// One thing for sale. Ids: <c>skin:part:variant</c>, <c>cloth:domain:code</c>, <c>upgrade:key:level</c>, <c>temporal</c>.
/// </summary>
public sealed record ShopItem(string Id, ShopItemKind Kind, ShopCategory Category, string Group, string Code, int Price, string Name)
{
    /// <summary> Skin part code, cloth item code, or upgrade key. </summary>
    public string Target => Group;
}

/// <summary> Prices (config/shop.json). </summary>
public sealed class ShopRules
{
    public sealed class SkinRules
    {
        [JsonProperty("default")] public int Default = 40;
        [JsonProperty("parts")] public Dictionary<string, int> Parts = new();
        [JsonProperty("categoryMultiplier")] public Dictionary<string, double> CategoryMultiplier = new();
    }

    public sealed class ClothesRules
    {
        [JsonProperty("default")] public int Default = 80;
        [JsonProperty("slots")] public Dictionary<string, int> Slots = new();
    }

    public sealed class UpgradeRules
    {
        [JsonProperty("base")] public int Base = 150;
        [JsonProperty("growth")] public double Growth = 2.1;
    }

    [JsonProperty("skin")] public SkinRules Skin = new();
    [JsonProperty("clothes")] public ClothesRules Clothes = new();
    [JsonProperty("upgrades")] public UpgradeRules Upgrades = new();
    [JsonProperty("temporalGear")] public int TemporalGear = 400;

    public static ShopRules Load(ICoreAPI api) =>
        api.Assets.TryGet(new AssetLocation(VintageSurfersModSystem.Domain, "config/shop.json"))?.ToObject<ShopRules>() ?? new ShopRules();

    public int UpgradePrice(int level) => (int)Math.Round(Upgrades.Base * Math.Pow(Upgrades.Growth, level - 1) / 10) * 10;
}

/// <summary>
/// Everything the shop sells, built the same way on client and server from the Seraph's skin parts, the game's clothing
/// items and the boosters. The server prices purchases from its own copy.
/// </summary>
public sealed class ShopCatalog
{
    public static readonly string[] UpgradeKeys =
    {
        BoosterTuning.UpgradeKey(BoosterKind.Glider), BoosterTuning.UpgradeKey(BoosterKind.Magnet),
        BoosterTuning.UpgradeKey(BoosterKind.Boots), BoosterTuning.UpgradeKey(BoosterKind.Multiplier), BoosterTuning.ScoreUpgradeKey
    };

    private readonly Dictionary<string, ShopItem> byId = new();

    public IReadOnlyCollection<ShopItem> Items => byId.Values;

    public ShopRules Rules { get; }

    public ShopCatalog(ICoreAPI api, Entity player, ShopRules rules)
    {
        Rules = rules;
        AddSkinParts(player, rules);
        AddClothes(api, rules);
        for (int level = 1; level <= BoosterTuning.MaxLevel; level++)
        {
            foreach (string key in UpgradeKeys)
            {
                Add(new ShopItem($"upgrade:{key}:{level}", ShopItemKind.Upgrade, ShopCategory.Upgrades, key, level.ToString(),
                    rules.UpgradePrice(level), Lang.Get($"{VintageSurfersModSystem.Domain}:upgrade-{key}") + " " + Roman(level)));
            }
        }

        Add(new ShopItem("temporal", ShopItemKind.TemporalGear, ShopCategory.Extras, "temporal", "gear-temporal", rules.TemporalGear,
            Lang.Get("item-gear-temporal")));
    }

    public ShopItem? Get(string id) => byId.TryGetValue(id, out ShopItem? item) ? item : null;

    public IEnumerable<ShopItem> InCategory(ShopCategory category) => byId.Values.Where(item => item.Category == category);

    /// <summary> Free and owned from the start: the starting look ("naked and bald"). </summary>
    public static bool IsStarter(ShopItem item) =>
        item.Kind == ShopItemKind.SkinPart && CharacterSetup.StartingSkin.TryGetValue(item.Group, out string? variant) && variant == item.Code;

    private void Add(ShopItem item) => byId[item.Id] = item;

    private void AddSkinParts(Entity player, ShopRules rules)
    {
        var skinnable = player.GetBehavior<EntityBehaviorExtraSkinnable>();
        if (skinnable == null)
        {
            return;
        }

        foreach (SkinnablePart part in skinnable.AvailableSkinParts)
        {
            ShopCategory category = part.Code switch
            {
                "hairbase" or "hairextra" or "haircolor" => ShopCategory.Hair,
                "mustache" or "beard" => ShopCategory.Beard,
                "eyecolor" or "facialexpression" => ShopCategory.Face,
                "voicetype" or "voicepitch" => ShopCategory.Extras,
                _ => ShopCategory.Body
            };
            int basePrice = rules.Skin.Parts.TryGetValue(part.Code, out int price) ? price : rules.Skin.Default;
            foreach (SkinnablePartVariant variant in part.Variants)
            {
                string variantCategory = variant.Category ?? "standard";
                double multiplier = rules.Skin.CategoryMultiplier.TryGetValue(variantCategory, out double m) ? m : 1;
                Add(new ShopItem($"skin:{part.Code}:{variant.Code}", ShopItemKind.SkinPart, category, part.Code, variant.Code,
                    (int)Math.Round(basePrice * multiplier / 5) * 5, SkinPartName(part.Code, variant.Code)));
            }
        }
    }

    private void AddClothes(ICoreAPI api, ShopRules rules)
    {
        foreach (Item item in api.World.Items)
        {
            if (item?.Code == null || item.Code.Domain != "game" || !item.Code.Path.StartsWith("clothes-"))
            {
                continue;
            }

            var stack = new ItemStack(item);
            EnumCharacterDressType slot = item.GetCollectibleInterface<IWearableStatsSupplier>()?.GetDressType(new DummySlot(stack)) ?? EnumCharacterDressType.Unknown;
            if (slot is EnumCharacterDressType.Unknown or EnumCharacterDressType.ArmorHead or EnumCharacterDressType.ArmorBody or EnumCharacterDressType.ArmorLegs)
            {
                continue;
            }

            int price = rules.Clothes.Slots.TryGetValue(slot.ToString(), out int p) ? p : rules.Clothes.Default;
            Add(new ShopItem("cloth:" + item.Code, ShopItemKind.Cloth, ShopCategory.Clothes, slot.ToString(), item.Code.ToString(), price,
                item.GetHeldItemName(stack)));
        }
    }

    public static string SkinPartName(string part, string variant)
    {
        foreach (string key in new[] { $"skinpart-{part}-{variant}", $"color-{variant}" })
        {
            if (Lang.HasTranslation(key, true, false))
            {
                return Lang.Get(key);
            }
        }

        if (variant == "none")
        {
            return Lang.Get(VintageSurfersModSystem.Domain + ":shop-none");
        }

        return variant;
    }

    private static string Roman(int level) => level switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", _ => level.ToString() };
}
