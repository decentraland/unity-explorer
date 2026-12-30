using Arch.Core;
using Arch.System;
using Arch.SystemGroups;
using Arch.SystemGroups.DefaultSystemGroups;
using Arch.SystemGroups.Throttling;
using DCL.AvatarRendering.AvatarShape.UnityInterface;
using DCL.Character.CharacterMotion.Components;
using DCL.Character.Components;
using DCL.CharacterMotion.Animation;
using DCL.CharacterMotion.Components;
using DCL.Diagnostics;
using DCL.ECSComponents;
using DCL.Utilities;
using DCL.Utilities.Extensions;
using ECS.Abstract;
using UnityEngine;

namespace DCL.Character.CharacterMotion.Systems
{
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    [LogCategory(ReportCategory.AVATAR)]
    [ThrottlingEnabled]
    public partial class SDKAvatarShapesMotionSystem : BaseUnityLoopSystem
    {
        private const float DISTANCE_EPSILON = 0.0001f;
        private const float WALK_DISTANCE = 1.5f;
        private const float WALK_SPEED = 4f;
        private const float RUN_SPEED = 10f;
        private const float ROTATION_SPEED = 6.5f;
        private const float DOT_THRESHOLD = 0.999f;

        // Time constant of the target speed average: evens out the jitter between scene ticks and rendered frames.
        private const float TARGET_SPEED_SMOOTHING_TIME = 0.2f;

        // Margin over the target speed that lets the avatar close the gap accumulated while the average builds up.
        private const float CATCH_UP_FACTOR = 1.2f;

        // Longer than the interval between two ticks of a scene running at 5 FPS.
        private const float TARGET_MOVING_GRACE_TIME = 0.25f;

        internal SDKAvatarShapesMotionSystem(World world) : base(world) { }

        protected override void Update(float t)
        {
            UpdateMotionQuery(World, t);
        }

        [Query]
        [All(typeof(PBAvatarShape))]
        private void UpdateMotion(
            [Data] float deltaTime,
            in IAvatarView view,
            in CharacterTransform characterTransformComponent,
            ref CharacterInterpolationMovementComponent characterInterpolationMovementComponent,
            ref CharacterAnimationComponent animationComponent)
        {
            UpdateTargetSpeed(deltaTime, ref characterInterpolationMovementComponent);
            UpdatePosition(deltaTime, characterTransformComponent, in characterInterpolationMovementComponent);
            UpdateRotation(deltaTime, characterTransformComponent, in characterInterpolationMovementComponent);
            UpdateAnimations(deltaTime, view, characterTransformComponent, in characterInterpolationMovementComponent, ref animationComponent);

            characterInterpolationMovementComponent.LastPosition = characterTransformComponent.Transform.position;
        }

        /// <summary>
        ///     Averages the speed of the target while the scene moves it continuously. A jump must not translate into a high speed:
        ///     after a pause it is not sampled, and in the middle of a movement it is capped relative to the current average.
        /// </summary>
        private static void UpdateTargetSpeed(float deltaTime, ref CharacterInterpolationMovementComponent movementComponent)
        {
            movementComponent.TimeSinceTargetMoved += deltaTime;

            float targetDisplacement = Vector3.Distance(movementComponent.TargetPosition, movementComponent.LastTargetPosition);

            if (targetDisplacement < DISTANCE_EPSILON)
                return;

            if (IsTargetMoving(in movementComponent))
            {
                float maxSpeedSample = Mathf.Max(RUN_SPEED, movementComponent.TargetSpeed * 2f);
                float speedSample = Mathf.Min(targetDisplacement / movementComponent.TimeSinceTargetMoved, maxSpeedSample);
                float sampleWeight = 1f - Mathf.Exp(-movementComponent.TimeSinceTargetMoved / TARGET_SPEED_SMOOTHING_TIME);

                movementComponent.TargetSpeed = Mathf.Lerp(movementComponent.TargetSpeed, speedSample, sampleWeight);
            }
            else
                movementComponent.TargetSpeed = 0f;

            movementComponent.LastTargetPosition = movementComponent.TargetPosition;
            movementComponent.TimeSinceTargetMoved = 0f;
        }

        private static void UpdatePosition(
            float deltaTime,
            CharacterTransform transformComponent,
            in CharacterInterpolationMovementComponent movementComponent)
        {
            float distanceToTarget = Vector3.Distance(movementComponent.TargetPosition, movementComponent.LastPosition);

            if (distanceToTarget < DISTANCE_EPSILON)
            {
                transformComponent.Transform.position = movementComponent.TargetPosition;

                // Between two scene updates of a moving target the avatar keeps facing its movement direction
                if (!IsTargetMoving(in movementComponent))
                    UpdateRotation(deltaTime, transformComponent, movementComponent.TargetRotation);

                return;
            }

            // If the AvatarShape movement is already controlled by a tween, we skip it here
            if (movementComponent.IsPositionManagedByTween)
                return;

            Vector3 directionVector = movementComponent.LastPosition.GetDirection(movementComponent.TargetPosition);

            float movementSpeed = Mathf.Max(GetApproachSpeed(distanceToTarget), movementComponent.TargetSpeed * CATCH_UP_FACTOR);
            float distanceToMove = movementSpeed * deltaTime;
            if (distanceToMove * distanceToMove > directionVector.sqrMagnitude)
                distanceToMove = directionVector.magnitude;

            transformComponent.Transform.position = movementComponent.LastPosition + (directionVector.normalized * distanceToMove);
        }

