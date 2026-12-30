using UnityEngine;

namespace DCL.Character.CharacterMotion.Components
{
    public struct CharacterInterpolationMovementComponent
    {
        public Vector3 LastPosition;
        public Vector3 TargetPosition;
        public Quaternion TargetRotation;
        public bool IsPositionManagedByTween;
        public bool IsRotationManagedByTween;

        /// <summary>
        ///     The <see cref="TargetPosition" /> that was last accounted for in <see cref="TargetSpeed" />.
        /// </summary>
        public Vector3 LastTargetPosition;

        /// <summary>
        ///     Smoothed speed, in m/s, at which the scene moves the target. Only refreshed when the target moves.
        /// </summary>
        public float TargetSpeed;

        public float TimeSinceTargetMoved;

        public CharacterInterpolationMovementComponent(
            Vector3 lastPosition,
            Vector3 targetPosition,
            Quaternion targetRotation,
            bool isPositionManagedByTween = false,
            bool isRotationManagedByTween = false)
        {
            LastPosition = lastPosition;
            TargetPosition = targetPosition;
            TargetRotation = targetRotation;
            IsPositionManagedByTween = isPositionManagedByTween;
            IsRotationManagedByTween = isRotationManagedByTween;
            LastTargetPosition = targetPosition;
            TargetSpeed = 0f;
            TimeSinceTargetMoved = 0f;
        }
    }
}
