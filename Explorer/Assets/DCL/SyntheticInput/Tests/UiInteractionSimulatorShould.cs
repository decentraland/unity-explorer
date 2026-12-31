using CRDT;
using Cysharp.Threading.Tasks;
using DCL.SDKComponents.SceneUI.Components;
using DCL.SyntheticInput.UiSimulation;
using DCL.UI.Buttons;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NUnit.Framework;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Button = UnityEngine.UI.Button;
using Image = UnityEngine.UI.Image;

namespace DCL.SyntheticInput.Tests
{
    /// <summary>
    ///     Covers the checks that refuse an action, and what a running one still sends once an approval is shown. The
    ///     event synthesis is verified end-to-end against a running client.
    /// </summary>
    public class UiInteractionSimulatorShould
    {
        private GameObject eventSystemGo = null!;
        private GameObject canvasGo = null!;
        private GameObject documentGo = null!;
        private PanelSettings panelSettings = null!;
        private VisualElement panelRoot = null!;
        private UiInteractionSimulator simulator = null!;

        [SetUp]
        public void SetUp()
        {
            eventSystemGo = new GameObject("test-event-system");
            var eventSystem = eventSystemGo.AddComponent<EventSystem>();

            canvasGo = new GameObject("TestCanvasRoot", typeof(RectTransform));
            canvasGo.AddComponent<Canvas>();

            documentGo = new GameObject("test-document");
            var document = documentGo.AddComponent<UIDocument>();
            panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            document.panelSettings = panelSettings;
            panelRoot = document.rootVisualElement;

            simulator = new UiInteractionSimulator(eventSystem, new SdkUiResolver(Substitute.For<ECS.SceneLifeCycle.IScenesCache>()));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(documentGo);
            Object.DestroyImmediate(panelSettings);
            Object.DestroyImmediate(canvasGo);
            Object.DestroyImmediate(eventSystemGo);
        }

        private GameObject AddElement(string name)
        {
            var element = new GameObject(name, typeof(RectTransform));
            element.transform.SetParent(canvasGo.transform);
            element.AddComponent<Image>();
            return element;
        }

        private GameObject ShowApproval()
        {
            GameObject approval = AddElement("Approve");
            approval.AddComponent<ApprovalButton>();
            return approval;
        }

        /// <summary>An element of the test panel that covers every point of it, so any drag starts and ends on it.</summary>
        private SdkUiElement AddSceneElement(List<string> received)
        {
            const float SIZE = 20000f;

            var transform = new UITransformComponent();
            transform.InitializeAsChild("Element", new CRDTEntity(600), new CRDTEntity(0));

            VisualElement element = transform.Transform;
            element.style.position = Position.Absolute;
            element.style.left = -SIZE / 2f;
            element.style.top = -SIZE / 2f;
            element.style.width = SIZE;
            element.style.height = SIZE;

            element.RegisterCallback<PointerEnterEvent>(_ => received.Add("enter"));
            element.RegisterCallback<PointerDownEvent>(_ => received.Add("down"));
            element.RegisterCallback<PointerUpEvent>(_ => received.Add("up"));
            element.RegisterCallback<PointerLeaveEvent>(_ => received.Add("leave"));

            panelRoot.Add(element);
            return new SdkUiElement(transform, null, null);
        }

        private static void AssertPausedForApproval(UiActionResult result)
        {
            Assert.That(result.Ok, Is.False);
            Assert.That(result.FailureReason, Does.Contain("approval"));
        }

        [Test]
        public void RefuseToClickADisabledSelectable()
        {
            GameObject element = AddElement("DisabledButton");
            Button button = element.AddComponent<Button>();
            button.interactable = false;

            UiActionResult result = simulator.ClickUgui(element, PointerEventData.InputButton.Left, force: false);

            Assert.That(result.Ok, Is.False, "a disabled button ignores the events, so reporting a delivered click would be a lie");
            Assert.That(result.FailureReason, Does.Contain("not interactable"));
        }

