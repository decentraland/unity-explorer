using DCL.ExplorePanel;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DCL.Shop.Tests
{
    public class ShopViewShould
    {
        private const string PREFAB_PATH = "Assets/DCL/Shop/Prefabs/Shop.prefab";

        private GameObject instance = null!;
        private ShopView view = null!;

        [SetUp]
        public void SetUp()
        {
            instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PREFAB_PATH));
            view = instance.GetComponent<ShopView>();
        }

        [TearDown]
        public void TearDown() =>
            Object.DestroyImmediate(instance);

        [Test]
        public void GiveTheCloseSlotBackFromTheHeaderControlsInTheCompactLayout()
        {
            float authoredX = view.HeaderControls.anchoredPosition.x;

            view.SetCompactLayout(true);

            Assert.AreEqual(authoredX - ExploreSectionModalView.CLOSE_BUTTON_SLOT_WIDTH, view.HeaderControls.anchoredPosition.x, 0.01f);
        }

        [Test]
        public void ShiftTheHeaderControlsOnceHoweverOftenTheCompactLayoutIsSet()
        {
            float authoredX = view.HeaderControls.anchoredPosition.x;

            view.SetCompactLayout(true);
            view.SetCompactLayout(true);

            Assert.AreEqual(authoredX - ExploreSectionModalView.CLOSE_BUTTON_SLOT_WIDTH, view.HeaderControls.anchoredPosition.x, 0.01f);
        }

        [Test]
        public void RestoreTheAuthoredHeaderWhenNoLongerCompact()
        {
            Vector2 authoredPosition = view.HeaderControls.anchoredPosition;

            view.SetCompactLayout(true);
            view.SetCompactLayout(false);

            Assert.AreEqual(authoredPosition.x, view.HeaderControls.anchoredPosition.x, 0.01f);
            Assert.AreEqual(authoredPosition.y, view.HeaderControls.anchoredPosition.y, 0.01f);
        }
    }
}
