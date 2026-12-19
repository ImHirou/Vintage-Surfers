using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;

namespace VintageSurfers.Economy;

/// <summary>
/// A runner's bank, record and unlocks, stored in the player entity's watched attributes: saved with the player and synced
/// to the client for the HUD and the shop. Only the server writes.
/// </summary>
public readonly struct SurferProfile
{
    public const string TreeKey = "vintagesurfers";

    private readonly Entity entity;

    public SurferProfile(Entity entity)
    {
        this.entity = entity;
    }

    private ITreeAttribute Tree => entity.WatchedAttributes.GetOrAddTreeAttribute(TreeKey);

    public int Gears
    {
        get => Tree.GetInt("gears");
        set => Set(tree => tree.SetInt("gears", value));
    }

    public int TemporalGears
    {
        get => Tree.GetInt("temporal");
        set => Set(tree => tree.SetInt("temporal", value));
    }

    public long BestScore
    {
        get => Tree.GetLong("best");
        set => Set(tree => tree.SetLong("best", value));
    }

    public double BestDistance
    {
        get => Tree.GetDouble("bestDistance");
        set => Set(tree => tree.SetDouble("bestDistance", value));
    }

    public int Runs
    {
        get => Tree.GetInt("runs");
        set => Set(tree => tree.SetInt("runs", value));
    }

    /// <summary> Shop item ids the runner owns. </summary>
    public IReadOnlyCollection<string> Owned => (Tree["owned"] as StringArrayAttribute)?.value ?? System.Array.Empty<string>();

    public bool Owns(string itemId) => Owned.Contains(itemId);

    public void AddOwned(string itemId)
    {
        if (Owns(itemId))
        {
            return;
        }

        string[] owned = Owned.Append(itemId).ToArray();
        Set(tree => tree["owned"] = new StringArrayAttribute(owned));
    }

    public int UpgradeLevel(string booster) => Tree.GetTreeAttribute("upgrades")?.GetInt(booster) ?? 0;

    public void SetUpgradeLevel(string booster, int level) =>
        Set(tree => tree.GetOrAddTreeAttribute("upgrades").SetInt(booster, level));

    private void Set(System.Action<ITreeAttribute> change)
    {
        change(Tree);
        entity.WatchedAttributes.MarkPathDirty(TreeKey);
    }
}
