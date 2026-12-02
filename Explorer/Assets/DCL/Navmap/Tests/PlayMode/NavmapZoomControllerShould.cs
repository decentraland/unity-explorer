#if UNITY_EDITOR
using DCL.MapRenderer.MapCameraController;
using NSubstitute;
using NUnit.Framework;
using System.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityTime = UnityEngine.Time;

namespace DCL.Navmap.Tests.PlayMode
{
    public class NavmapZoomControllerShould
    {
        private const string PREFAB_PATH = "Assets/DCL/Navmap/Assets/NavigationPanel.prefab";
        private const float TRANSITION_DURATION = 0.3f;
        private const float LONG_FRAME = 0.5f;
        private const int CLOSEST_ZOOM_LEVEL = 6;

        private NavmapZoomView view = null!;
        private NavmapZoomController controller = null!;
        private IMapCameraController camera = null!;
        private Button zoomIn = null!;
        private EventSystem eventSystem = null!;
        private EventSystem? previousEventSystem;
        private float previousCaptureDeltaTime;
        private float previousMaximumDeltaTime;
        private float previousTimeScale;
        private float cameraZoom;

        [SetUp]
        public void SetUp()
        {
            previousCaptureDeltaTime = UnityTime.captureDeltaTime;
            previousMaximumDeltaTime = UnityTime.maximumDeltaTime;
            previousTimeScale = UnityTime.timeScale;
            UnityTime.maximumDeltaTime = 1f;
            UnityTime.timeScale = 1f;

            previousEventSystem = EventSystem.current;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PREFAB_PATH);
            view = Object.Instantiate(prefab.GetComponentInChildren<NavmapZoomView>(true));
            zoomIn = view.transform.Find("Plus").GetComponent<Button>();
            eventSystem = new GameObject(nameof(EventSystem)).AddComponent<EventSystem>();
            EventSystem.current = eventSystem;

            cameraZoom = 0f;
            camera = Substitute.For<IMapCameraController>();
            camera.Zoom.Returns(_ => cameraZoom);
            camera.When(c => c.SetZoom(Arg.Any<float>(), Arg.Any<int>())).Do(call => cameraZoom = call.ArgAt<float>(0));

            controller = new NavmapZoomController(view, Substitute.For<INavmapBus>());
            controller.Activate(camera);
        }

        [TearDown]
        public void TearDown()
        {
            controller?.Deactivate();
            controller?.Dispose();
            Object.DestroyImmediate(view == null ? null : view.gameObject);
            if (previousEventSystem != null)
                EventSystem.current = previousEventSystem;

            Object.DestroyImmediate(eventSystem == null ? null : eventSystem.gameObject);
            UnityTime.captureDeltaTime = previousCaptureDeltaTime;
            UnityTime.maximumDeltaTime = previousMaximumDeltaTime;
            UnityTime.timeScale = previousTimeScale;
        }

        [UnityTest]
        public IEnumerator ReachTheClosestCameraZoom([Values(LONG_FRAME, 1f / 60f)] float frameDelta)
        {
            UnityTime.captureDeltaTime = frameDelta;
            yield return null;
            Assert.That(UnityTime.deltaTime, Is.EqualTo(frameDelta).Within(0.0001f));

            int framesToFinish = Mathf.CeilToInt(TRANSITION_DURATION / frameDelta) + 2;
            for (var zoomLevel = 1; zoomLevel <= CLOSEST_ZOOM_LEVEL; zoomLevel++)
            {
                Assert.That(zoomIn.interactable, Is.True);
                zoomIn.onClick.Invoke();

                for (var frame = 0; frame < framesToFinish; frame++)
                    yield return null;
            }

            Assert.That(zoomIn.interactable, Is.False);
            Assert.That(cameraZoom, Is.EqualTo(1f));
            camera.Received(1).SetZoom(1f, CLOSEST_ZOOM_LEVEL);
        }

        [UnityTest]
        public IEnumerator StopWritingToTheCameraWhenTheTransitionIsCancelled()
        {
            UnityTime.captureDeltaTime = LONG_FRAME;
            yield return null;
            Assert.That(UnityTime.deltaTime, Is.GreaterThan(TRANSITION_DURATION));

            zoomIn.onClick.Invoke();
            camera.Received(1).SetZoom(0f, 1);
            camera.ClearReceivedCalls();
            controller.Deactivate();
            yield return null;
            yield return null;

            camera.DidNotReceive().SetZoom(Arg.Any<float>(), Arg.Any<int>());
        }
    }
}
#endif
