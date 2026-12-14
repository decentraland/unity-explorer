using NUnit.Framework;

namespace DCL.Shop.Tests
{
    public class ShopPendingSectionShould
    {
        private const string ITEM_ID = "0x2222222222222222222222222222222222222222-3";

        private ShopPendingSection pendingSection = null!;

        [SetUp]
        public void SetUp()
        {
            pendingSection = new ShopPendingSection(new[] { ShopSection.Lands });
        }

        [Test]
        public void TakeTheOverviewWhenNothingWasRequested()
        {
            // Act
            ShopSection taken = pendingSection.Take();

            // Assert
            Assert.AreEqual(ShopSection.All, taken);
        }

        [Test]
        public void TakeTheRequestedSectionOnceThenTheOverview()
        {
            // Arrange
            pendingSection.Request(ShopSection.Names);

            // Act
            ShopSection first = pendingSection.Take();
            ShopSection second = pendingSection.Take();

            // Assert
            Assert.AreEqual(ShopSection.Names, first);
            Assert.AreEqual(ShopSection.All, second);
        }

        [Test]
        public void IgnoreAnUnreleasedSection()
        {
            // Arrange
            pendingSection.Request(ShopSection.Names);

            // Act
            pendingSection.Request(ShopSection.Lands);

            // Assert
            Assert.AreEqual(ShopSection.Names, pendingSection.Take());
        }

        [Test]
        public void TakeNoItemWhenNoneWasRequested()
        {
            Assert.IsNull(pendingSection.TakeItem());
        }

        [Test]
        public void TakeTheRequestedItemOnce()
        {
            pendingSection.RequestItem(ITEM_ID);

            string? first = pendingSection.TakeItem();
            string? second = pendingSection.TakeItem();

            Assert.AreEqual(ITEM_ID, first);
            Assert.IsNull(second);
        }

        [Test]
        public void TakeTheLastOfSeveralRequests()
        {
            // Arrange
            pendingSection.Request(ShopSection.Names);

            // Act
            pendingSection.Request(ShopSection.Emotes);

            // Assert
            Assert.AreEqual(ShopSection.Emotes, pendingSection.Take());
        }
    }
}
