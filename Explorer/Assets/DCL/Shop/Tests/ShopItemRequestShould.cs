using Cysharp.Threading.Tasks;
using DCL.MarketplaceCredits.Purchase;
using DCL.MarketplaceCredits.Purchase.Cart;
using DCL.NotificationsBus;
using DCL.NotificationsBus.NotificationTypes;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine.TestTools;

namespace DCL.Shop.Tests
{
    public class ShopItemRequestShould
    {
        private const string COLLECTION = "0x2222222222222222222222222222222222222abc";
        private const string ITEM_A = COLLECTION + "-1";
        private const string ITEM_B = COLLECTION + "-2";

        private readonly List<string> warnings = new ();
        private readonly Dictionary<string, UniTaskCompletionSource<CatalogItemDto[]>> fetches = new ();

        private MarketplaceShopAPIClient api = null!;
        private IShopItemHost host = null!;
        private ShopItemRequest request = null!;

        [SetUp]
        public void SetUp()
        {
            warnings.Clear();
            fetches.Clear();
            NotificationsBusController.Initialize(new NotificationsBusController());
            NotificationsBusController.Instance.SubscribeToNotificationTypeReceived(NotificationType.INTERNAL_SERVER_ERROR, notification => warnings.Add(notification.GetHeader()));

            api = Substitute.For<MarketplaceShopAPIClient>(null, null);

            api.GetCatalogItemsByIdsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
               .Returns(call =>
                {
                    var fetch = new UniTaskCompletionSource<CatalogItemDto[]>();
                    fetches[call.Arg<IReadOnlyList<string>>()[0]] = fetch;
                    return fetch.Task;
                });

            host = Substitute.For<IShopItemHost>();
            host.CurrentSection.Returns(ShopSection.Names);
            host.OpenedItem.Returns((ShopItemCardModel?)null);
            host.When(h => h.ShowSection(Arg.Any<ShopSection>())).Do(call => host.CurrentSection.Returns(call.Arg<ShopSection>()));

            request = new ShopItemRequest(host, new ShopCatalogService(api));
        }

        [TearDown]
        public void TearDown()
        {
            request.Dispose();
            NotificationsBusController.Reset();
        }

        [Test]
        public void KeepAnItemRequestedBeforeActivationUntilActivate()
        {
            request.Request(ITEM_A);
            Assert.IsEmpty(fetches);

            request.Activate();
            Complete(ITEM_A);

            AssertOpenedOnly(ITEM_A);
        }

        [Test]
        public void ShowADeferredItemOnlyOnce()
        {
            request.Request(ITEM_A);
            request.Activate();
            Complete(ITEM_A);
            request.Deactivate();
            fetches.Clear();

            request.Activate();

            Assert.IsEmpty(fetches);
        }

        [Test]
        public void ShowTheOverviewAndOpenTheItemWhileActive()
        {
            request.Activate();

            request.Request(ITEM_A);
            Complete(ITEM_A);

            host.Received(1).ShowSection(ShopSection.All);
            AssertOpenedOnly(ITEM_A);
            Assert.IsEmpty(warnings);
        }

        [Test]
        public void NotFetchAnItemThatIsAlreadyOpen()
        {
            request.Activate();
            host.OpenedItem.Returns(Item(ITEM_A));

            request.Request(ITEM_A.ToUpperInvariant());

            Assert.IsEmpty(fetches);
            host.DidNotReceive().ShowSection(Arg.Any<ShopSection>());
        }

        [Test]
        public void DropTheResultWhenTheUserLeftTheAllSectionDuringTheFetch()
        {
            request.Activate();
            request.Request(ITEM_A);

            host.CurrentSection.Returns(ShopSection.Wearables);
            Complete(ITEM_A);

            AssertNothingHappened();
        }

        [Test]
        public void DropTheResultWhenTheUserOpenedAnotherItemDuringTheFetch()
        {
            request.Activate();
            request.Request(ITEM_A);

            host.OpenedItem.Returns(Item(ITEM_B));
            Complete(ITEM_A);

            AssertNothingHappened();
        }

        [Test]
        public void DropTheResultWhenTheShopWasDeactivatedDuringTheFetch()
        {
            request.Activate();
            request.Request(ITEM_A);

            request.Deactivate();
            Complete(ITEM_A);

            AssertNothingHappened();
        }

        [Test]
        public void ReplaceTheItemThatWasOpenWhenRequested()
        {
            request.Activate();
            host.OpenedItem.Returns(Item(ITEM_B));

            request.Request(ITEM_A);
            Complete(ITEM_A);

            AssertOpenedOnly(ITEM_A);
        }

        [Test]
        public void OpenOnlyTheLastOfTwoRequests()
        {
            request.Activate();
            request.Request(ITEM_A);
            request.Request(ITEM_B);

            Complete(ITEM_B);
            Complete(ITEM_A);

            AssertOpenedOnly(ITEM_B);
        }

        [Test]
        public void DropAPendingFetchWhenTheOpenItemIsRequestedAgain()
        {
            request.Activate();
            host.OpenedItem.Returns(Item(ITEM_B));
            request.Request(ITEM_A);

            request.Request(ITEM_B);
            Complete(ITEM_A);

            AssertNothingHappened();
        }

        [Test]
        public void NotifyLoadFailedWhenTheCatalogRequestFails()
        {
            LogAssert.ignoreFailingMessages = true;
            request.Activate();
            request.Request(ITEM_A);

            fetches[ITEM_A].TrySetException(new InvalidOperationException("down"));

            CollectionAssert.AreEqual(new[] { ShopItemCardPresenter.ITEM_LOAD_FAILED_MESSAGE }, warnings);
            AssertNothingOpened();
        }

        [Test]
        public void NotifyUnavailableWhenTheCatalogHasNoSuchItem()
        {
            request.Activate();
            request.Request(ITEM_A);

            fetches[ITEM_A].TrySetResult(Array.Empty<CatalogItemDto>());

            CollectionAssert.AreEqual(new[] { ShopItemCardPresenter.ITEM_UNAVAILABLE_MESSAGE }, warnings);
            AssertNothingOpened();
        }

        private void Complete(string key) =>
            fetches[key].TrySetResult(new[] { Dto(key) });

        private void AssertOpenedOnly(string key)
        {
            host.Received(1).OpenItem(Arg.Any<ShopItemCardModel>(), Arg.Any<ShopCartSource>());
            host.Received(1).OpenItem(Arg.Is<ShopItemCardModel>(item => ShopFavorites.KeyOf(item) == key), ShopCartSource.Grid);
        }

        private void AssertNothingHappened()
        {
            AssertNothingOpened();
            Assert.IsEmpty(warnings);
        }

        private void AssertNothingOpened() =>
            host.DidNotReceive().OpenItem(Arg.Any<ShopItemCardModel>(), Arg.Any<ShopCartSource>());

        private static ShopItemCardModel Item(string key) =>
            ShopItemCardModel.FromCatalogItem(Dto(key));

        private static CatalogItemDto Dto(string key) =>
            new () { id = key, name = "Item", contractAddress = COLLECTION, category = "wearable", itemId = key.Substring(COLLECTION.Length + 1), chainId = 137 };
    }
}
