using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace VintageSurfers.Entities;

/// <summary>
/// The shiver that chases the runner: the vanilla shiver's model and animations on an agent with no AI, no physics and no
/// health. The server moves it (see Run.ChaserDirector) and clients interpolate it. Not saved: it belongs to one run.
/// </summary>
public sealed class EntityTrackChaser : EntityAgent
{
    public const string ClassName = "VintageSurfers.Chaser";
    public const string EntityCode = VintageSurfersModSystem.Domain + ":chaser";

    public override bool ApplyGravity => false;

    public override bool IsInteractable => false;

    public override bool StoreWithChunk => false;

    public override bool ShouldReceiveDamage(DamageSource damageSource, float damage) => false;

    /// <summary> The runner this shiver hunts. </summary>
    public string OwnerUid
    {
        get => WatchedAttributes.GetString("vsurfOwner", "") ?? "";
        set => WatchedAttributes.SetString("vsurfOwner", value);
    }
}
