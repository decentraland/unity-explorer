using Cysharp.Threading.Tasks;
using DCL.Backpack.Gifting.Styling;
using DCL.Browser;
using DCL.Communities;
using DCL.MarketplaceCredits.Purchase;
using DCL.MarketplaceCredits.Purchase.Cart;
using DCL.MarketplaceCredits.Purchase.UI;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.NotificationsBus;
using DCL.NotificationsBus.NotificationTypes;
using DCL.Passport.Modules;
using DCL.UI;
using DCL.Web3.Identities;
using MVC;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.TestTools;

namespace DCL.Shop.Tests
{
    public class ShopItemCardPresenterShould
    {
        private const string COLLECTION = "0x2222222222222222222222222222222222222222";

        private readonly List<string> warnings = new ();

        private MarketplaceShopAPIClient api = null!;
        private UnityAppWebBrowser webBrowser = null!;
        private ShopCart cart = null!;
        private ShopCreatorCache creators = null!;
        private ShopItemCardPresenter presenter = null!;

        [SetUp]
        public void SetUp()
        {
            warnings.Clear();
            NotificationsBusController.Initialize(new NotificationsBusController());
            NotificationsBusController.Instance.SubscribeToNotificationTypeReceived(NotificationType.INTERNAL_SERVER_ERROR, notification => warnings.Add(notification.GetHeader()));

            IDecentralandUrlsSource urlsSource = Substitute.For<IDecentralandUrlsSource>();
            IWeb3IdentityCache identityCache = Substitute.For<IWeb3IdentityCache>();
            api = Substitute.For<MarketplaceShopAPIClient>(null, null);
            webBrowser = Substitute.For<UnityAppWebBrowser>(urlsSource, null);
            cart = new ShopCart(identityCache);
            creators = new ShopCreatorCache(null!);
            var buyHandler = new CreditPurchaseBuyHandler(Substitute.For<IMVCManager>(), api, webBrowser, Substitute.For<IShopOpener>(), () => { }, true);
            presenter = new ShopItemCardPresenter(cart, buyHandler, api, webBrowser, urlsSource, identityCache, Substitute.For<IWearableStylingCatalog>(), new ThumbnailLoader(null), creators);
        }

        [TearDown]
        public void TearDown()
        {
            creators.Dispose();
            NotificationsBusController.Reset();
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ReportTheItemAsUnavailableWhenItHasNoListing(bool isBuying)
        {
            api.GetShopListingForItemAsync(COLLECTION, "1", false, Arg.Any<CancellationToken>()).Returns(UniTask.FromResult<ShopListingDto?>(null));

            await ActAsync(isBuying);

            AssertOnlyWarned(ShopItemCardPresenter.ITEM_UNAVAILABLE_MESSAGE);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ReportALoadFailureWhenTheListingRequestFails(bool isBuying)
        {
            LogAssert.ignoreFailingMessages = true;
            api.GetShopListingForItemAsync(COLLECTION, "1", false, Arg.Any<CancellationToken>()).Returns(UniTask.FromException<ShopListingDto?>(new InvalidOperationException("down")));

            await ActAsync(isBuying);

            AssertOnlyWarned(ShopItemCardPresenter.ITEM_LOAD_FAILED_MESSAGE);
        }

        private UniTask ActAsync(bool isBuying)
        {
            ShopItemCardModel item = ShopItemCardModel.FromCatalogItem(new CatalogItemDto { id = $"{COLLECTION}-1", name = "Item", contractAddress = COLLECTION, category = "wearable", itemId = "1", chainId = 137 });

            return isBuying
                ? presenter.BuyAsync(item, null, CreditPurchaseModalControllerParams.SOURCE_SHOP_GRID, _ => { }, CancellationToken.None)
                : presenter.AddToCartAsync(item, ShopCartSource.Grid, _ => { }, CancellationToken.None);
        }

        private void AssertOnlyWarned(string message)
        {
            CollectionAssert.AreEqual(new[] { message }, warnings);
            Assert.AreEqual(0, cart.TotalUnits);
            webBrowser.DidNotReceive().OpenUrlMainThreadOnly(Arg.Any<string>());
        }
    }
}
