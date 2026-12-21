using DCL.CharacterCamera.Components;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using Utility.Json;

namespace DCL.Analytics.Systems.Tests
{
    [TestFixture]
    public class PlayerInputActivityShould : InputTestFixture
    {
        private PlayerInputActivity activity = null!;
        private Keyboard keyboard = null!;
        private Mouse mouse = null!;
        private Gamepad gamepad = null!;

        [SetUp]
        public override void Setup()
        {
            base.Setup();

            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            gamepad = InputSystem.AddDevice<Gamepad>();
            activity = new PlayerInputActivity();
        }

        [Test]
        public void ReportNoInputBeforeTheFirstOne()
        {
            activity.SampleDevices(now: 1f);
            activity.SampleCamera(new CameraInput(), now: 1f);

            JObject report = Report(now: 15f);

            Assert.IsFalse(report.ContainsKey("seconds_since_last_input"));
            AssertUsed(report);
        }

        [Test]
        public void ReportAHeldKeyAsKeyboardInput()
        {
            Press(keyboard.wKey);
            activity.SampleDevices(now: 1f);
            activity.SampleDevices(now: 14f);

            JObject report = Report(now: 15f);

            Assert.AreEqual(1f, report.Value<float>("seconds_since_last_input"), 0.001f);
            AssertUsed(report, "input_keyboard");
        }

        [Test]
        public void ReportMouseMovementAndClicksAsMouseInput()
        {
            Set(mouse.delta, new Vector2(3f, 0f));
            activity.SampleDevices(now: 1f);
            AssertUsed(Report(now: 15f), "input_mouse");

            Press(mouse.leftButton);
            activity.SampleDevices(now: 16f);
            AssertUsed(Report(now: 30f), "input_mouse");
        }

        [Test]
        public void ReportTheStickAsGamepadInputOnlyOutsideItsDeadZone()
        {
            Set(gamepad.leftStick, new Vector2(0.05f, 0f));
            activity.SampleDevices(now: 1f);
            AssertUsed(Report(now: 15f));

            Set(gamepad.leftStick, new Vector2(0f, 1f));
            activity.SampleDevices(now: 16f);
            AssertUsed(Report(now: 30f), "input_gamepad");
        }

        [Test]
        public void ReportCameraMovement()
        {
            activity.SampleCamera(new CameraInput { Delta = new Vector2(0f, 2f) }, now: 10f);

            JObject report = Report(now: 15f);

            Assert.AreEqual(5f, report.Value<float>("seconds_since_last_input"), 0.001f);
            AssertUsed(report, "input_camera");
        }

        [Test]
        public void KeepCountingFromTheLastInputWhileThePlayerIsIdle()
        {
            Press(keyboard.wKey);
            activity.SampleDevices(now: 10f);
            Release(keyboard.wKey);
            Report(now: 15f);

            activity.SampleDevices(now: 20f);
            JObject report = Report(now: 30f);

            Assert.AreEqual(20f, report.Value<float>("seconds_since_last_input"), 0.001f);
            AssertUsed(report);
        }

        private JObject Report(float now)
        {
            var jsonObjectBuilder = new JsonObjectBuilder();
            activity.Report(jsonObjectBuilder, now);
            return jsonObjectBuilder.Build();
        }

        private static void AssertUsed(JObject report, string? expected = null)
        {
            foreach (string field in new[] { "input_keyboard", "input_mouse", "input_gamepad", "input_camera" })
                Assert.AreEqual(field == expected, report.Value<bool>(field), field);
        }
    }
}