        [Test]
        public void RefuseToClickThroughAnAncestorCanvasGroupThatDisablesTheSubtree()
        {
            GameObject element = AddElement("GroupedButton");
            element.AddComponent<Button>();

            CanvasGroup group = canvasGo.AddComponent<CanvasGroup>();
            group.interactable = false;

            UiActionResult result = simulator.ClickUgui(element, PointerEventData.InputButton.Left, force: false);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.FailureReason, Does.Contain("CanvasGroup"));
        }

        [Test]
        public void RefuseToWriteIntoANonInteractableInputField()
        {
            GameObject element = AddElement("DisabledInput");
            TMP_InputField field = element.AddComponent<TMP_InputField>();
            field.interactable = false;

            UiActionResult result = simulator.SetTextUgui(element, "should not land", submit: false);

            Assert.That(result.Ok, Is.False, "assigning .text bypasses uGUI's own guard, so the guard has to be applied here");
            Assert.That(result.FailureReason, Does.Contain("not interactable"));
            Assert.That(field.text, Is.Empty, "the write must not have happened");
        }

        [Test]
        public void RefuseToClickADetachedSdkElement()
        {
            var transform = new UITransformComponent();
            transform.InitializeAsChild("Detached", new CRDTEntity(600), new CRDTEntity(0));

            UniTask<UiActionResult> click = simulator.ClickSdkAsync(new SdkUiElement(transform, null, null), force: false, CancellationToken.None);

            // Completing synchronously is the assertion: nothing was sent to an element no panel shows.
            Assert.That(click.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            UiActionResult result = click.GetAwaiter().GetResult();
            Assert.That(result.Ok, Is.False);
            Assert.That(result.FailureReason, Does.Contain("not attached"));
            Assert.That(result.SdkDelivery, Is.Null, "no verdict is claimed for events that were never sent");
        }

        [Test]
        public void PauseClientUiGesturesWhileAnApprovalIsShown()
        {
            // Arrange
            GameObject target = AddElement("Target");
            target.AddComponent<Button>();
            GameObject input = AddElement("Input");
            TMP_InputField field = input.AddComponent<TMP_InputField>();
            var entered = new List<GameObject>();
            ShowApproval();

            // Assert
            AssertPausedForApproval(simulator.ClickUgui(target, PointerEventData.InputButton.Left, force: true));
            AssertPausedForApproval(simulator.ScrollUgui(target, Vector2.down, force: true));
            AssertPausedForApproval(simulator.HoverUguiEnter(target, force: true, entered));
            AssertPausedForApproval(simulator.SetTextUgui(input, "text", submit: false));
            Assert.That(entered, Is.Empty);
            Assert.That(field.text, Is.Empty);
        }

        [Test]
        public void PauseSceneUiGesturesWhileAnApprovalIsShown()
        {
            // Arrange
            var transform = new UITransformComponent();
            transform.InitializeAsChild("Element", new CRDTEntity(600), new CRDTEntity(0));
            var element = new SdkUiElement(transform, null, null);
            ShowApproval();

            // Assert
            AssertPausedForApproval(simulator.ClickSdkAsync(element, force: true, CancellationToken.None).GetAwaiter().GetResult());
            AssertPausedForApproval(simulator.HoverSdkEnterAsync(element, force: true, CancellationToken.None).GetAwaiter().GetResult().Result);
            AssertPausedForApproval(simulator.DragSdkAsync(Substitute.For<IPanel>(), Vector2.zero, Vector2.one, 1, CancellationToken.None).GetAwaiter().GetResult());
            AssertPausedForApproval(simulator.SetTextSdk(element, "text", submit: false));
            AssertPausedForApproval(simulator.SelectDropdownSdk(element, 0));
            AssertPausedForApproval(simulator.ScrollSdk(element, Vector2.down));
        }

        [UnityTest]
        public IEnumerator SendNothingWhenAnApprovalAppearsWhileAnEarlierEventSettles() =>
            UniTask.ToCoroutine(async () =>
            {
                var received = new List<string>();
                SdkUiElement element = AddSceneElement(received);

                await AssertPausedDuringTheWaitAsync(() => simulator.ClickSdkAsync(element, force: true, CancellationToken.None));
                await AssertPausedDuringTheWaitAsync(async () => (await simulator.HoverSdkEnterAsync(element, force: true, CancellationToken.None)).Result);
                await AssertPausedDuringTheWaitAsync(() => simulator.DragSdkAsync(panelRoot.panel, new Vector2(10f, 10f), new Vector2(50f, 50f), steps: 1, CancellationToken.None));

                return;

                async UniTask AssertPausedDuringTheWaitAsync(System.Func<UniTask<UiActionResult>> startGesture)
                {
                    simulator.NoteUnsettledLeave(element.Transform);
                    UniTask<UiActionResult> gesture = startGesture();
                    GameObject approval = ShowApproval();

                    AssertPausedForApproval(await gesture);
                    Assert.That(received, Is.Empty);
                    Object.DestroyImmediate(approval);
                }
            });

        [UnityTest]
        public IEnumerator FinishASceneUiClickThatShowsAnApproval() =>
            UniTask.ToCoroutine(async () =>
            {
                // Arrange
                var received = new List<string>();
                SdkUiElement element = AddSceneElement(received);
                element.Transform.Transform.RegisterCallback<PointerDownEvent>(_ => ShowApproval());

                // Act
                await simulator.ClickSdkAsync(element, force: true, CancellationToken.None);

                // Assert
                Assert.That(received, Does.Contain("down"));
                Assert.That(received, Does.Contain("up"));
                Assert.That(received[^1], Is.EqualTo("leave"));
            });

        [UnityTest]
        public IEnumerator FinishASceneUiDragThatShowsAnApproval() =>
            UniTask.ToCoroutine(async () =>
            {
                // Arrange
                var received = new List<string>();
                SdkUiElement element = AddSceneElement(received);
                element.Transform.Transform.RegisterCallback<PointerDownEvent>(_ => ShowApproval());

                // Act
                UiActionResult result = await simulator.DragSdkAsync(panelRoot.panel, new Vector2(10f, 10f), new Vector2(50f, 50f), steps: 3, CancellationToken.None);

                // Assert
                Assert.That(result.Ok, Is.True, result.FailureReason);
                Assert.That(received, Does.Contain("up"));
                Assert.That(received[^1], Is.EqualTo("leave"));
            });

        [Test]
        public void ActAgainOnceTheApprovalIsClosed()
        {
            // Arrange
            GameObject target = AddElement("Target");
            Button button = target.AddComponent<Button>();
            var clicks = 0;
            button.onClick.AddListener(() => clicks++);
            GameObject approval = ShowApproval();

            // Act
            approval.SetActive(false);
            UiActionResult result = simulator.ClickUgui(target, PointerEventData.InputButton.Left, force: true);

            // Assert
            Assert.That(result.Ok, Is.True);
            Assert.That(clicks, Is.EqualTo(1));
        }

        [Test]
        public void StateTheScreenOnEveryResultEvenWithoutARect()
        {
            JObject json = UiActionResult.Success(default(Rect)).ToJson("Free");

            Assert.That(json["screen"], Is.Not.Null);
            Assert.That(json["screen"]!["width"]!.Value<int>(), Is.EqualTo(Screen.width));
            Assert.That(json["screenRect"], Is.Null, "no rect was resolved, so none is claimed");
        }

        [Test]
        public void StateTheRectAndItsCenterWhenAnElementWasResolved()
        {
            JObject json = UiActionResult.Success(new Rect(10f, 20f, 30f, 40f)).ToJson("Free");

            Assert.That(json["screenRect"], Is.Not.Null);
            Assert.That(json["center"], Is.Not.Null);
            Assert.That(json["screen"], Is.Not.Null);
        }
    }
}
