using DCL.CharacterCamera.Components;
using UnityEngine;
using UnityEngine.InputSystem;
using Utility.Json;

namespace DCL.Analytics.Systems
{
    /// <summary>
    ///     Which kinds of input the player used since the last report, and how long ago the latest one was.
    ///     Records only the kind: never which key was pressed or where the pointer was.
    /// </summary>
    public class PlayerInputActivity
    {
        private float? lastInputTime;
        private bool keyboardUsed;
        private bool mouseUsed;
        private bool gamepadUsed;
        private bool cameraMoved;

        public void SampleDevices(float now)
        {
            if (Keyboard.current is { } keyboard && keyboard.anyKey.isPressed)
                Mark(ref keyboardUsed, now);

            if (Mouse.current is { } mouse && IsInUse(mouse))
                Mark(ref mouseUsed, now);

            if ((Gamepad.current is { } gamepad && IsInUse(gamepad)) || (Joystick.current is { } joystick && IsInUse(joystick)))
                Mark(ref gamepadUsed, now);
        }

        public void SampleCamera(in CameraInput cameraInput, float now)
        {
            if (cameraInput.ZoomIn || cameraInput.ZoomOut
                                   || cameraInput.Delta != Vector2.zero
                                   || cameraInput.FreeMovement != Vector2.zero
                                   || cameraInput.FreePanning != Vector2.zero)
                Mark(ref cameraMoved, now);
        }

        /// <summary>
        ///     Writes the activity since the previous call and starts a new window.
        ///     The time of the latest input carries over, so it keeps growing while the player is idle.
        /// </summary>
        public void Report(JsonObjectBuilder jsonObjectBuilder, float now)
        {
            if (lastInputTime.HasValue)
                jsonObjectBuilder.Set("seconds_since_last_input", now - lastInputTime.Value);

            jsonObjectBuilder.Set("input_keyboard", keyboardUsed);
            jsonObjectBuilder.Set("input_mouse", mouseUsed);
            jsonObjectBuilder.Set("input_gamepad", gamepadUsed);
            jsonObjectBuilder.Set("input_camera", cameraMoved);

            keyboardUsed = false;
            mouseUsed = false;
            gamepadUsed = false;
            cameraMoved = false;
        }

        private void Mark(ref bool used, float now)
        {
            used = true;
            lastInputTime = now;
        }

        private static bool IsInUse(Mouse mouse) =>
            mouse.delta.ReadValue() != Vector2.zero
            || mouse.scroll.ReadValue() != Vector2.zero
            || mouse.leftButton.isPressed
            || mouse.rightButton.isPressed
            || mouse.middleButton.isPressed
            || mouse.forwardButton.isPressed
            || mouse.backButton.isPressed;

        // The sticks apply the Input System's dead zone, so a drifting pad at rest reads as zero.
        private static bool IsInUse(Gamepad gamepad) =>
            gamepad.leftStick.ReadValue() != Vector2.zero
            || gamepad.rightStick.ReadValue() != Vector2.zero
            || gamepad.dpad.ReadValue() != Vector2.zero
            || gamepad.buttonSouth.isPressed
            || gamepad.buttonEast.isPressed
            || gamepad.buttonWest.isPressed
            || gamepad.buttonNorth.isPressed
            || gamepad.leftShoulder.isPressed
            || gamepad.rightShoulder.isPressed
            || gamepad.leftTrigger.isPressed
            || gamepad.rightTrigger.isPressed
            || gamepad.leftStickButton.isPressed
            || gamepad.rightStickButton.isPressed
            || gamepad.startButton.isPressed
            || gamepad.selectButton.isPressed;

        private static bool IsInUse(Joystick joystick) =>
            joystick.stick.ReadValue() != Vector2.zero || joystick.trigger.isPressed;
    }
}
