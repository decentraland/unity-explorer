using DCL.Passport.Modules;
using DCL.Shop;
using DCL.UI;
using MVC;
using System;

namespace DCL.ExplorePanel
{
    public class ShopOpener : IShopOpener
    {
        private readonly IMVCManager mvcManager;
        private readonly bool isInGameShopEnabled;
        private readonly Func<bool> isLobbyOnScreen;

        public ShopOpener(IMVCManager mvcManager, bool isInGameShopEnabled, Func<bool> isLobbyOnScreen)
        {
            this.mvcManager = mvcManager;
            this.isInGameShopEnabled = isInGameShopEnabled;
            this.isLobbyOnScreen = isLobbyOnScreen;
        }

        public bool TryOpenShop() =>
            TryOpen(null, null);

        public bool TryOpenNames() =>
            TryOpen(ShopSection.Names, null);

        public bool TryOpenItem(string itemUrn) =>
            TryOpen(null, CreditPurchaseBuyHandler.TryParseCollectionItem(itemUrn, out string contractAddress, out string itemId)
                ? $"{contractAddress.ToLowerInvariant()}-{itemId}"
                : null);

        private bool TryOpen(ShopSection? section, string? catalogItemId)
        {
            if (!isInGameShopEnabled)
                return false;

            if (isLobbyOnScreen())
                mvcManager.ShowAndForget(ExploreSectionModalController.IssueCommand(new ExploreSectionModalParameter(ExploreSections.Shop, shopSection: section, shopItemId: catalogItemId)));
            else
                mvcManager.ShowAndForget(ExplorePanelController.IssueCommand(new ExplorePanelParameter(ExploreSections.Shop, shopSection: section, shopItemId: catalogItemId)));

            return true;
        }
    }
}
