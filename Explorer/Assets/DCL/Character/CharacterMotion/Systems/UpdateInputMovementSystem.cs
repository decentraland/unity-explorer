using Arch.Core;
using Arch.System;
using Arch.SystemGroups;
using DCL.Character.Components;
using DCL.CharacterMotion.Components;
using DCL.Input;
using DCL.Input.Systems;
using DCL.SDKComponents.InputModifier.Components;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DCL.CharacterMotion.Systems
{
    [UpdateInGroup(typeof(InputGroup))]
    public partial class UpdateInputMovementSystem : UpdateInputSystem<MovementInputComponent, PlayerComponent>
    {
        private readonly InputAction movementAxis;
        private readonly InputAction sprintAction;
        private readonly InputAction walkAction;

        public UpdateInputMovementSystem(World world) : base(world)
        {
            movementAxis = DCLInput.Instance.Player.Movement;
            sprintAction = DCLInput.Instance.Player.Sprint;
            walkAction = DCLInput.Instance.Player.Walk;
        }

        protected override void Update(float t)
        {
            UpdateInputQuery(World);
        }

        [Query]
        private void UpdateInput(ref MovementInputComponent inputToUpdate, in InputModifierComponent inputModifierComponent)
        {
            if (!movementAxis.enabled || inputModifierComponent is { DisableAll: true } or { DisableWalk: true, DisableJog: true, DisableRun: true })
            {
                inputToUpdate.Axes = Vector2.zero;
                DCL.CharacterMotion.LocomotionRecorder.UnityLatencyCapture.Input(inputToUpdate.Axes);
                return;
            }

            inputToUpdate.Axes = movementAxis.ReadValue<Vector2>();
            DCL.CharacterMotion.LocomotionRecorder.UnityLatencyCapture.Input(inputToUpdate.Axes);

            if (inputToUpdate.Axes == Vector2.zero)
                inputToUpdate.Kind = MovementKind.Idle;
            else
            {
                bool runPressed = sprintAction.IsPressed();
                bool walkPressed = walkAction.IsPressed();

                inputToUpdate.Kind = ProcessInputMovementKind(inputModifierComponent, runPressed, walkPressed);
            }
        }

        internal static MovementKind ProcessInputMovementKind(InputModifierComponent inputModifierComponent, bool runPressed, bool walkPressed)
        {
            // Running action wins over walking
            if (runPressed)
            {
                if (inputModifierComponent.DisableRun)
                    return inputModifierComponent.DisableJog ? MovementKind.Walk : MovementKind.Jog;

                return MovementKind.Run;
            }

            if (walkPressed)
            {
                if (inputModifierComponent.DisableWalk)
                    return inputModifierComponent.DisableJog ? MovementKind.Run : MovementKind.Jog;

                return MovementKind.Walk;
            }

            if (inputModifierComponent.DisableJog)
            {
                if (inputModifierComponent.DisableWalk)
                    return MovementKind.Run;

                return MovementKind.Walk;
            }

            return MovementKind.Jog;
        }
    }
}
