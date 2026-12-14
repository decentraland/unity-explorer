using Arch.Core;
using Arch.System;
using Arch.SystemGroups;
using CRDT;
using CrdtEcsBridge.Components;
using CrdtEcsBridge.Components.Conversion;
using DCL.CharacterMotion.Components;
using DCL.Diagnostics;
using DCL.ECSComponents;
using ECS.Abstract;
using ECS.Groups;
using ECS.LifeCycle;
using ECS.LifeCycle.Components;
using SceneRunner.Scene;

namespace DCL.SDKComponents.PhysicsImpulse.Systems
{
    [UpdateInGroup(typeof(SyncedSimulationSystemGroup))]
    [LogCategory(ReportCategory.MOTION)]
    public partial class SDKExternalPhysicsSystems : BaseUnityLoopSystem, ISceneIsCurrentListener, IFinalizeWorldSystem
    {
        private readonly World globalWorld;
        private readonly Entity globalPlayerEntity;
        private readonly ISceneStateProvider sceneStateProvider;

        internal SDKExternalPhysicsSystems(World world, World globalWorld, Entity globalPlayerEntity, ISceneStateProvider sceneStateProvider) : base(world)
        {
            this.globalWorld = globalWorld;
            this.globalPlayerEntity = globalPlayerEntity;
            this.sceneStateProvider = sceneStateProvider;
        }

        protected override void Update(float t)
        {
            if (!sceneStateProvider.IsCurrent) return;

            var rigidTransform = globalWorld.Get<CharacterRigidTransform>(globalPlayerEntity);

            // Clear ONLY this world's slot; re-asserted below if the force component still exists
            rigidTransform.ExternalForceContributions.Remove(World!);
            rigidTransform.PhysicsForceContributions.Remove(World!);

            ApplyPhysicsForceQuery(World!, rigidTransform);
            ApplyPhysicsImpulseQuery(World!, rigidTransform);
        }

        public void OnSceneIsCurrentChanged(bool value)
        {
            if (value)
                DiscardStaleImpulsesQuery(World!); // fix for impulse accumulation when scene is not current (see full query description)
            else
                RemoveForceContributions();
        }

        public void FinalizeComponents(in Query query) =>
            RemoveForceContributions();

        private void RemoveForceContributions()
        {
            var rigidTransform = globalWorld.Get<CharacterRigidTransform>(globalPlayerEntity);
            rigidTransform.ExternalForceContributions.Remove(World!);
            rigidTransform.PhysicsForceContributions.Remove(World!);
        }

        [Query]
        [All(typeof(PBPhysicsCombinedForce))]
        [None(typeof(DeleteEntityIntention))]
        private void ApplyPhysicsForce([Data] CharacterRigidTransform rigidTransform, in PBPhysicsCombinedForce pbPhysicsForce, in CRDTEntity crdtEntity)
        {
            if (crdtEntity.Id != SpecialEntitiesID.PLAYER_ENTITY) return;

            // A component carries a legacy force (vector), a physics force (physics_vector), or both
            if (pbPhysicsForce.Vector != null)
                rigidTransform.ExternalForceContributions[World!] = pbPhysicsForce.Vector.ToUnityVector();

            if (pbPhysicsForce.PhysicsVector != null)
                rigidTransform.PhysicsForceContributions[World!] = pbPhysicsForce.PhysicsVector.ToUnityVector();
        }

        [Query]
        [All(typeof(PBPhysicsCombinedImpulse))]
        [None(typeof(DeleteEntityIntention))]
        private void ApplyPhysicsImpulse([Data] CharacterRigidTransform rigidTransform, in PBPhysicsCombinedImpulse pbPhysicsImpulse, in CRDTEntity crdtEntity)
        {
            if (crdtEntity.Id != SpecialEntitiesID.PLAYER_ENTITY) return;

            if (!pbPhysicsImpulse.IsDirty) return;

            // A component carries a legacy impulse (vector), a physics impulse (physics_vector), or both
            if (pbPhysicsImpulse.Vector != null)
                rigidTransform.ExternalImpulse += pbPhysicsImpulse.Vector.ToUnityVector();

            if (pbPhysicsImpulse.PhysicsVector != null)
                rigidTransform.PhysicsImpulse += pbPhysicsImpulse.PhysicsVector.ToUnityVector();

            pbPhysicsImpulse.IsDirty = false;
        }

        // The SDK scene keeps running while the player is outside the parcel.
        // Buffered TriggerAreaResults may cause the scene to generate new impulse CRDT messages after IsCurrent becomes false. Since Update() early-returns
        // when not current, these impulses accumulate with IsDirty=true and would fire the moment the player re-enters any parcel of this scene.
        // Clearing dirty flags on re-activation prevents this stale impulse burst.
        [Query]
        [All(typeof(PBPhysicsCombinedImpulse))]
        [None(typeof(DeleteEntityIntention))]
        private void DiscardStaleImpulses(in PBPhysicsCombinedImpulse pbPhysicsImpulse) =>
            pbPhysicsImpulse.IsDirty = false;
    }
}
