using Vintagestory.API.Common.Entities;

namespace VintageSurfers.Entities;

/// <summary>
/// A static obstacle on the track: a model plus Collision API colliders (see <see cref="EntityBehaviorTrackCollider"/>).
/// No gravity, no physics, not selectable, not saved: obstacles exist only for the run that placed them.
/// </summary>
public sealed class EntityTrackObstacle : Entity
{
    public const string ClassName = "VintageSurfers.Obstacle";

    public override bool ApplyGravity => false;

    public override bool IsInteractable => false;

    public override bool StoreWithChunk => false;

    /// <summary> Long obstacles (an 8 block caravan wagon) must not be culled while their middle is off screen. </summary>
    public override double FrustumSphereRadius => System.Math.Max(base.FrustumSphereRadius, Properties.Attributes?["extent"].AsDouble(2) ?? 2);

    /// <summary> The run that placed this obstacle; the server removes it when the run moves on or ends. </summary>
    public int RunId
    {
        get => WatchedAttributes.GetInt("vsurfRun");
        set => WatchedAttributes.SetInt("vsurfRun", value);
    }
}
