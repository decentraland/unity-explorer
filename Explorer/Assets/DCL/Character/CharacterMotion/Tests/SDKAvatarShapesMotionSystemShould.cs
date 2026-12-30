using Arch.Core;
using DCL.AvatarRendering.AvatarShape.UnityInterface;
using DCL.Character.CharacterMotion.Components;
using DCL.Character.CharacterMotion.Systems;
using DCL.Character.Components;
using DCL.CharacterMotion.Components;
using DCL.ECSComponents;
using ECS.TestSuite;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;

namespace DCL.Character.CharacterMotion.Tests
{
    public class SDKAvatarShapesMotionSystemShould : UnitySystemTestBase<SDKAvatarShapesMotionSystem>
    {
        private const float IDLE_BLEND = 0f;
        private const float WALK_BLEND = 1f;
        private const float JOG_BLEND = 2f;
        private const float RUN_BLEND = 3f;

        private GameObject avatarGameObject = null!;
        private Entity entity;

        [SetUp]
        public void Setup()
        {
            system = new SDKAvatarShapesMotionSystem(world);
            avatarGameObject = new GameObject("TestAvatarShape");

            entity = world.Create(
                new PBAvatarShape(),
                new CharacterTransform(avatarGameObject.transform),
                new CharacterInterpolationMovementComponent(Vector3.zero, Vector3.zero, Quaternion.identity),
                new CharacterAnimationComponent(),
                Substitute.For<IAvatarView>());
        }

        [TearDown]
        public void CleanUp()
        {
            Object.DestroyImmediate(avatarGameObject);
        }

        [Test]
        public void KeepPaceWithContinuouslyMovedTarget(
            [Values(1.5f, 8f, 10f, 20f)] float speed,
            [Values(30, 60, 144)] int fps)
        {
            // Act
            MoveTargetContinuously(speed, fps, duration: 3f);

            // Assert
            Assert.That(DistanceToTarget(), Is.LessThan(0.01f));
        }

        [TestCase(1.5f, WALK_BLEND)]
        [TestCase(8f, JOG_BLEND)]
        [TestCase(10f, RUN_BLEND)]
        [TestCase(20f, RUN_BLEND)]
        public void PlayAnimationMatchingTargetSpeed(float speed, float expectedBlend)
        {
            // Act
            MoveTargetContinuously(speed, fps: 60, duration: 3f);

            // Assert
            Assert.That(MovementBlend(), Is.EqualTo(expectedBlend));
        }

        [TestCase(3f, 10f, WALK_BLEND)]
        [TestCase(9f, 10f, WALK_BLEND)]
        [TestCase(3f, 20f, JOG_BLEND)]
        [TestCase(0.5f, 1.5f, WALK_BLEND)]
        [TestCase(0.5f, 3f, JOG_BLEND)]
        [TestCase(0.25f, 3f, RUN_BLEND)]
        public void PlayAnimationMatchingSpeedRelativeToBodyScale(float scale, float speed, float expectedBlend)
        {
            // Arrange
            avatarGameObject.transform.localScale = Vector3.one * scale;

            // Act
            MoveTargetContinuously(speed, fps: 60, duration: 3f);

            // Assert
            Assert.That(MovementBlend(), Is.EqualTo(expectedBlend));
        }

        [Test]
        public void PlayAnimationRelativeToBodyScaleWhenManagedByTween()
        {
            // Arrange
            avatarGameObject.transform.localScale = Vector3.one * 3f;
            ref CharacterInterpolationMovementComponent movement = ref world.Get<CharacterInterpolationMovementComponent>(entity);
            movement.IsPositionManagedByTween = true;
            movement.TargetPosition = Vector3.right;

            // Act
            system!.Update(0.1f);

            // Assert
            Assert.That(MovementBlend(), Is.EqualTo(WALK_BLEND));
        }

        [Test]
        public void KeepAnimationAndFacingBetweenSceneTicks()
        {
            // Arrange
            const float SPEED = 8f;
            const int FRAMES_PER_TICK = 6;
            const float DELTA_TIME = 1f / 60f;

            MoveTargetContinuously(SPEED, fps: 60, duration: 2f);

            // Act & Assert
            for (var frame = 0; frame < 120; frame++)
            {
                if (frame % FRAMES_PER_TICK == 0)
                    MoveTarget(Vector3.right * (SPEED * DELTA_TIME * FRAMES_PER_TICK));

                system!.Update(DELTA_TIME);

                Assert.That(MovementBlend(), Is.EqualTo(JOG_BLEND), $"Frame {frame}");
                Assert.That(Vector3.Angle(avatarGameObject.transform.forward, Vector3.right), Is.LessThan(5f), $"Frame {frame}");
            }
        }

        [Test]
        public void ReturnToIdleAndTargetRotationAfterTargetStops()
        {
            // Arrange
            MoveTargetContinuously(speed: 8f, fps: 60, duration: 2f);

            // Act
            UpdateFrames(fps: 60, duration: 2f);

            // Assert
            Assert.That(MovementBlend(), Is.EqualTo(IDLE_BLEND));
            Assert.That(Quaternion.Angle(avatarGameObject.transform.rotation, Quaternion.identity), Is.LessThan(6f));
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void ApproachSingleDistantTargetAtRunSpeed(int fps)
        {
            // Arrange
            UpdateFrames(fps, duration: 1f);

            // Act
            MoveTarget(Vector3.right * 10f);
            UpdateFrames(fps, duration: 0.5f);

            // Assert
            Assert.That(avatarGameObject.transform.position.x, Is.EqualTo(5f).Within(0.5f));
            Assert.That(MovementBlend(), Is.EqualTo(RUN_BLEND));
        }

        [Test]
        public void NotOvertakePositionManagedByTween()
        {
            // Arrange
            ref CharacterInterpolationMovementComponent movement = ref world.Get<CharacterInterpolationMovementComponent>(entity);
            movement.IsPositionManagedByTween = true;
            movement.TargetPosition = Vector3.right;

            // Act
            system!.Update(0.1f);

            // Assert
            Assert.That(avatarGameObject.transform.position, Is.EqualTo(Vector3.zero));
        }

        private void MoveTargetContinuously(float speed, int fps, float duration)
        {
            float deltaTime = 1f / fps;
            int frames = Mathf.RoundToInt(duration * fps);

            for (var i = 0; i < frames; i++)
            {
                MoveTarget(Vector3.right * (speed * deltaTime));
                system!.Update(deltaTime);
            }
        }

        private void UpdateFrames(int fps, float duration)
        {
            int frames = Mathf.RoundToInt(duration * fps);

            for (var i = 0; i < frames; i++)
                system!.Update(1f / fps);
        }

        private void MoveTarget(Vector3 displacement)
        {
            ref CharacterInterpolationMovementComponent movement = ref world.Get<CharacterInterpolationMovementComponent>(entity);
            movement.TargetPosition += displacement;
        }

        private float DistanceToTarget() =>
            Vector3.Distance(avatarGameObject.transform.position, world.Get<CharacterInterpolationMovementComponent>(entity).TargetPosition);

        private float MovementBlend() =>
            world.Get<CharacterAnimationComponent>(entity).States.MovementBlendValue;
    }
}
