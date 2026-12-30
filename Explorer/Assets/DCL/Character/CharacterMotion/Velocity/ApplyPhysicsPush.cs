using DCL.CharacterMotion.Components;
using DCL.CharacterMotion.Settings;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DCL.Character.CharacterMotion
{
    /// <summary>
    ///     Applies physics pushes: the <c>physics_vector</c> of PBPhysicsCombinedImpulse and PBPhysicsCombinedForce.
    ///     Legacy pushes (<c>vector</c>) keep their own rules in <see cref="ApplyExternalImpulse" />,
    ///     <see cref="ApplyExternalForce" /> and <see cref="ApplyExternalVelocityDragAndClamp" />.
    ///     <para>
    ///         An impulse changes the character's velocity at once (Δv = J / m) and a force accelerates it (a = F / m).
    ///         Gravity then acts on the result as on any other velocity: an upward push does not cancel a fall, and
    ///         gravity is not scaled while the push rises.
    ///     </para>
    ///     <para>
    ///         Vertical: gravity and the pushes make one ballistic speed, GravityVelocity.y + PhysicsVelocity.y. While it
    ///         rises it fades at ExternalEnvDrag; a fall does not fade. A jump's own rise is not part of it.
    ///         A push that cancels a fall is moved into GravityVelocity, so that stays the real fall speed.
    ///         On the ground a push that does not lift the character is taken by the ground.
    ///     </para>
    ///     <para>
    ///         Horizontal: the pushes' velocity fades at ExternalEnvDrag, plus ExternalGroundFriction on the ground.
    ///     </para>
    ///     <para>
    ///         The pushes' speed is capped at MaxExternalVelocity, horizontally and vertically apart.
    ///     </para>
    /// </summary>
    public static class ApplyPhysicsPush
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Execute(ICharacterControllerSettings settings, ref CharacterRigidTransform characterPhysics, float dt)
        {
            // accumulate physics forces from all scenes (current and portable experiences)
            Vector3 force = Vector3.zero;

            foreach (Vector3 contribution in characterPhysics.PhysicsForceContributions.Values)
                force += contribution;

            Vector3 acceleration = force / settings.CharacterMass; // a = F / m
            Vector3 deltaVelocity = characterPhysics.PhysicsImpulse / settings.CharacterMass; // Δv = J / m
            characterPhysics.PhysicsImpulse = Vector3.zero;

            bool idle = characterPhysics.PhysicsVelocity == Vector3.zero && deltaVelocity == Vector3.zero && acceleration == Vector3.zero;
            if (idle) return;

            // An upward impulse, or a force stronger than gravity, lifts the character off the ground
            if (characterPhysics.IsGrounded && (deltaVelocity.y > 0f || acceleration.y > Mathf.Abs(settings.Gravity)))
                characterPhysics.IsGrounded = false;

            characterPhysics.PhysicsVelocity += deltaVelocity + (acceleration * dt);

            float maxVelocity = settings.MaxExternalVelocity;

            ApplyVertical(settings, ref characterPhysics, maxVelocity, dt);
            ApplyHorizontal(settings, ref characterPhysics, maxVelocity, isForced: acceleration != Vector3.zero, dt);
        }

        private static void ApplyVertical(ICharacterControllerSettings settings, ref CharacterRigidTransform characterPhysics, float maxVelocity, float dt)
        {
            if (characterPhysics.IsGrounded)
            {
                // The ground takes a push that does not lift the character, and ends the pushes' speed on landing
                characterPhysics.PhysicsVelocity.y = 0f;
                return;
            }

            // A jump keeps its rise in GravityVelocity (positive while it rises): that part is the jump's own
            float gravityVelocity = Mathf.Min(characterPhysics.GravityVelocity.y, 0f);
            float ballisticVelocity = gravityVelocity + characterPhysics.PhysicsVelocity.y;

            // While the ballistic speed rises it fades: dv/dt = - drag · v. A fall does not fade
            if (ballisticVelocity > 0f)
                characterPhysics.PhysicsVelocity.y -= ballisticVelocity * Mathf.Min(1f, settings.ExternalEnvDrag * dt);

            // The pushes' part is capped over gravity's, so a push still balances a long fall
            characterPhysics.PhysicsVelocity.y = Mathf.Clamp(characterPhysics.PhysicsVelocity.y, -maxVelocity, maxVelocity - gravityVelocity);

            // The part of the push that cancels the fall goes back into GravityVelocity, which the glide, the legacy
            // impulse, the slope slide and the stun read alone: it stays the real fall speed. The ballistic speed is the same
            if (characterPhysics.GravityVelocity.y < 0f && characterPhysics.PhysicsVelocity.y > 0f)
            {
                float cancelled = Mathf.Min(-characterPhysics.GravityVelocity.y, characterPhysics.PhysicsVelocity.y);
                characterPhysics.GravityVelocity.y += cancelled;
                characterPhysics.PhysicsVelocity.y -= cancelled;
            }
        }

        private static void ApplyHorizontal(ICharacterControllerSettings settings, ref CharacterRigidTransform characterPhysics, float maxVelocity, bool isForced, float dt)
        {
            float damping = ApplyExternalVelocityDragAndClamp.Damping(settings, characterPhysics.IsGrounded);

            var horizontal = new Vector2(characterPhysics.PhysicsVelocity.x, characterPhysics.PhysicsVelocity.z);
            horizontal *= Mathf.Max(0f, 1f - (damping * dt));

            if (horizontal.sqrMagnitude > maxVelocity * maxVelocity)
                horizontal = horizontal.normalized * maxVelocity;
            else if (!isForced && horizontal.sqrMagnitude < ApplyExternalVelocityDragAndClamp.MIN_SQR_VELOCITY_THRESHOLD)
                horizontal = Vector2.zero; // a force keeps a speed this slow: it would never build up otherwise

            characterPhysics.PhysicsVelocity.x = horizontal.x;
            characterPhysics.PhysicsVelocity.z = horizontal.y;
        }
    }
}
