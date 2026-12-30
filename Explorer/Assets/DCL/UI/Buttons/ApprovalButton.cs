using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using System.Threading;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DCL.UI.Buttons
{
    /// <summary>
    ///     A button that responds to device input: an approval is a press and a release on a pointer device the operating
    ///     system reported. Events built in code, devices added in code, submits and direct <see cref="Button.onClick" />
    ///     calls do not complete it.
    /// </summary>
    public class ApprovalButton : Button
    {
        // In pixels. The two positions are the same reading unless another device moved the shared pointer.
        private const float POSITION_TOLERANCE = 1f;

        private static int shownCount;

        /// <summary>Whether an approval is being asked for on screen.</summary>
        public static bool IsAnyShown => shownCount > 0;

        private UniTaskCompletionSource? approval;
        private bool isPressedByPerson;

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

            isPressedByPerson = IsMadeByPerson(eventData, pressed: true);

            if (isPressedByPerson)
                base.OnPointerDown(eventData);
        }

        public override void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            bool isClickedByPerson = isPressedByPerson && IsMadeByPerson(eventData, pressed: false);
            isPressedByPerson = false;

            if (!isClickedByPerson)
            {
                ReportHub.LogWarning(ReportCategory.UI, $"A click on '{name}' was ignored: the button responds to device input");
                return;
            }

            if (!IsActive() || !IsInteractable())
                return;

            base.OnPointerClick(eventData);
            approval?.TrySetResult();
        }

        public override void OnSubmit(BaseEventData eventData) =>
            ReportHub.LogWarning(ReportCategory.UI, $"A submit on '{name}' was ignored: the button responds to a pointer");

        protected override void OnEnable()
        {
            base.OnEnable();
            shownCount++;
            isPressedByPerson = false;

            // The Input System notices a press shorter than a frame only on a control it was asked about before.
            if (EventSystem.current != null && EventSystem.current.currentInputModule is InputSystemUIInputModule module)
                HasPhysicalEdge(module, pressed: true);
        }

        protected override void OnDisable()
        {
            shownCount--;
            base.OnDisable();
        }

        private static bool IsMadeByPerson(PointerEventData eventData, bool pressed)
        {
            if (eventData is not ExtendedPointerEventData { device: Pointer pointer } extendedData || !IsPhysical(pointer))
                return false;

            // A touch has a pointer of its own. Every mouse and pen shares one, named after whichever device sent the last
            // event, so the position and the press are read from the device itself.
            return extendedData.pointerType == UIPointerType.Touch
                   || ((pointer.position.ReadValue() - eventData.position).sqrMagnitude < POSITION_TOLERANCE * POSITION_TOLERANCE
                       && eventData.currentInputModule is InputSystemUIInputModule module
                       && HasPhysicalEdge(module, pressed));
        }

        /// <summary>
        ///     Whether a physical control bound to the click was pressed (or released) this frame. Not only the pointer's own
        ///     button: a gamepad button clicks at the mouse pointer.
        /// </summary>
        private static bool HasPhysicalEdge(InputSystemUIInputModule module, bool pressed)
        {
            if (module.leftClick == null)
                return false;

            var found = false;

            // No early exit, so that every control is asked about.
            foreach (InputControl control in module.leftClick.action.controls)
                if (control is ButtonControl button && IsPhysical(button.device))
                    found |= pressed ? button.wasPressedThisFrame : button.wasReleasedThisFrame;

            return found;
        }

        private static bool IsPhysical(InputDevice device) =>
            device.native && !device.remote;
    }
}
