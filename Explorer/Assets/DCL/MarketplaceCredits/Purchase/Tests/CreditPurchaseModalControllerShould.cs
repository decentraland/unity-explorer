using Cysharp.Threading.Tasks;
using DCL.Browser;
using DCL.MarketplaceCredits.Purchase.UI;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.UI;
using DCL.Web3.Identities;
using NSubstitute;
using NUnit.Framework;
using System;

namespace DCL.MarketplaceCredits.Purchase.Tests
{
    // View-less tests: the controller's analytics relay must work for its whole lifetime, so it is
    // exercised without ever instantiating a view.
    public class CreditPurchaseModalControllerShould
    {
        private const string ITEM_URN = "urn:decentraland:matic:collections-v2:0x2222222222222222222222222222222222222222:3";
        private const string MARKETPLACE_URL = "https://market.decentraland.org/contracts/0x2222222222222222222222222222222222222222/items/3";

        private ICreditsPurchaseService purchaseService = null!;
        private UnityAppWebBrowser webBrowser = null!;
        private IShopOpener shopOpener = null!;
        private string? navigationDestination;
        private CreditPurchaseModalController controller = null!;

        [SetUp]
        public void SetUp()
        {
            purchaseService = Substitute.For<ICreditsPurchaseService>();
            webBrowser = Substitute.For<UnityAppWebBrowser>(Substitute.For<IDecentralandUrlsSource>(), null);
            shopOpener = Substitute.For<IShopOpener>();
            navigationDestination = null;

            controller = new CreditPurchaseModalController(
                () => null!,
                purchaseService,
                Substitute.For<IWeb3IdentityCache>(),
                webBrowser,
                shopOpener,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                _ => UniTask.CompletedTask,
                _ => UniTask.CompletedTask,
                true);

            controller.NavigationClicked += (_, destination, _) => navigationDestination = destination;
        }

        [TearDown]
        public void TearDown() =>
            controller.Dispose();

        [TestCase(CreditsPurchaseError.SignatureRejected, "user_rejected")]
        [TestCase(CreditsPurchaseError.Cancelled, "user_rejected")]
        [TestCase(CreditsPurchaseError.SignatureTimedOut, "signature_timeout")]
        [TestCase(CreditsPurchaseError.InsufficientCredits, "insufficient_credits")]
        [TestCase(CreditsPurchaseError.InsufficientMana, "insufficient_mana")]
        [TestCase(CreditsPurchaseError.ManaApprovalFailed, "transaction_failed")]
        [TestCase(CreditsPurchaseError.ListingNotAvailable, "not_for_sale")]
        [TestCase(CreditsPurchaseError.OwnListing, "not_for_sale")]
        [TestCase(CreditsPurchaseError.FeatureDisabled, "not_for_sale")]
        [TestCase(CreditsPurchaseError.PriceChanged, "price_error")]
        [TestCase(CreditsPurchaseError.PriceUnavailable, "price_error")]
        [TestCase(CreditsPurchaseError.SettlementPending, "settlement_pending")]
        [TestCase(CreditsPurchaseError.TransactionReverted, "transaction_failed")]
        [TestCase(CreditsPurchaseError.RelayerUnavailable, "service_unavailable")]
        [TestCase(CreditsPurchaseError.AuthorizationFailed, "service_unavailable")]
        [TestCase(CreditsPurchaseError.None, "unknown")]
        [TestCase(CreditsPurchaseError.SigningFailed, "unknown")]
        [TestCase(CreditsPurchaseError.EncodingFailed, "unknown")]
        [TestCase(CreditsPurchaseError.UnknownError, "unknown")]
        public void BucketEveryPurchaseErrorIntoAnAnalyticsErrorCode(CreditsPurchaseError error, string expectedBucket) =>
            Assert.AreEqual(expectedBucket, CreditPurchaseModalController.MapAnalyticsErrorCode(error));

        [TestCase(true, false, false, CreditPurchaseModalOutcome.Purchased)]
        [TestCase(true, true, false, CreditPurchaseModalOutcome.Purchased)] // a retry that went through after a failed attempt
        [TestCase(false, true, false, CreditPurchaseModalOutcome.Failed)] // closed after a failed attempt
        [TestCase(false, false, false, CreditPurchaseModalOutcome.Dismissed)]
        [TestCase(false, true, true, CreditPurchaseModalOutcome.Dismissed)] // paid for and still settling, reported to analytics as a failure
        public void ResolveHowAClosedModalEnded(bool purchaseSucceeded, bool purchaseFailed, bool settlementPending, CreditPurchaseModalOutcome expected) =>
            Assert.AreEqual(expected, CreditPurchaseModalController.ResolveOutcome(purchaseSucceeded, purchaseFailed, settlementPending));

