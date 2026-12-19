using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace VintageSurfers.Run;

/// <summary>
/// Hooks the runner into the local player's physics: the player physics behavior runs its <c>customModules</c> after the
/// vanilla modules in every fixed step, right before the collision tests.
/// </summary>
internal sealed class RunnerPhysicsModule : PModule
{
    private static readonly AccessTools.FieldRef<EntityBehaviorControlledPhysics, List<PModule>> CustomModules =
        AccessTools.FieldRefAccess<EntityBehaviorControlledPhysics, List<PModule>>("customModules");

    private readonly RunnerController runner;

    public RunnerPhysicsModule(RunnerController runner)
    {
        this.runner = runner;
    }

    /// <summary> Adds the module once per player entity (a new entity is made on every join and respawn). </summary>
    public static bool Attach(Entity player, RunnerController runner)
    {
        var physics = player.GetBehavior<EntityBehaviorPlayerPhysics>();
        if (physics == null)
        {
            return false;
        }

        List<PModule> modules = CustomModules(physics);
        modules.RemoveAll(module => module is RunnerPhysicsModule);
        modules.Add(new RunnerPhysicsModule(runner));
        return true;
    }

    public override void Initialize(JsonObject config, Entity entity)
    {
    }

    public override bool Applicable(Entity entity, EntityPos pos, EntityControls controls) => true;

    public override void DoApply(float dt, Entity entity, EntityPos pos, EntityControls controls) =>
        runner.PhysicsStep(dt, entity, pos, controls);
}
