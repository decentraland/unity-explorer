using Cysharp.Threading.Tasks;
using DCL.UI.Buttons;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using Object = UnityEngine.Object;

namespace DCL.Tests.PlayMode.UI
{
    /// <summary>
    ///     Drives the button through the real input module with the client's own UI actions. The tests step the Input System
    ///     and the event system by hand, so one <see cref="Step" /> is one frame.
    /// </summary>
    public class ApprovalButtonShould : InputTestFixture
    {
        private static readonly Vector2 ON_BUTTON = new (50f, 50f);
        private static readonly Vector2 ELSEWHERE = new (500f, 500f);

        private DCLInput dclInput = null!;
        private GameObject eventSystemGo = null!;
        private GameObject buttonGo = null!;
        private EventSystem eventSystem = null!;
        private ApprovalButton button = null!;
        private CancellationTokenSource cts = null!;

        private Mouse physicalMouse = null!;
        private Mouse virtualMouse = null!;

        [SetUp]
        public override void Setup()
        {
            base.Setup();

            physicalMouse = AddPhysicalDevice<Mouse>();
            virtualMouse = InputSystem.AddDevice<Mouse>("VirtualMouse");

            dclInput = new DCLInput();
            dclInput.UI.Enable();

            eventSystemGo = new GameObject("EventSystem");
            eventSystem = eventSystemGo.AddComponent<EventSystem>();

            var module = eventSystemGo.AddComponent<InputSystemUIInputModule>();
            module.point = InputActionReference.Create(dclInput.UI.Point);
            module.leftClick = InputActionReference.Create(dclInput.UI.Click);
            module.submit = InputActionReference.Create(dclInput.UI.Submit);

            buttonGo = new GameObject("Approve", typeof(RectTransform));
            button = buttonGo.AddComponent<ApprovalButton>();
            eventSystemGo.AddComponent<AreaRaycaster>().Cover(buttonGo, new Rect(0f, 0f, 100f, 100f));

            cts = new CancellationTokenSource();

            // The event system only activates its module on the first update.
            Step();
            Step();

            // Shown again now that the module runs, as a popup is in the client.
            ShowAgain();
            Wait(ApprovalButton.RESPONSE_DELAY);
        }

        [TearDown]
        public override void TearDown()
        {
            cts.Cancel();
            cts.Dispose();
            Object.DestroyImmediate(buttonGo);
            Object.DestroyImmediate(eventSystemGo);
            dclInput.UI.Disable();
            dclInput.Dispose();
            base.TearDown();
        }

