using DCL.Browser;
using DCL.ExplorePanel;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Passport.Modules;
using DCL.Shop;
using DCL.UI;
using MVC;
using System;

namespace DCL.Lobby
{
    public class ShopOpener : IShopOpener
    {
        private readonly IMVCManager mvcManager;
        private readonly UnityAppWebBrowser webBrowser;
        private readonly bool isInGameShopEnabled;

        public event Action? OpenedOverLobby;

        public ShopOpener(IMVCManager mvcManager, UnityAppWebBrowser webBrowser, bool isInGameShopEnabled)
        {
            this.mvcManager = mvcManager;
            this.webBrowser = webBrowser;
            this.isInGameShopEnabled = isInGameShopEnabled;
        }

        public bool TryOpenShop() =>
            TryOpen(null, null);

        public bool TryOpenItem(string itemUrn) =>
            CreditPurchaseBuyHandler.TryParseCollectionItem(itemUrn, out string contractAddress, out string itemId)
            && TryOpen(null, ShopCatalogService.ItemKey(contractAddress, itemId));

        public void OpenShop(string fallbackUrl)
        {
            if (!TryOpenShop())
                webBrowser.OpenUrlMainThreadOnly(fallbackUrl);
        }

        public void OpenNames()
        {
            if (!TryOpen(ShopSection.Names, null))
                webBrowser.OpenUrlMainThreadOnly(DecentralandUrl.MarketplaceClaimName);
        }

        public void OpenItem(string itemUrn, string fallbackUrl)
        {
            if (!TryOpenItem(itemUrn))
                webBrowser.OpenUrlMainThreadOnly(fallbackUrl);
        }

        private bool TryOpen(ShopSection? section, string? catalogItemId)
        {
            if (!isInGameShopEnabled)
                return false;

            if (mvcManager.IsShowing<LobbyDocumentView, LobbyParameter>())
            {
                OpenedOverLobby?.Invoke();
                mvcManager.ShowAndForget(ExploreSectionModalController.IssueCommand(new ExploreSectionModalParameter(ExploreSections.Shop, shopSection: section, shopItemId: catalogItemId)));
            }
            else
                mvcManager.ShowAndForget(ExplorePanelController.IssueCommand(new ExplorePanelParameter(ExploreSections.Shop, shopSection: section, shopItemId: catalogItemId)));

            return true;
        }
    }
}