        private static float GetApproachSpeed(float distanceToTarget) =>
            distanceToTarget >= WALK_DISTANCE ? RUN_SPEED : WALK_SPEED;

        private static bool IsTargetMoving(in CharacterInterpolationMovementComponent movementComponent) =>
            movementComponent.TimeSinceTargetMoved < TARGET_MOVING_GRACE_TIME;

        private static void UpdateRotation(
            float deltaTime,
            CharacterTransform transformComponent,
            in CharacterInterpolationMovementComponent movementComponent)
        {
            // If the AvatarShape rotation is already controlled by a tween, we skip it here
            if (movementComponent.IsRotationManagedByTween)
                return;

            var flattenDirection = movementComponent.LastPosition.GetYFlattenDirection(movementComponent.TargetPosition);
            if (flattenDirection == Vector3.zero)
                return;

            Quaternion targetRotation = Quaternion.LookRotation(flattenDirection, Vector3.up);
            UpdateRotation(deltaTime, transformComponent, targetRotation);
        }

        private static void UpdateRotation(float deltaTime, CharacterTransform characterTransformComponent, Quaternion targetRotation)
        {
            if (Quaternion.Dot(characterTransformComponent.Transform.rotation, targetRotation) > DOT_THRESHOLD)
                return;

            characterTransformComponent.Transform.rotation = Quaternion.Slerp(characterTransformComponent.Transform.rotation, targetRotation, ROTATION_SPEED * deltaTime);
        }

        private static void UpdateAnimations(
            float deltaTime,
            IAvatarView view,
            CharacterTransform characterTransformComponent,
            in CharacterInterpolationMovementComponent characterInterpolationMovementComponent,
            ref CharacterAnimationComponent animationComponent)
        {
            float distanceToTarget = Vector3.Distance(characterInterpolationMovementComponent.TargetPosition, characterInterpolationMovementComponent.LastPosition);
            float movementBlendValue = 0;

            if (distanceToTarget >= DISTANCE_EPSILON)
            {
                // A tween places the avatar exactly on the target, so the distance is what it covers in this frame
                float speed = characterInterpolationMovementComponent.IsPositionManagedByTween
                    ? Mathf.Round(distanceToTarget / deltaTime * 1000f) / 1000f
                    : GetAnimationSpeed(distanceToTarget, in characterInterpolationMovementComponent);

                movementBlendValue = RemotePlayerUtils.GetBlendValueFromSpeed(speed / GetBodyScale(characterTransformComponent));
            }
            else if (IsTargetMoving(in characterInterpolationMovementComponent))
                movementBlendValue = animationComponent.States.MovementBlendValue;

            SetGroundedMovement(ref animationComponent, movementBlendValue);

            // movement blend
            AnimationMovementBlendLogic.SetAnimatorParameters(ref animationComponent, view, animationComponent.States.IsGrounded, 0);

            // slide
            AnimationSlideBlendLogic.SetAnimatorParameters(ref animationComponent, view);

            // other states
            AnimationStatesLogic.SetAnimatorParameters(view, animationComponent.States, jumpTriggered: false, glidingTriggered: false);
        }

        private static float GetAnimationSpeed(float distanceToTarget, in CharacterInterpolationMovementComponent movementComponent)
        {
            // While the avatar keeps pace with a moving target its speed is the target's, which can be lower than the approach speed
            if (distanceToTarget < WALK_DISTANCE && movementComponent.TargetSpeed > 0f && IsTargetMoving(in movementComponent))
                return movementComponent.TargetSpeed;

            return Mathf.Max(GetApproachSpeed(distanceToTarget), movementComponent.TargetSpeed);
        }

        /// <summary>
        ///     The stride grows with the body, so the animation follows the speed relative to the body size.
        /// </summary>
        private static float GetBodyScale(CharacterTransform characterTransformComponent)
        {
            Vector3 scale = characterTransformComponent.Transform.lossyScale;
            return Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        }

        private static void SetGroundedMovement(ref CharacterAnimationComponent animationComponent, float movementBlendValue)
        {
            animationComponent.States.IsSliding = false;
            animationComponent.States.MovementBlendValue = movementBlendValue;
            animationComponent.States.SlideBlendValue = 0;
            animationComponent.States.IsGrounded = true;
            animationComponent.States.JumpCount = 0;
            animationComponent.States.IsLongJump = false;
            animationComponent.States.IsLongFall = false;
            animationComponent.States.IsFalling = false;
        }
    }
}
