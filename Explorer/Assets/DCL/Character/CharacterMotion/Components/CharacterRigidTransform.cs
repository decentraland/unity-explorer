using Arch.Core;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.CharacterMotion.Components
{
    /// <summary>
    ///     Characters do not contain rigid bodies but are driven by <see cref="CharacterController" />.
    ///     But all calculations of velocity happen in FixedUpdate.
    ///     <para>
    ///         Rotation is not driven by Rigid Transform but evaluated directly in Update as it does not impact Physics interactions
    ///     </para>
    ///     <para>
    ///         This component should be reused for other avatars to enable interpolation
    ///     </para>
    /// </summary>
    public class CharacterRigidTransform
    {
        public MovementVelocity MoveVelocity;

        // General physics flags
        public bool IsGrounded;
        public bool IsOnASteepSlope;
        public float SteepSlopeTime;
        public float SteepSlopeAngle;
        public bool IsCollidingWithWall;

        // Distance of the character from the ground
        public float GroundDistance;

        // Multiplier applied to gravity
        // The value is set to 1 after gravity calculations, so it needs to be computed every frame if needed
        public float GravityMultiplier;

        // Current velocity of the gravity
        public Vector3 GravityVelocity;

        // This is a modifier to the gravity direction, used by slope falling to ensure a smooth slide
        public Vector3 GravityDirection;

        // The result gravity when on a slope
        public Vector3 SlopeGravity;

        // Current Look direction of the character
        public Vector3 LookDirection = Vector3.forward;

        // Current Normal of the slope
        public Vector3 CurrentSlopeNormal;

        // This flag is set when the rigidTransform is between 2 slopes
        public bool IsStuck;

        // Per-scene-world force contributions. Each scene world writes ONLY its own slot.
        public readonly Dictionary<World, Vector3> ExternalForceContributions = new ();

        // Net external force acting on the character is the sum of all contributions.
        // Overwritten every frame by ApplyExternalForce.Execute from ExternalForceContributions; direct writes do not persist.
        public Vector3 ExternalForce;

        // Computed acceleration from ExternalForce (a = F / mass), per-frame
        public Vector3 ExternalAcceleration;

        // Pending external impulse to apply this frame (cleared after applying)
        // Impulse = instant velocity change: Δv = J / mass
        public Vector3 ExternalImpulse;

        // External velocity from impulses, forces (jump pads, knockbacks, wind, etc.)
        // Decays over time via drag/friction
        public Vector3 ExternalVelocity;

        // Per-scene-world contributions of physics forces (PBPhysicsCombinedForce.physics_vector).
        // Each scene world writes ONLY its own slot.
        public readonly Dictionary<World, Vector3> PhysicsForceContributions = new ();

        // Pending physics impulse (PBPhysicsCombinedImpulse.physics_vector), cleared after applying
        public Vector3 PhysicsImpulse;

        // Velocity that physics pushes add to the character. Gravity and these pushes act on one ballistic speed,
        // GravityVelocity.y + PhysicsVelocity.y (see ApplyPhysicsPush)
        public Vector3 PhysicsVelocity;

        public struct MovementVelocity
        {
            // Current sideways velocity
            public float XVelocity;

            // Current frontal velocity
            public float ZVelocity;

            // Sideways velocity dampening
            public float XDamp;

            // Frontal velocity dampening
            public float ZDamp;

            // Current acceleration weight (0 to 1) to decide which acceleration we have based on a curve
            public float AccelerationWeight;

            // Current Velocity
            public Vector3 Velocity;
        }

    }
}
