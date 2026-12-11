using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;

namespace DCL.CharacterMotion.LocomotionRecorder
{
    /// <summary>A stock <see cref="Mouse" /> that keeps running while the window is unfocused, so the Input System does not reset it with the user's devices.</summary>
    [InputControlLayout(canRunInBackground = true, hideInUI = true)]
    public class LocomotionRecorderMouse : Mouse { }

    /// <summary>
    ///     Plays a scenario's look track: a virtual mouse whose motion (the track's motion since the previous frame,
    ///     none on the t = 0 frame) is queued right before every dynamic Input System update, so the same frame's
    ///     <c>UpdateCameraInputSystem</c> reads it through the production <c>Camera.Delta</c> action
    ///     (<c>&lt;Mouse&gt;/delta</c>) and the camera turns as with a physical mouse: the cursor-lock gate,
    ///     <c>ApplyCinemachineCameraInputSystem</c> and the axes' speed, acceleration and deceleration that
    ///     <c>ApplyCinemachineSettingsSystem</c> sets from the sensitivity all apply. No buttons are pressed; the pointer
    ///     stays at the screen centre. Created by the first suite with a look track and kept until the recorder is
    ///     disposed.
    /// </summary>
    public sealed class LocomotionMouseInput : IDisposable
    {
        private readonly LocomotionSuiteSession session;
        private readonly Mouse mouse;

        public LocomotionMouseInput(LocomotionSuiteSession session)
        {
            this.session = session;

            InputSystem.RegisterLayout<LocomotionRecorderMouse>();
            mouse = InputSystem.AddDevice<LocomotionRecorderMouse>(nameof(LocomotionRecorderMouse));
            InputSystem.onBeforeUpdate += QueueLook;
        }

        public void Dispose()
        {
            InputSystem.onBeforeUpdate -= QueueLook;

            if (mouse.added)
                InputSystem.RemoveDevice(mouse);

            InputSystem.RemoveLayout(nameof(LocomotionRecorderMouse));
        }

        /// <summary>
        ///     Events queued before an update are processed by that update. A still mouse queues nothing: the Input System
        ///     resets a pointer's delta at the start of every update.
        /// </summary>
        private void QueueLook()
        {
            if (InputState.currentUpdateType != InputUpdateType.Dynamic)
                return;

            if (!session.TryGetDrivenLook(out Vector2 delta) || delta == Vector2.zero)
                return;

            InputSystem.QueueStateEvent(mouse, new MouseState
            {
                position = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f),
                delta = delta,
            });
        }
    }
}
