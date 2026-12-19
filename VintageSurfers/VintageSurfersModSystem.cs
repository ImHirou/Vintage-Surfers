using System.Threading;
using Vintagestory.API.Common;
using VintageSurfers.Entities;
using VintageSurfers.Network;
using VintageSurfers.Track;

namespace VintageSurfers;

/// <summary>
/// Entry point on both sides. Registers the mod's classes in every world (assets reference them) and owns the world's
/// track. Gameplay systems check <see cref="Active"/> and stay idle outside a Vintage Surfers world.
/// </summary>
public sealed class VintageSurfersModSystem : ModSystem
{
    public const string Domain = "vintagesurfers";

    private ICoreAPI? api;
    private TrackPath? track;

    /// <summary> Whether this world was created with the Vintage Surfers playstyle. </summary>
    public bool Active { get; private set; }

    /// <summary> The world's track, created on first use once the world size is known. Thread-safe. </summary>
    public TrackPath Track
    {
        get
        {
            TrackPath? existing = Volatile.Read(ref track);
            if (existing != null)
            {
                return existing;
            }

            Interlocked.CompareExchange(ref track, SurfersMode.CreateTrack(api!), null);
            return track!;
        }
    }

    public override void Start(ICoreAPI api)
    {
        this.api = api;
        Active = SurfersMode.IsActive(api);

        api.RegisterEntity(EntityTrackObstacle.ClassName, typeof(EntityTrackObstacle));
        api.RegisterEntityBehaviorClass(EntityBehaviorTrackCollider.Code, typeof(EntityBehaviorTrackCollider));
        api.RegisterEntity(EntityTrackChaser.ClassName, typeof(EntityTrackChaser));

        // Same message types in the same order on both sides, in every world.
        api.Network.RegisterChannel(Domain)
            .RegisterMessageType<RunStartRequest>()
            .RegisterMessageType<RunStarted>()
            .RegisterMessageType<RunEvent>()
            .RegisterMessageType<RunEnded>()
            .RegisterMessageType<TrackStatus>()
            .RegisterMessageType<ShopBuy>()
            .RegisterMessageType<ShopEquip>()
            .RegisterMessageType<ShopResult>();
    }
}
