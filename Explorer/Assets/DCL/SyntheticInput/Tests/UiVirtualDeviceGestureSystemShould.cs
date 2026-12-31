using Arch.Core;
using CRDT;
using Cysharp.Threading.Tasks;
using DCL.Character.CharacterCamera.Components;
using DCL.CharacterCamera;
using DCL.SDKComponents.SceneUI.Components;
using DCL.SyntheticInput.Core;
using DCL.SyntheticInput.Systems;
using DCL.SyntheticInput.UiSimulation;
using DCL.UI.Buttons;
using ECS.SceneLifeCycle;
using NSubstitute;
using NUnit.Framework;
using System.Collections;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace DCL.SyntheticInput.Tests
{
    public class UiVirtualDeviceGestureSystemShould : InputTestFixture
    {
        private World world = null!;
        private Entity playerEntity;
        private Entity cameraEntity;
        private GameObject cameraGo = null!;
        private GameObject approvalGo = null!;
        private AutomationVirtualDevices devices = null!;
        private UiVirtualDeviceGestureSystem system = null!;

        [SetUp]
        public void SetUp()
        {
            base.Setup();

            world = World.Create();
            devices = new AutomationVirtualDevices();

            cameraGo = new GameObject("gesture-test-camera");
            cameraEntity = world.Create(new CameraComponent(cameraGo.AddComponent<Camera>()), new CursorComponent { CursorState = CursorState.Free });
            playerEntity = world.Create();

            approvalGo = new GameObject("approval", typeof(RectTransform));
            approvalGo.SetActive(false);
            approvalGo.AddComponent<ApprovalButton>();

            system = new UiVirtualDeviceGestureSystem(world, playerEntity, devices);
            system.Initialize();
        }

        [TearDown]
        public void DisposeWorld()
        {
            devices.Dispose();
            Object.DestroyImmediate(approvalGo);
            Object.DestroyImmediate(cameraGo);
            world.Dispose();
        }

        private UniTask<UiGestureResult> Send(UiDeviceGestureRequest request) =>
            EcsRequest.SendAsync(world, playerEntity, request, new UiGestureResult { Ok = false, FailureReason = "preempted by a newer gesture" });

        private ref CursorComponent cursor => ref world.Get<CursorComponent>(cameraEntity);

        /// <summary>Installed on the camera entity by the system's Initialize. The cursor system reads it instead of the hardware mouse.</summary>
        private SyntheticCursorOverride cursorOverride => world.Get<SyntheticCursorOverride>(cameraEntity);

        private void AssertPausedForApproval(UniTask<UiGestureResult> gesture)
        {
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            UiGestureResult result = gesture.GetAwaiter().GetResult();
            Assert.That(result.Ok, Is.False);
            Assert.That(result.FailureReason, Does.Contain("approval"));
            Assert.That(world.Has<UiDeviceGestureRequest>(playerEntity), Is.False);
        }

        [Test]
        public void DriveAClickThroughMovePressReleaseFrames()
        {
            var target = new Vector2(100f, 200f);
            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.Click, To = target, Button = MouseButton.Left });

            system.Update(0); // move
            InputSystem.Update();
            Assert.That(devices.Mouse.position.ReadValue(), Is.EqualTo(target));
            Assert.That(devices.Mouse.leftButton.isPressed, Is.False);
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Pending));

            system.Update(0); // press
            InputSystem.Update();
            Assert.That(devices.Mouse.leftButton.isPressed, Is.True);
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Pending));

            system.Update(0); // release + complete
            InputSystem.Update();
            Assert.That(devices.Mouse.leftButton.isPressed, Is.False);
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(gesture.GetAwaiter().GetResult().Ok, Is.True);
            Assert.That(world.Has<UiDeviceGestureRequest>(playerEntity), Is.False);
        }

        [Test]
        public void ReleaseTheButtonAndFailTheClickWhenAnApprovalAppears()
        {
            // Arrange
            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.Click, To = new Vector2(100f, 200f), Button = MouseButton.Left });
            system.Update(0); // move
            system.Update(0); // press
            InputSystem.Update();
            Assert.That(devices.Mouse.leftButton.isPressed, Is.True);

            // Act
            approvalGo.SetActive(true);
            system.Update(0);
            InputSystem.Update();

            // Assert
            AssertPausedForApproval(gesture);
            Assert.That(devices.Mouse.leftButton.isPressed, Is.False);
            Assert.That(devices.Mouse.position.ReadValue(), Is.EqualTo(new Vector2(-1f, -1f)), "the button is released off every element");
        }

        [Test]
        public void ReleaseAButtonHeldBetweenGesturesWhenAnApprovalAppears()
        {
            // Arrange
            var target = new Vector2(100f, 200f);
            UniTask<UiGestureResult> press = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.ButtonDown, To = target, Button = MouseButton.Left });
            system.Update(0);
            InputSystem.Update();
            Assert.That(press.GetAwaiter().GetResult().Ok, Is.True);
            Assert.That(devices.Mouse.leftButton.isPressed, Is.True);

            // Act
            approvalGo.SetActive(true);
            system.Update(0);
            InputSystem.Update();

            // Assert
            Assert.That(devices.Mouse.leftButton.isPressed, Is.False);
            Assert.That(devices.Mouse.position.ReadValue(), Is.EqualTo(new Vector2(-1f, -1f)), "the button is released off every element");
        }

        [UnityTest]
        public IEnumerator ReleaseASceneUiClickOffTheElementWhenAnApprovalAppearsDuringThePress() =>
            UniTask.ToCoroutine(async () =>
            {
                // Arrange
                var eventSystemGo = new GameObject("test-event-system");
                var documentGo = new GameObject("test-document");
                PanelSettings panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
                using var services = new UiAutomationServices(world, playerEntity, eventSystemGo.AddComponent<EventSystem>(), Substitute.For<IScenesCache>());
                var clickSystem = new UiVirtualDeviceGestureSystem(world, playerEntity, services.Devices);
                clickSystem.Initialize();

                var document = documentGo.AddComponent<UIDocument>();
                document.panelSettings = panelSettings;

                var transform = new UITransformComponent();
                transform.InitializeAsChild("Element", new CRDTEntity(600), new CRDTEntity(0));
                VisualElement element = transform.Transform;
                element.style.position = Position.Absolute;
                element.style.width = 100f;
                element.style.height = 100f;
                document.rootVisualElement.Add(element);

                // Picking computes the layout, which the click reads the element's center from.
                element.panel.Pick(Vector2.zero);

                Mouse mouse = services.Devices.Mouse;
                Vector2? releasedAt = null;
                using var button = new InputAction(binding: mouse.leftButton.path);
                button.canceled += _ => releasedAt = mouse.position.ReadValue();
                button.Enable();

                try
                {
                    // Act
                    UniTask<UiActionResult> click = services.ClickSdkWithDevicesAsync(new SdkUiElement(transform, null, null), MouseButton.Left, force: true, timeoutSec: 5f, CancellationToken.None);

                    while (click.Status == UniTaskStatus.Pending)
                    {
                        clickSystem.Update(0);
                        InputSystem.Update();

                        if (mouse.leftButton.isPressed)
                            approvalGo.SetActive(true);

                        await UniTask.Yield();
                    }

                    UiActionResult result = await click;
                    InputSystem.Update();

                    // Assert
                    Assert.That(result.Ok, Is.False);
                    Assert.That(result.FailureReason, Does.Contain("approval"));
                    Assert.That(releasedAt, Is.EqualTo(new Vector2(-1f, -1f)), "the button is released off every element");
                }
                finally
                {
                    Object.DestroyImmediate(documentGo);
                    Object.DestroyImmediate(panelSettings);
                    Object.DestroyImmediate(eventSystemGo);
                }
            });

        [Test]
        public void ReleaseAnAbandonedDragWithoutMovement()
        {
            // Arrange
            var eventSystemGo = new GameObject("test-event-system");
            using var cts = new CancellationTokenSource();
            using var services = new UiAutomationServices(world, playerEntity, eventSystemGo.AddComponent<EventSystem>(), Substitute.For<IScenesCache>());
            var dragSystem = new UiVirtualDeviceGestureSystem(world, playerEntity, services.Devices);
            dragSystem.Initialize();
            Mouse mouse = services.Devices.Mouse;

            try
            {
                UniTask<UiGestureResult> gesture = services.RunGestureAsync(new UiDeviceGestureRequest
                {
                    Kind = UiDeviceGestureKind.Drag, From = new Vector2(10f, 10f), To = new Vector2(90f, 10f), DurationFrames = 4, Button = MouseButton.Left,
                }, timeoutSec: 5f, cts.Token);

                dragSystem.Update(0); // move
                dragSystem.Update(0); // press
                InputSystem.Update();
                Assert.That(mouse.leftButton.isPressed, Is.True);

                // Act
                cts.Cancel();
                InputSystem.Update();

                // Assert
                Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Canceled));
                Assert.That(mouse.leftButton.isPressed, Is.False);
                Assert.That(mouse.delta.ReadValue(), Is.EqualTo(Vector2.zero));
            }
            finally { Object.DestroyImmediate(eventSystemGo); }
        }

        [Test]
        public void KeepTheMouseInPlaceWhenAnApprovalAppearsAndNoButtonIsHeld()
        {
            // Arrange
            var target = new Vector2(100f, 200f);
            Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.ButtonUp, To = target, Button = MouseButton.Left }).Forget();
            system.Update(0);
            InputSystem.Update();

            // Act
            approvalGo.SetActive(true);
            system.Update(0);
            InputSystem.Update();

            // Assert
            Assert.That(devices.Mouse.position.ReadValue(), Is.EqualTo(target));
        }

        [Test]
        public void ReleaseTheKeyAndFailThePressWhenAnApprovalAppears()
        {
            // Arrange
            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.KeyPress, Key = Key.Enter, DurationFrames = 10 });
            system.Update(0);
            InputSystem.Update();
            Assert.That(devices.Keyboard.enterKey.isPressed, Is.True);

            // Act
            approvalGo.SetActive(true);
            system.Update(0);
            InputSystem.Update();

            // Assert
            AssertPausedForApproval(gesture);
            Assert.That(devices.Keyboard.enterKey.isPressed, Is.False);
        }

        [TestCase(UiDeviceGestureKind.Click)]
        [TestCase(UiDeviceGestureKind.Drag)]
        [TestCase(UiDeviceGestureKind.Hover)]
        [TestCase(UiDeviceGestureKind.KeyPress)]
        public void ReportAShownApprovalAsADeliveryBlocker(UiDeviceGestureKind kind)
        {
            approvalGo.SetActive(true);

            Assert.That(devices.TryGetDeliveryBlocker(kind, out string? reason), Is.True);
            Assert.That(reason, Does.Contain("approval"));
        }

        [Test]
        public void PressTheButtonInOneFrameAndKeepItHeld()
        {
            var target = new Vector2(100f, 200f);
            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.ButtonDown, To = target, Button = MouseButton.Left });

            system.Update(0);
            InputSystem.Update();

            Assert.That(devices.Mouse.leftButton.isPressed, Is.True);
            Assert.That(devices.Mouse.position.ReadValue(), Is.EqualTo(target));
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(gesture.GetAwaiter().GetResult().Ok, Is.True);
            Assert.That(world.Has<UiDeviceGestureRequest>(playerEntity), Is.False);

            InputSystem.Update();
            Assert.That(devices.Mouse.leftButton.isPressed, Is.True, "the edge leaves the button held until a release is queued");
        }

        [Test]
        public void ReleaseAHeldButtonInOneFrame()
        {
            var target = new Vector2(100f, 200f);
            Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.ButtonDown, To = target, Button = MouseButton.Left });
            system.Update(0);
            InputSystem.Update();

            UniTask<UiGestureResult> release = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.ButtonUp, To = target, Button = MouseButton.Left });
            system.Update(0);
            InputSystem.Update();

            Assert.That(devices.Mouse.leftButton.isPressed, Is.False);
            Assert.That(release.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(world.Has<UiDeviceGestureRequest>(playerEntity), Is.False);
        }

        [Test]
        public void PublishThePointerPositionForAButtonEdge()
        {
            var target = new Vector2(30f, 40f);
            Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.ButtonDown, To = target, Button = MouseButton.Left });

            system.Update(0);

            Assert.That(cursorOverride.TryGetPointerPosition(out Vector2 published), Is.True);
            Assert.That(published, Is.EqualTo(target));
            Assert.That(cursorOverride.SuppressOsWarp, Is.True);
        }

        [Test]
        public void RejectAButtonEdgeWhileTheCursorIsCaptured()
        {
            cursor.CursorState = CursorState.Locked;

            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.ButtonDown, To = Vector2.zero, Button = MouseButton.Left });

            system.Update(0);
            InputSystem.Update();

            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(gesture.GetAwaiter().GetResult().Ok, Is.False);
            Assert.That(devices.Mouse.leftButton.isPressed, Is.False, "a refused edge queues nothing");
        }

        [Test]
        public void HoldTheButtonWhileInterpolatingADrag()
        {
            var from = new Vector2(10f, 10f);
            var to = new Vector2(110f, 10f);
            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.Drag, From = from, To = to, DurationFrames = 4, Button = MouseButton.Left });

            system.Update(0); // move to start
            system.Update(0); // press
            InputSystem.Update();
            Assert.That(devices.Mouse.leftButton.isPressed, Is.True);
            Assert.That(devices.Mouse.position.ReadValue(), Is.EqualTo(from));

            for (var i = 0; i < 4; i++)
            {
                system.Update(0);
                InputSystem.Update();
                Assert.That(devices.Mouse.leftButton.isPressed, Is.True, "the button stays held through the drag");
            }

            Assert.That(devices.Mouse.position.ReadValue(), Is.EqualTo(to));

            system.Update(0); // release + complete
            InputSystem.Update();
            Assert.That(devices.Mouse.leftButton.isPressed, Is.False);
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void PressAndReleaseAKeyWithAHold()
        {
            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.KeyPress, Key = Key.E, DurationFrames = 2 });

            system.Update(0); // press
            InputSystem.Update();
            Assert.That(devices.Keyboard.eKey.isPressed, Is.True);

            system.Update(0); // hold 1
            system.Update(0); // hold 2
            InputSystem.Update();
            Assert.That(devices.Keyboard.eKey.isPressed, Is.True);
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Pending));

            system.Update(0); // release + complete
            InputSystem.Update();
            Assert.That(devices.Keyboard.eKey.isPressed, Is.False);
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void RejectPointerGesturesWhileTheCursorIsCaptured()
        {
            cursor.CursorState = CursorState.Locked;

            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.Click, To = Vector2.zero, Button = MouseButton.Left });

            system.Update(0);

            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            UiGestureResult result = gesture.GetAwaiter().GetResult();
            Assert.That(result.Ok, Is.False);
            Assert.That(result.FailureReason, Does.Contain("cursor is locked"));
            Assert.That(world.Has<UiDeviceGestureRequest>(playerEntity), Is.False);
        }

        [Test]
        public void AllowKeyGesturesWhileTheCursorIsCaptured()
        {
            cursor.CursorState = CursorState.Locked;

            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.KeyPress, Key = Key.Space });

            system.Update(0);
            InputSystem.Update();

            Assert.That(devices.Keyboard.spaceKey.isPressed, Is.True);
            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [Test]
        public void SuppressOsCursorWarpsWhileAPointerGestureRuns()
        {
            Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.Hover, From = Vector2.one, To = Vector2.one, DurationFrames = 10 });

            system.Update(0);

            Assert.That(cursorOverride.SuppressOsWarp, Is.True);
        }

        [Test]
        public void PublishEveryQueuedPointerPositionToTheCursorSystems()
        {
            var from = new Vector2(10f, 10f);
            var to = new Vector2(50f, 10f);
            Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.Drag, From = from, To = to, DurationFrames = 2, Button = MouseButton.Left });

            system.Update(0); // move to the start
            Assert.That(cursorOverride.TryGetPointerPosition(out Vector2 published), Is.True);
            Assert.That(published, Is.EqualTo(from));

            system.Update(0); // press at the start
            cursorOverride.TryGetPointerPosition(out published);
            Assert.That(published, Is.EqualTo(from));

            system.Update(0); // first drag step
            cursorOverride.TryGetPointerPosition(out published);
            Assert.That(published, Is.EqualTo(Vector2.Lerp(from, to, 0.5f)));
        }

        [Test]
        public void PublishNoPointerPositionForAKeyGesture()
        {
            Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.KeyPress, Key = Key.E, DurationFrames = 1 });

            system.Update(0);

            Assert.That(cursorOverride.TryGetPointerPosition(out _), Is.False);
        }

        [Test]
        public void FailADragThatTurnedIntoACameraPanMidGesture()
        {
            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest
            {
                Kind = UiDeviceGestureKind.Drag, From = new Vector2(10f, 10f), To = new Vector2(90f, 10f), DurationFrames = 4, Button = MouseButton.Left,
            });

            system.Update(0); // move
            system.Update(0); // press
            InputSystem.Update();
            Assert.That(devices.Mouse.leftButton.isPressed, Is.True);

            // Emulates the camera-pan gesture: holding TemporalLock over the world flips the cursor to panning.
            cursor.CursorState = CursorState.Panning;
            system.Update(0);
            InputSystem.Update();

            Assert.That(gesture.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            UiGestureResult result = gesture.GetAwaiter().GetResult();
            Assert.That(result.Ok, Is.False, "a gesture that panned the camera instead of dragging must not report a delivery");
            Assert.That(result.FailureReason, Does.Contain("panned the camera"));
            Assert.That(world.Has<UiDeviceGestureRequest>(playerEntity), Is.False);
            Assert.That(devices.Mouse.leftButton.isPressed, Is.False);
        }

        [Test]
        public void ReleaseTheButtonWithoutMovementWhenTheCursorLocksMidGesture()
        {
            // Arrange
            UniTask<UiGestureResult> gesture = Send(new UiDeviceGestureRequest { Kind = UiDeviceGestureKind.Click, To = new Vector2(100f, 200f), Button = MouseButton.Right });
            system.Update(0); // move
            system.Update(0); // press
            InputSystem.Update();
            Assert.That(devices.Mouse.rightButton.isPressed, Is.True);

            // Act
            cursor.CursorState = CursorState.Locked;
            system.Update(0);
            InputSystem.Update();

            // Assert
            Assert.That(gesture.GetAwaiter().GetResult().FailureReason, Does.Contain("locked mid-gesture"));
            Assert.That(devices.Mouse.rightButton.isPressed, Is.False);
            Assert.That(devices.Mouse.delta.ReadValue(), Is.EqualTo(Vector2.zero));
        }
    }
}
