using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using JetBrains.Annotations;
using System;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DCL.UI.Buttons
{
    /// <summary>
    ///     A button that responds to device input: an approval is a press and a release on a native, non-remote device,
    ///     made after the button has been on screen for a moment. Events sent to the UI in code, devices added in code,
    ///     submits and direct <see cref="Button.onClick" /> calls do not complete it. A state that code queues on a native
    ///     device is input of that device. Main thread only: the approval, the press and the count behind
    ///     <see cref="IsAnyShown" /> are kept without synchronization.
    /// </summary>
    public class ApprovalButton : Button
    {
        /// <summary>
        ///     In seconds, longer than the pause inside a double click. The button responds once it was shown for this long
        ///     and was not pressed for this long.
        /// </summary>
        public const double RESPONSE_DELAY = 0.6;

        // In seconds. A longer frame counts as this much, because nothing new was drawn while it lasted.
        private const double MAX_COUNTED_FRAME = 0.1;

        // In pixels. The two positions are the same reading unless another device moved the shared pointer.
        private const float POSITION_TOLERANCE = 1f;

        private static int shownCount;

        private UniTaskCompletionSource? approval;
        private bool isPressedOnDevice;
        private double shownFor;
        private double lastFrameTime;

        /// <summary>Whether an approval is being asked for on screen.</summary>
        public static bool IsAnyShown => shownCount > 0;

        /// <summary>Completes on the next press and release made on a device.</summary>
        public async UniTask WaitForApprovalAsync(CancellationToken ct)
        {
            approval = new UniTaskCompletionSource();
            await approval.Task.AttachExternalCancellation(ct);
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            isPressedOnDevice = IsMadeOnDevice(eventData, pressed: true);

            if (isPressedOnDevice && shownFor < RESPONSE_DELAY)
            {
                isPressedOnDevice = false;
                RestartResponseDelay();
            }

            if (isPressedOnDevice)
                base.OnPointerDown(eventData);
        }

        public override void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            bool isClickedOnDevice = isPressedOnDevice && IsMadeOnDevice(eventData, pressed: false);
            isPressedOnDevice = false;

            if (!isClickedOnDevice)
            {
                ReportHub.Log(ReportCategory.UI, $"A click on '{name}' was ignored: the button responds to device input once it was shown for {RESPONSE_DELAY} s");
                return;
            }

            if (!IsActive() || !IsInteractable())
                return;

            base.OnPointerClick(eventData);
            approval?.TrySetResult();
        }

        public override void OnSubmit(BaseEventData eventData) =>
            ReportHub.Log(ReportCategory.UI, $"A submit on '{name}' was ignored: the button responds to a pointer");

        protected override void OnEnable()
        {
            base.OnEnable();
            shownCount++;
            isPressedOnDevice = false;
            RestartResponseDelay();

            // The Input System notices a press shorter than a frame only on a control it was asked about before.
            if (EventSystem.current != null && EventSystem.current.currentInputModule is InputSystemUIInputModule module)
                HasNativeEdge(module, Vector2.zero, pressed: true);
        }

        protected override void OnDisable()
        {
            shownCount--;
            base.OnDisable();
        }

        [UsedImplicitly] // Unity event function.
        private void Update()
        {
            double now = InputState.currentTime;
            shownFor += Math.Min(now - lastFrameTime, MAX_COUNTED_FRAME);
            lastFrameTime = now;
        }

        private void RestartResponseDelay()
        {
            shownFor = 0;
            lastFrameTime = InputState.currentTime;
        }

        private static bool IsMadeOnDevice(PointerEventData eventData, bool pressed)
        {
            if (eventData is not ExtendedPointerEventData extendedData)
                return false;

            // A touch has a pointer of its own. Every mouse and pen shares one, and the device the event names can be any
            // of them, so the press and the position are read from the devices themselves.
            return extendedData.pointerType == UIPointerType.Touch
                ? IsNative(extendedData.device)
                : eventData.currentInputModule is InputSystemUIInputModule module && HasNativeEdge(module, eventData.position, pressed);
        }

        /// <summary>
        ///     Whether a native control bound to the click was pressed (or released) this frame at the position. A control
        ///     without a position of its own, such as a gamepad button, clicks where a native pointer is.
        /// </summary>
        private static bool HasNativeEdge(InputSystemUIInputModule module, Vector2 position, bool pressed)
        {
            if (module.leftClick == null)
                return false;

            var found = false;

            // No early exit, so that every control is asked about.
            foreach (InputControl control in module.leftClick.action.controls)
                if (control is ButtonControl button && IsNative(button.device)
                                                    && (pressed ? button.wasPressedThisFrame : button.wasReleasedThisFrame))
                    found |= button.device is Pointer pointer ? IsAt(pointer, position) : IsAnyNativePointerAt(position);

            return found;
        }

        private static bool IsAnyNativePointerAt(Vector2 position)
        {
            foreach (InputDevice device in InputSystem.devices)
                if (device is Pointer pointer && IsNative(pointer) && IsAt(pointer, position))
                    return true;

            return false;
        }

        private static bool IsAt(Pointer pointer, Vector2 position) =>
            (pointer.position.ReadValue() - position).sqrMagnitude < POSITION_TOLERANCE * POSITION_TOLERANCE;

        private static bool IsNative(InputDevice? device) =>
            device is { native: true, remote: false };
    }
}
