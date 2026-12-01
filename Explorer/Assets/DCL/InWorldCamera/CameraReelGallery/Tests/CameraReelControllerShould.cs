using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace DCL.InWorldCamera.CameraReelGallery.Tests
{
    [TestFixture]
    public class CameraReelControllerShould
    {
        private const string PREFAB_PATH = "Assets/DCL/InWorldCamera/CameraReelGallery/Assets/CameraReel.prefab";

        [TestCase(500)]
        [TestCase(1000)]
        public void ShowTheServerLimitInTheStorageFullToast(int maxScreenshots)
        {
            // Act
            string text = CameraReelController.StorageFullToastText(maxScreenshots);

            // Assert
            StringAssert.Contains($"{maxScreenshots}/{maxScreenshots}", text);
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void OmitTheLimitFromTheStorageFullToastWhenNoneIsKnown(int maxScreenshots)
        {
            // Act
            string text = CameraReelController.StorageFullToastText(maxScreenshots);

            // Assert
            StringAssert.DoesNotMatch(@"\d+/\d+", text);
            StringAssert.StartsWith("Your Gallery is full.", text);
        }

        [Test]
        public void ReferenceTheStorageFullToastTextInThePrefab()
        {
            // Arrange
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PREFAB_PATH);
            Assert.IsNotNull(prefab, $"Could not load the camera reel prefab from {PREFAB_PATH}");

            // Act
            CameraReelView view = prefab.GetComponentInChildren<CameraReelView>(true);
            TMP_Text? toastText = view.storageFullToastText;

            // Assert
            if (toastText == null)
            {
                Assert.Fail("The storage full toast text is not referenced by the view");
                return;
            }

            Assert.IsTrue(toastText.transform.IsChildOf(view.storageFullToast.transform));
        }
    }
}
