using DCL.MarketplaceCredits.Purchase;
using NUnit.Framework;

namespace DCL.Shop.Tests
{
    public class ShopQueryMapperShould
    {
        [Test]
        public void UseTheUnifiedFeedWithThePriceRangeWhenOnSale()
        {
            // Arrange
            var filters = new ShopGridFilters(ShopCategoryTree.WEARABLE) { SubCategoryKey = "Head", MinPriceCredits = 5, MaxPriceCredits = 50, Smart = true, Deals = true, Sort = ShopSortOption.Cheapest };
            filters.ToggleRarity("mythic");
            filters.ToggleRarity("common");

            // Act
            ShopCatalogQuery query = ShopQueryMapper.ToQuery(filters, 96);

            // Assert
            Assert.IsTrue(filters.UsesUnifiedFeed);
            Assert.AreEqual(ShopQueryMapper.PAGE_SIZE, query.First);
            Assert.AreEqual(96, query.Skip);
            Assert.AreEqual(ShopItemCategory.Wearable, query.Category);
            Assert.AreEqual(6, query.WearableCategories!.Count);
            CollectionAssert.AreEqual(new[] { "common", "mythic" }, query.Rarities, "rarities keep the canonical order");
            Assert.AreEqual(5, query.MinPriceCredits);
            Assert.AreEqual(50, query.MaxPriceCredits);
            Assert.IsTrue(query.SmartOnly);
            Assert.IsTrue(query.DealsOnly);
            Assert.IsNull(query.IsOnSale);
            Assert.AreEqual(ShopSort.Cheapest, query.Sort);
        }

        [Test]
        public void UseTheCatalogFeedWithoutPricesForAllAndNotForSale()
        {
            // Arrange
            var all = new ShopGridFilters(ShopCategoryTree.EMOTE) { ExplicitStatus = ShopStatusFilter.All, MinPriceCredits = 5, Deals = true, SubCategoryKey = "Dance" };
            var notForSale = new ShopGridFilters { ExplicitStatus = ShopStatusFilter.NotForSale };

            // Act
            ShopCatalogQuery allQuery = ShopQueryMapper.ToQuery(all, 0);
            ShopCatalogQuery notForSaleQuery = ShopQueryMapper.ToQuery(notForSale, 0);

            // Assert
            Assert.IsFalse(all.UsesUnifiedFeed);
            Assert.IsNull(allQuery.MinPriceCredits);
            Assert.IsFalse(allQuery.DealsOnly, "only the on-sale feed takes the deals flag");
            Assert.IsNull(allQuery.IsOnSale);
            Assert.AreEqual(ShopItemCategory.Emote, allQuery.Category);
            CollectionAssert.AreEqual(new[] { "dance" }, allQuery.WearableCategories);
            Assert.AreEqual(false, notForSaleQuery.IsOnSale);
        }

        [Test]
        public void DefaultTheStatusToAllWhileSearchingUnlessPicked()
        {
            // Arrange
            var filters = new ShopGridFilters { SearchText = " hat " };

            // Act
            ShopStatusFilter whileSearching = filters.EffectiveStatus;
            filters.ExplicitStatus = ShopStatusFilter.OnSale;
            ShopStatusFilter picked = filters.EffectiveStatus;
            filters.SearchText = string.Empty;
            filters.ExplicitStatus = null;
            ShopStatusFilter idle = filters.EffectiveStatus;
            ShopCatalogQuery query = ShopQueryMapper.ToQuery(new ShopGridFilters { SearchText = " hat " }, 0);

            // Assert
            Assert.AreEqual(ShopStatusFilter.All, whileSearching);
            Assert.AreEqual(ShopStatusFilter.OnSale, picked);
            Assert.AreEqual(ShopStatusFilter.OnSale, idle);
            Assert.AreEqual("hat", query.Search);
        }

        [Test]
        public void NarrowTheUnifiedFeedToTheItemSetOfTheSection()
        {
            // Arrange
            string[] collections = { "0xc0ffee" };
            string[] items = { "0xbeef-1" };
            var filters = new ShopGridFilters(ShopCategoryTree.ALL, collections, items) { SearchText = "hat" };

            // Act
            ShopCatalogQuery query = ShopQueryMapper.ToQuery(filters, 0);
            ShopCatalogQuery unrestricted = ShopQueryMapper.ToQuery(new ShopGridFilters(ShopCategoryTree.WEARABLE), 0);

            // Assert
            Assert.IsTrue(filters.UsesUnifiedFeed);
            Assert.AreEqual(ShopItemCategory.Any, query.Category);
            Assert.AreSame(collections, query.ContractAddresses);
            Assert.AreSame(items, query.ItemIds);
            Assert.AreEqual("hat", query.Search);
            Assert.IsNull(unrestricted.ContractAddresses);
            Assert.IsNull(unrestricted.ItemIds);
        }

        [TestCase(ShopSortOption.Newest, "newest")]
        [TestCase(ShopSortOption.Cheapest, "price-asc")]
        [TestCase(ShopSortOption.MostExpensive, "price-desc")]
        [TestCase(ShopSortOption.Name, "name")]
        public void ReportTheWebSortKeysToAnalytics(ShopSortOption sort, string expected) =>
            Assert.AreEqual(expected, ShopQueryMapper.ToAnalyticsSort(sort));
    }
}