        [Test]
        public void ApproveAPhysicalMouseClick()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            PointAt(physicalMouse, ON_BUTTON);
            Click(physicalMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void ApproveAPhysicalClickThatStartsAndEndsInOneFrame()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            PointAt(physicalMouse, ON_BUTTON);

            // Act
            QueueMouse(physicalMouse, ON_BUTTON, pressed: true);
            QueueMouse(physicalMouse, ON_BUTTON, pressed: false);
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void ApproveAPhysicalTouch()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            Touchscreen touchscreen = AddPhysicalDevice<Touchscreen>();

            // Act
            BeginTouch(1, ON_BUTTON, queueEventOnly: true, screen: touchscreen);
            Step();
            EndTouch(1, ON_BUTTON, queueEventOnly: true, screen: touchscreen);
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void ApproveAPhysicalPenTap()
        {
            // Arrange
            Pen pen = AddPhysicalDevice<Pen>();
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            InputSystem.QueueStateEvent(pen, new PenState { position = ON_BUTTON });
            Step();

            // Act
            InputSystem.QueueStateEvent(pen, new PenState { position = ON_BUTTON }.WithButton(PenButton.Tip));
            Step();
            InputSystem.QueueStateEvent(pen, new PenState { position = ON_BUTTON });
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void ApproveAPhysicalGamepadClickAtThePhysicalPointer()
        {
            // Arrange
            Gamepad gamepad = AddPhysicalDevice<Gamepad>();
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            PointAt(physicalMouse, ON_BUTTON);

            // Act
            InputSystem.QueueStateEvent(gamepad, new GamepadState(GamepadButton.West));
            Step();
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void KeepWaitingAfterAVirtualMouseClick()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            PointAt(virtualMouse, ON_BUTTON);
            Click(virtualMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingAfterARemoteMouseClick()
        {
            // Arrange
            Mouse remoteMouse = AddPhysicalDevice<Mouse>();
            AddFlag(remoteMouse, "Remote");
            Assert.That(remoteMouse.remote, Is.True);
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            PointAt(remoteMouse, ON_BUTTON);
            Click(remoteMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingAfterAVirtualTouch()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            Touchscreen touchscreen = InputSystem.AddDevice<Touchscreen>("VirtualTouchscreen");

            // Act
            BeginTouch(1, ON_BUTTON, queueEventOnly: true, screen: touchscreen);
            Step();
            EndTouch(1, ON_BUTTON, queueEventOnly: true, screen: touchscreen);
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingAfterEnterOnAVirtualKeyboard()
        {
            // Arrange
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>("VirtualKeyboard");
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            eventSystem.SetSelectedGameObject(buttonGo);

            // Act
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingAfterASemanticClick()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            var eventData = new PointerEventData(eventSystem) { position = ON_BUTTON, button = PointerEventData.InputButton.Left };

            // Act
            ExecuteEvents.Execute(buttonGo, eventData, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(buttonGo, eventData, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(buttonGo, eventData, ExecuteEvents.pointerClickHandler);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingAfterASemanticSubmit()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            eventSystem.SetSelectedGameObject(buttonGo);

            // Act
            ExecuteEvents.Execute(buttonGo, new BaseEventData(eventSystem), ExecuteEvents.submitHandler);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingAfterOnClickIsInvoked()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            button.onClick.Invoke();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingWhenOnlyTheVirtualPointerRestsOnTheButton()
        {
            // Arrange: the physical mouse clicks without moving, while it points somewhere else.
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            PointAt(physicalMouse, ELSEWHERE);
            PointAt(virtualMouse, ON_BUTTON);

            // Act
            Click(physicalMouse, ELSEWHERE);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingWhenAPhysicalMouseOnlyMovesDuringAVirtualClick()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            PointAt(physicalMouse, ON_BUTTON);

            // Act: the movement comes last in each frame, so the event names the physical mouse.
            QueueMouse(virtualMouse, ON_BUTTON, pressed: true);
            QueueMouse(physicalMouse, ON_BUTTON + Vector2.right, pressed: false);
            Step();
            QueueMouse(virtualMouse, ON_BUTTON, pressed: false);
            QueueMouse(physicalMouse, ON_BUTTON, pressed: false);
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void ApproveAPhysicalClickAfterAVirtualOne()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            PointAt(virtualMouse, ON_BUTTON);
            Click(virtualMouse, ON_BUTTON);

            // Act
            PointAt(physicalMouse, ON_BUTTON);
            Click(physicalMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void ApproveAPhysicalClickAfterAVirtualMouseTookOverThePointer()
        {
            // Arrange: the module keeps the pointer it made for the first device and names the device that joined last.
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            PointAt(physicalMouse, ELSEWHERE);
            PointAt(virtualMouse, ON_BUTTON);

            // Act
            PointAt(physicalMouse, ON_BUTTON);
            Click(physicalMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void ApproveAMouseClickAfterAPenWasUsed()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            Pen pen = AddPhysicalDevice<Pen>();
            PointAt(physicalMouse, ELSEWHERE);
            InputSystem.QueueStateEvent(pen, new PenState { position = ELSEWHERE + Vector2.up });
            Step();

            // Act
            PointAt(physicalMouse, ON_BUTTON);
            Click(physicalMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void ApproveAGamepadClickAfterAVirtualMouseTookOverThePointer()
        {
            // Arrange
            Gamepad gamepad = AddPhysicalDevice<Gamepad>();
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            PointAt(physicalMouse, ELSEWHERE);
            PointAt(virtualMouse, ELSEWHERE);
            PointAt(physicalMouse, ON_BUTTON);

            // Act
            InputSystem.QueueStateEvent(gamepad, new GamepadState(GamepadButton.West));
            Step();
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void KeepWaitingAfterAClickRightAfterItWasShown()
        {
            // Arrange
            PointAt(physicalMouse, ON_BUTTON);
            ShowAgain();
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            Click(physicalMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingWhenThePressCameTooEarlyAndTheReleaseDidNot()
        {
            // Arrange
            PointAt(physicalMouse, ON_BUTTON);
            ShowAgain();
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            QueueMouse(physicalMouse, ON_BUTTON, pressed: true);
            Step();
            Wait(ApprovalButton.RESPONSE_DELAY);
            QueueMouse(physicalMouse, ON_BUTTON, pressed: false);
            Step();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void KeepWaitingWhileClicksFollowEachOtherQuickly()
        {
            // Arrange
            PointAt(physicalMouse, ON_BUTTON);
            ShowAgain();
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            for (var i = 0; i < 10; i++)
            {
                Click(physicalMouse, ON_BUTTON);
                Wait(ApprovalButton.RESPONSE_DELAY / 2);
            }

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void ApproveAClickAfterAPauseThatFollowsAnEarlyOne()
        {
            // Arrange
            PointAt(physicalMouse, ON_BUTTON);
            ShowAgain();
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            Click(physicalMouse, ON_BUTTON);

            // Act
            Wait(ApprovalButton.RESPONSE_DELAY);
            Click(physicalMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void KeepWaitingAfterAClickInTheFrameThatFollowsALongOne()
        {
            // Arrange
            PointAt(physicalMouse, ON_BUTTON);
            ShowAgain();
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            currentTime += ApprovalButton.RESPONSE_DELAY * 2;
            Click(physicalMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void IgnoreAPhysicalClickWhileDisabled()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);
            button.interactable = false;

            // Act
            PointAt(physicalMouse, ON_BUTTON);
            Click(physicalMouse, ON_BUTTON);

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void StopWaitingWhenCancelled()
        {
            // Arrange
            UniTask approval = button.WaitForApprovalAsync(cts.Token);

            // Act
            cts.Cancel();

            // Assert
            Assert.That(approval.Status, Is.EqualTo(UniTaskStatus.Canceled));
        }

        [Test]
        public void CountAsShownOnlyWhileActive()
        {
            Assert.That(ApprovalButton.IsAnyShown, Is.True);

            buttonGo.SetActive(false);

            Assert.That(ApprovalButton.IsAnyShown, Is.False);
        }

        private void ShowAgain()
        {
            buttonGo.SetActive(false);
            buttonGo.SetActive(true);
        }

        /// <summary>Moves the clock of the Input System frame by frame, with one more frame as a margin for rounding.</summary>
        private void Wait(double seconds)
        {
            const double FRAME = 0.02;

            for (double waited = 0; waited < seconds + FRAME; waited += FRAME)
            {
                currentTime += FRAME;
                Step();
            }
        }

        private void PointAt(Mouse mouse, Vector2 position)
        {
            QueueMouse(mouse, position, pressed: false);
            Step();
        }

        private void Click(Mouse mouse, Vector2 position)
        {
            QueueMouse(mouse, position, pressed: true);
            Step();
            QueueMouse(mouse, position, pressed: false);
            Step();
        }

        private void Step()
        {
            InputSystem.Update();

            // Unity leaves the order of the two open, so the button counts the frame before it gets the click.
            if (buttonGo.activeInHierarchy)
                button.SendMessage("Update");

            eventSystem.SendMessage("Update");
        }

        private static void QueueMouse(Mouse mouse, Vector2 position, bool pressed) =>
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left, pressed));

        /// <summary>
        ///     A device the operating system reports is told apart by a flag only the native backend sets, and the test
        ///     runtime has no public way to report one.
        /// </summary>
        private static TDevice AddPhysicalDevice<TDevice>() where TDevice: InputDevice
        {
            var device = InputSystem.AddDevice<TDevice>();
            AddFlag(device, "Native");

            Assert.That(device.native, Is.True);
            return device;
        }

        private static void AddFlag(InputDevice device, string name)
        {
            FieldInfo flags = typeof(InputDevice).GetField("m_DeviceFlags", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var flag = (int)Enum.Parse(flags.FieldType, name);
            flags.SetValue(device, Enum.ToObject(flags.FieldType, (int)flags.GetValue(device) | flag));
        }

        /// <summary>Hits one object inside a screen area, so the tests need no rendered canvas.</summary>
        private class AreaRaycaster : BaseRaycaster
        {
            private GameObject target = null!;
            private Rect area;

            public override Camera eventCamera => null!;

            public void Cover(GameObject hitTarget, Rect screenArea)
            {
                target = hitTarget;
                area = screenArea;
            }

            public override void Raycast(PointerEventData eventData, List<RaycastResult> resultAppendList)
            {
                if (target.activeInHierarchy && area.Contains(eventData.position))
                    resultAppendList.Add(new RaycastResult { gameObject = target, module = this, screenPosition = eventData.position });
            }
        }
    }
}
