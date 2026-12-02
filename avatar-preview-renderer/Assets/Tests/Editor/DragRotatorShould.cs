using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests
{
    public class DragRotatorShould
    {
        // The rotator's serialized default.
        private const float MAX_PITCH = 30f;
        private const float DEGREES_PER_PANEL_HEIGHT = 180f;
        private const float TOLERANCE = 0.01f;

        private GameObject _subject;
        private DragRotator _rotator;

        [SetUp]
        public void SetUp()
        {
            _subject = new GameObject("subject");
            _rotator = _subject.AddComponent<DragRotator>();
            UnityMessages.Invoke(_rotator, "Awake");
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_subject);
        }

        [Test]
        public void TurnBySetAngles()
        {
            // Act
            _rotator.Rotate(45f, 0f);

            // Assert
            Assert.AreEqual(45f, Angle(), TOLERANCE);
        }

        [Test]
        public void ReturnToTheStartRotationOnAReset()
        {
            // Arrange
            _rotator.SetStartRotation(45f, 0f);
            _rotator.Rotate(30f, 0f);

            // Act
            _rotator.ResetRotation();

            // Assert
            Assert.AreEqual(45f, Angle(), TOLERANCE);
        }

        [Test]
        public void LevelToTheStartTiltWhileAutoRotating()
        {
            // Arrange: auto-rotate due at once, levelling done in one frame, and no turn of its own.
            var serialized = new SerializedObject(_rotator);
            serialized.FindProperty("autoRotateDelay").floatValue = -1f;
            serialized.FindProperty("returnSpeed").floatValue = 1e6f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            _rotator.AutoRotateSpeed = 0f;
            _rotator.SetStartRotation(0f, 20f);

            // Act
            UnityMessages.Invoke(_rotator, "Update");

            // Assert
            Assert.AreEqual(20f, Angle(), TOLERANCE);
        }

        [Test]
        public void ClampTheTiltOfARotate()
        {
            // Act
            _rotator.Rotate(0f, 90f);

            // Assert
            Assert.AreEqual(MAX_PITCH, Angle(), TOLERANCE);
        }

        [Test]
        public void IgnoreLockedAxesOnARotate()
        {
            // Arrange
            _rotator.AllowHorizontal = false;
            _rotator.AllowVertical = false;

            // Act
            _rotator.Rotate(45f, 20f);

            // Assert
            Assert.AreEqual(0f, Angle(), TOLERANCE);
        }

        [Test]
        public void FollowADragAtOnceWithoutCoastingDuringIt()
        {
            // Act: a quarter of the panel height.
            _rotator.OnDrag(new Vector2(0.25f, 0f), 0.016f);
            UnityMessages.Invoke(_rotator, "Update");

            // Assert
            Assert.AreEqual(DEGREES_PER_PANEL_HEIGHT * 0.25f, Angle(), TOLERANCE);
        }

        [Test]
        public void IgnoreADragWhenInputIsDisabled()
        {
            // Arrange
            _rotator.InputEnabled = false;

            // Act
            _rotator.OnDrag(new Vector2(0.25f, 0.1f), 0.016f);
            UnityMessages.Invoke(_rotator, "Update");

            // Assert
            Assert.AreEqual(0f, Angle(), TOLERANCE);
        }

        [Test]
        public void CoastOnOnceTheDragStops()
        {
            // Arrange
            _rotator.OnDrag(new Vector2(0.05f, 0f), 0.016f);
            UnityMessages.Invoke(_rotator, "Update");
            var dragged = Angle();

            // Act
            UnityMessages.Invoke(_rotator, "Update");

            // Assert
            Assert.Greater(Angle(), dragged);
        }

        [Test]
        public void DropTheCoastWhenInputIsDisabled()
        {
            // Arrange
            _rotator.OnDrag(new Vector2(0.05f, 0f), 0.016f);
            UnityMessages.Invoke(_rotator, "Update");
            var dragged = Angle();

            // Act
            _rotator.InputEnabled = false;
            UnityMessages.Invoke(_rotator, "Update");

            // Assert
            Assert.AreEqual(dragged, Angle(), TOLERANCE);
        }

        [Test]
        public void ClampTheTiltToASetRange()
        {
            // Arrange
            _rotator.SetPitchRange(-10f, 40f);

            // Act
            _rotator.Rotate(0f, 90f);
            var above = _rotator.Pitch;
            _rotator.Rotate(0f, -180f);

            // Assert
            Assert.AreEqual(40f, above, TOLERANCE);
            Assert.AreEqual(-10f, _rotator.Pitch, TOLERANCE);
        }

        [Test]
        public void TrackTheTiltWithoutTiltingTheSubject()
        {
            // Arrange
            _rotator.TiltsSubject = false;

            // Act
            _rotator.Rotate(45f, 20f);

            // Assert: the subject only turns, and the tilt is there to read.
            Assert.AreEqual(45f, Angle(), TOLERANCE);
            Assert.AreEqual(20f, _rotator.Pitch, TOLERANCE);
        }

        private float Angle() => Quaternion.Angle(Quaternion.identity, _subject.transform.rotation);
    }
}
