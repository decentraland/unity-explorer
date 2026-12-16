using DCL.ExplorePanel;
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

        private IMVCManager mvcManager = null!;

        [SetUp]
        public void SetUp()
        {
            mvcManager = Substitute.For<IMVCManager>();
        }

        [Test]
        public void ShowNothingWhenTheInGameShopIsDisabled()
        {
            ShopOpener opener = CreateOpener(isInGameShopEnabled: false);

            Assert.IsFalse(opener.TryOpenShop());
            Assert.IsFalse(opener.TryOpenNames());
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

            Assert.IsTrue(opener.TryOpenNames());

            _ = mvcManager.Received(1).ShowAsync(
                Arg.Is<ShowCommand<ExplorePanelView, ExplorePanelParameter>>(command => command.InputData.Section == ExploreSections.Shop && command.InputData.ShopSection == ShopSection.Names),
                Arg.Any<CancellationToken>());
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
            new (mvcManager, isInGameShopEnabled);
    }
}