        [TestCase(CreditPurchaseModalControllerParams.SOURCE_SHOP_GRID)]
        [TestCase(CreditPurchaseModalControllerParams.SOURCE_SHOP_TRENDING)]
        [TestCase(CreditPurchaseModalControllerParams.SOURCE_SHOP_NEW_CREATIONS)]
        [TestCase(CreditPurchaseModalControllerParams.SOURCE_SHOP_OUTFIT)]
        public void OpenTheWebsiteWhenThePopupWasOpenedFromTheShop(string source)
        {
            shopOpener.TryOpenItem(ITEM_URN).Returns(true);

            controller.OpenMarketplace(ParamsFrom(source));

            shopOpener.DidNotReceive().TryOpenItem(Arg.Any<string>());
            webBrowser.Received(1).OpenUrlMainThreadOnly(MARKETPLACE_URL);
            Assert.AreEqual(CreditPurchaseModalController.NAV_DESTINATION_MARKETPLACE, navigationDestination);
        }

        [Test]
        public void OpenTheItemInTheShopWhenThePopupWasOpenedElsewhere()
        {
            shopOpener.TryOpenItem(ITEM_URN).Returns(true);

            controller.OpenMarketplace(ParamsFrom(CreditPurchaseModalControllerParams.SOURCE_PASSPORT_EQUIPPED));

            webBrowser.DidNotReceive().OpenUrlMainThreadOnly(Arg.Any<string>());
            Assert.AreEqual(CreditPurchaseModalController.NAV_DESTINATION_SHOP, navigationDestination);
        }

        [Test]
        public void OpenTheWebsiteWhenTheShopCannotShowTheItem()
        {
            shopOpener.TryOpenItem(ITEM_URN).Returns(false);

            controller.OpenMarketplace(ParamsFrom(CreditPurchaseModalControllerParams.SOURCE_PASSPORT_EQUIPPED));

            webBrowser.Received(1).OpenUrlMainThreadOnly(MARKETPLACE_URL);
            Assert.AreEqual(CreditPurchaseModalController.NAV_DESTINATION_MARKETPLACE, navigationDestination);
        }

        private static CreditPurchaseModalControllerParams ParamsFrom(string source) =>
            new (new ShopListingDto(), null, MARKETPLACE_URL, source, ITEM_URN);

        [Test]
        public void MapEveryPurchaseErrorToADistinctAnalyticsDetail()
        {
            // A newly added enum value falls into the switch default and collides with UnknownError,
            // failing this test until it gets an explicit mapping.
            var seen = new System.Collections.Generic.HashSet<string>();

            foreach (CreditsPurchaseError error in Enum.GetValues(typeof(CreditsPurchaseError)))
            {
                string detail = CreditPurchaseModalController.MapAnalyticsErrorDetail(error);
                Assert.IsNotEmpty(detail);
                Assert.IsTrue(seen.Add(detail), $"Duplicate analytics detail '{detail}' for {error}");
            }
        }

        [TestCase(CreditsPurchaseState.ResolvingListing, "resolving_listing")]
        [TestCase(CreditsPurchaseState.Authorizing, "authorizing")]
        [TestCase(CreditsPurchaseState.ApprovingMana, "approving_mana")]
        [TestCase(CreditsPurchaseState.ConfirmingManaApproval, "approving_mana")]
        [TestCase(CreditsPurchaseState.Signing, "signing")]
        [TestCase(CreditsPurchaseState.WaitingSettlement, "waiting_settlement")]
        [TestCase(CreditsPurchaseState.Success, "purchase")]
        [TestCase(CreditsPurchaseState.Failed, "purchase")]
        public void MapEveryPurchaseStateToAnAnalyticsStepName(CreditsPurchaseState state, string expectedStep) =>
            Assert.AreEqual(expectedStep, CreditPurchaseModalController.MapAnalyticsStepName(state));

        [Test]
        public void SurvivePurchaseStateChangesWithoutView()
        {
            // The step capture in OnPurchaseStateChanged sits above the view guard; it must not
            // throw for any state when no view was ever instantiated.
            foreach (CreditsPurchaseState state in Enum.GetValues(typeof(CreditsPurchaseState)))
                Assert.DoesNotThrow(() => purchaseService.StateChanged += Raise.Event<Action<CreditsPurchaseState>>(state));
        }
    }
}
