using Arch.Core;
using DCL.CharacterMotion.Components;
using DCL.CharacterMotion.Settings;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;

namespace DCL.Character.CharacterMotion.Tests
{
    public class ApplyPhysicsPushShould
    {
        private const float DT = 0.02f;
        private const float DRAG = 1.5f;
        private const float GROUND_FRICTION = 4f;
        private const float MAX_VELOCITY = 50f;
        private const float TOLERANCE = 1e-4f;

        private ICharacterControllerSettings settings = null!;
        private World sceneWorld = null!;

        [SetUp]
        public void SetUp()
        {
            settings = Substitute.For<ICharacterControllerSettings>();
            settings.CharacterMass.Returns(1f);
            settings.Gravity.Returns(-10f);
            settings.ExternalEnvDrag.Returns(DRAG);
            settings.ExternalGroundFriction.Returns(GROUND_FRICTION);
            settings.MaxExternalVelocity.Returns(MAX_VELOCITY);

            sceneWorld = World.Create();
        }

        [TearDown]
        public void TearDown()
        {
            sceneWorld.Dispose();
        }

        [Test]
        public void LaunchGroundedCharacterOnUpwardImpulse()
        {
            var rigidTransform = new CharacterRigidTransform { IsGrounded = true, PhysicsImpulse = Vector3.up * 20f };

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.IsFalse(rigidTransform.IsGrounded, "An upward impulse lifts the character off the ground");
            Assert.AreEqual(20f * (1f - (DRAG * DT)), rigidTransform.PhysicsVelocity.y, TOLERANCE, "The rising speed fades over the tick");
            Assert.AreEqual(Vector3.zero, rigidTransform.PhysicsImpulse, "The impulse is consumed");
        }

        [Test]
        public void KeepTheFallOnUpwardImpulse()
        {
            var rigidTransform = new CharacterRigidTransform
            {
                IsGrounded = false,
                GravityVelocity = Vector3.down * 17f,
                PhysicsImpulse = Vector3.up * 20f,
            };

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.AreEqual(-17f, rigidTransform.GravityVelocity.y, TOLERANCE, "A physics impulse does not cancel the fall");

            // only the ballistic speed, 20 - 17, fades
            Assert.AreEqual(20f - (3f * DRAG * DT), rigidTransform.PhysicsVelocity.y, TOLERANCE);
        }

        [Test]
        public void LeaveForceWeakerThanGravityToTheGround()
        {
            var rigidTransform = new CharacterRigidTransform { IsGrounded = true };
            rigidTransform.PhysicsForceContributions[sceneWorld] = Vector3.up * 5f;

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.IsTrue(rigidTransform.IsGrounded);
            Assert.AreEqual(0f, rigidTransform.PhysicsVelocity.y);
        }

        [Test]
        public void LiftGroundedCharacterOnForceStrongerThanGravity()
        {
            var rigidTransform = new CharacterRigidTransform { IsGrounded = true };
            rigidTransform.PhysicsForceContributions[sceneWorld] = Vector3.up * 15f;

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.IsFalse(rigidTransform.IsGrounded);
            Assert.AreEqual(15f * DT * (1f - (DRAG * DT)), rigidTransform.PhysicsVelocity.y, TOLERANCE);
        }

        [Test]
        public void NotFadeAFall()
        {
            var rigidTransform = new CharacterRigidTransform
            {
                IsGrounded = false,
                GravityVelocity = Vector3.down * 10f,
                PhysicsVelocity = Vector3.up * 5f,
            };

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.AreEqual(5f, rigidTransform.PhysicsVelocity.y, TOLERANCE);
        }

        [Test]
        public void NotCountARisingJumpInTheBallisticSpeed()
        {
            // A jump keeps its rise in GravityVelocity: only the push's own speed fades
            var rigidTransform = new CharacterRigidTransform
            {
                IsGrounded = false,
                GravityVelocity = Vector3.up * 8f,
                PhysicsVelocity = Vector3.up * 5f,
            };

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.AreEqual(5f * (1f - (DRAG * DT)), rigidTransform.PhysicsVelocity.y, TOLERANCE);
        }

        [Test]
        public void EndTheVerticalSpeedOnLanding()
        {
            var rigidTransform = new CharacterRigidTransform { IsGrounded = true, PhysicsVelocity = new Vector3(2f, 3f, 0f) };

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.AreEqual(0f, rigidTransform.PhysicsVelocity.y);
            Assert.Greater(rigidTransform.PhysicsVelocity.x, 0f, "The horizontal speed goes on, fading");
        }

        [Test]
        public void FadeHorizontalSpeedFasterOnTheGround()
        {
            var airborne = new CharacterRigidTransform { IsGrounded = false, PhysicsVelocity = Vector3.right * 10f };
            var grounded = new CharacterRigidTransform { IsGrounded = true, PhysicsVelocity = Vector3.right * 10f };

            ApplyPhysicsPush.Execute(settings, ref airborne, DT);
            ApplyPhysicsPush.Execute(settings, ref grounded, DT);

            Assert.AreEqual(10f * (1f - (DRAG * DT)), airborne.PhysicsVelocity.x, TOLERANCE);
            Assert.AreEqual(10f * (1f - ((DRAG + GROUND_FRICTION) * DT)), grounded.PhysicsVelocity.x, TOLERANCE);
        }

        [Test]
        public void CapHorizontalAndVerticalSpeedApart()
        {
            var rigidTransform = new CharacterRigidTransform { IsGrounded = false, PhysicsImpulse = new Vector3(100f, 100f, 0f) };

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.AreEqual(MAX_VELOCITY, rigidTransform.PhysicsVelocity.x, TOLERANCE);
            Assert.AreEqual(MAX_VELOCITY, rigidTransform.PhysicsVelocity.y, TOLERANCE);
        }

        [Test]
        public void SumForcesFromAllWorlds()
        {
            using World otherWorld = World.Create();
            var rigidTransform = new CharacterRigidTransform { IsGrounded = false };
            rigidTransform.PhysicsForceContributions[sceneWorld] = Vector3.right * 10f;
            rigidTransform.PhysicsForceContributions[otherWorld] = Vector3.right * 5f;

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.AreEqual(15f * DT * (1f - (DRAG * DT)), rigidTransform.PhysicsVelocity.x, TOLERANCE);
        }

        [Test]
        public void LeaveLegacyPushStateUntouched()
        {
            var rigidTransform = new CharacterRigidTransform
            {
                IsGrounded = false,
                ExternalVelocity = new Vector3(1f, 2f, 3f),
                ExternalImpulse = Vector3.up * 4f,
                PhysicsImpulse = Vector3.up * 20f,
            };

            ApplyPhysicsPush.Execute(settings, ref rigidTransform, DT);

            Assert.AreEqual(new Vector3(1f, 2f, 3f), rigidTransform.ExternalVelocity);
            Assert.AreEqual(Vector3.up * 4f, rigidTransform.ExternalImpulse);
        }
    }
}
