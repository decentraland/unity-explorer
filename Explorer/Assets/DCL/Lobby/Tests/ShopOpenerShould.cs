using DCL.Browser;
using DCL.ExplorePanel;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Shop;
using DCL.UI;
using MVC;
using NSubstitute;
using NUnit.Framework;
using System.Threading;

namespace DCL.Lobby.Tests
{
    public class ShopOpenerShould
    {
        private const string ITEM_URN = "urn:decentraland:matic:collections-v2:0x2222222222222222222222222222222222222ABC:3";
        private const string ITEM_ID = "0x2222222222222222222222222222222222222abc-3";
        private const string BASE_WEARABLE_URN = "urn:decentraland:off-chain:base-avatars:brown_pants";
        private const string FALLBACK_URL = "https://market.decentraland.org/contracts/0x2222222222222222222222222222222222222abc/items/3";

        private IMVCManager mvcManager = null!;
        private UnityAppWebBrowser webBrowser = null!;

        [SetUp]
        public void SetUp()
        {
            mvcManager = Substitute.For<IMVCManager>();
            webBrowser = Substitute.For<UnityAppWebBrowser>(Substitute.For<IDecentralandUrlsSource>(), null);
        }

        [Test]
        public void ShowNothingWhenTheInGameShopIsDisabled()
        {
            ShopOpener opener = CreateOpener(isInGameShopEnabled: false);

            Assert.IsFalse(opener.TryOpenShop());
            Assert.IsFalse(opener.TryOpenItem(ITEM_URN));

            Assert.IsEmpty(mvcManager.ReceivedCalls());
        }

        [Test]
        public void OpenTheShopSectionOfTheExplorePanel()
        {
            ShopOpener opener = CreateOpener(isInGameShopEnabled: true);

            Assert.IsTrue(opener.TryOpenShop());

            _ = mvcManager.Received(1).ShowAsync(
                Arg.Is<ShowCommand<ExplorePanelView, ExplorePanelParameter>>(command => command.InputData.Section == ExploreSections.Shop && command.InputData.ShopSection == null && command.InputData.ShopItemId == null),
                Arg.Any<CancellationToken>());
        }

        [Test]
        public void OpenTheNamesSectionOfTheShop()
        {
            ShopOpener opener = CreateOpener(isInGameShopEnabled: true);

            opener.OpenNames();

            _ = mvcManager.Received(1).ShowAsync(
                Arg.Is<ShowCommand<ExplorePanelView, ExplorePanelParameter>>(command => command.InputData.Section == ExploreSections.Shop && command.InputData.ShopSection == ShopSection.Names),
                Arg.Any<CancellationToken>());

            Assert.IsEmpty(webBrowser.ReceivedCalls());
        }

        [Test]
        public void OpenTheShopOnTheItemOfTheUrn()
        {
            ShopOpener opener = CreateOpener(isInGameShopEnabled: true);

            Assert.IsTrue(opener.TryOpenItem(ITEM_URN));

            _ = mvcManager.Received(1).ShowAsync(
                Arg.Is<ShowCommand<ExplorePanelView, ExplorePanelParameter>>(command => command.InputData.Section == ExploreSections.Shop && command.InputData.ShopItemId == ITEM_ID),
                Arg.Any<CancellationToken>());
        }

        [Test]
        public void ShowNothingWhenTheUrnIsNotACollectionItem()
        {
            ShopOpener opener = CreateOpener(isInGameShopEnabled: true);

            Assert.IsFalse(opener.TryOpenItem(BASE_WEARABLE_URN));

            Assert.IsEmpty(mvcManager.ReceivedCalls());
        }

        [Test]
        public void OpenTheFallbackPageInsteadOfTheShopHomeWhenTheInGameShopIsDisabled()
        {
            CreateOpener(isInGameShopEnabled: false).OpenShop(FALLBACK_URL);

            webBrowser.Received(1).OpenUrlMainThreadOnly(FALLBACK_URL);
            Assert.IsEmpty(mvcManager.ReceivedCalls());
        }

        [Test]
        public void NotOpenTheFallbackPageWhenTheShopHomeOpens()
        {
            CreateOpener(isInGameShopEnabled: true).OpenShop(FALLBACK_URL);

            _ = mvcManager.Received(1).ShowAsync(
                Arg.Is<ShowCommand<ExplorePanelView, ExplorePanelParameter>>(command => command.InputData.Section == ExploreSections.Shop && command.InputData.ShopSection == null && command.InputData.ShopItemId == null),
                Arg.Any<CancellationToken>());

            Assert.IsEmpty(webBrowser.ReceivedCalls());
        }

        [Test]
        public void OpenTheClaimNamePageWhenTheInGameShopIsDisabled()
        {
            CreateOpener(isInGameShopEnabled: false).OpenNames();

            webBrowser.Received(1).OpenUrlMainThreadOnly(DecentralandUrl.MarketplaceClaimName);
            Assert.IsEmpty(mvcManager.ReceivedCalls());
        }

        [TestCase(false, ITEM_URN)]
        [TestCase(true, BASE_WEARABLE_URN)]
        public void OpenTheFallbackPageWhenTheShopCannotShowTheItem(bool isInGameShopEnabled, string itemUrn)
        {
            CreateOpener(isInGameShopEnabled).OpenItem(itemUrn, FALLBACK_URL);

            webBrowser.Received(1).OpenUrlMainThreadOnly(FALLBACK_URL);
            Assert.IsEmpty(mvcManager.ReceivedCalls());
        }

        [Test]
        public void NotOpenTheFallbackPageWhenTheShopShowsTheItem()
        {
            CreateOpener(isInGameShopEnabled: true).OpenItem(ITEM_URN, FALLBACK_URL);

            _ = mvcManager.Received(1).ShowAsync(
                Arg.Is<ShowCommand<ExplorePanelView, ExplorePanelParameter>>(command => command.InputData.ShopItemId == ITEM_ID),
                Arg.Any<CancellationToken>());

            Assert.IsEmpty(webBrowser.ReceivedCalls());
        }

        [Test]
        public void OpenTheSectionModalWhileTheLobbyIsOnScreen()
        {
            ShopOpener opener = CreateOpener(isInGameShopEnabled: true);
            mvcManager.IsShowing<LobbyDocumentView, LobbyParameter>().Returns(true);
            var openedOverLobby = 0;
            opener.OpenedOverLobby += () => openedOverLobby++;

            Assert.IsTrue(opener.TryOpenItem(ITEM_URN));

            _ = mvcManager.Received(1).ShowAsync(
                Arg.Is<ShowCommand<ExploreSectionModalView, ExploreSectionModalParameter>>(command => command.InputData.Section == ExploreSections.Shop && command.InputData.ShopItemId == ITEM_ID),
                Arg.Any<CancellationToken>());

            _ = mvcManager.DidNotReceive().ShowAsync(Arg.Any<ShowCommand<ExplorePanelView, ExplorePanelParameter>>(), Arg.Any<CancellationToken>());
            Assert.AreEqual(1, openedOverLobby);
        }

        [Test]
        public void NotReportALobbyOpeningInWorld()
        {
            ShopOpener opener = CreateOpener(isInGameShopEnabled: true);
            var openedOverLobby = 0;
            opener.OpenedOverLobby += () => openedOverLobby++;

            Assert.IsTrue(opener.TryOpenShop());

            Assert.AreEqual(0, openedOverLobby);
        }

        private ShopOpener CreateOpener(bool isInGameShopEnabled) =>
            new (mvcManager, webBrowser, isInGameShopEnabled);
    }
}
