using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace VintageSurfers.Entities;

public static class DespawnExtensions
{
    /// <summary>
    /// Removes an entity at once, colliders and all. (Entity.Die only marks it dead; the server despawns a dead entity
    /// on a later tick, and only if its ShouldDespawn agrees.)
    /// </summary>
    public static void DespawnNow(this IServerWorldAccessor world, long entityId)
    {
        if (world.GetEntityById(entityId) is { } entity)
        {
            world.DespawnNow(entity);
        }
    }

    public static void DespawnNow(this IServerWorldAccessor world, Entity entity) =>
        world.DespawnEntity(entity, new EntityDespawnData { Reason = EnumDespawnReason.Removed });
}
