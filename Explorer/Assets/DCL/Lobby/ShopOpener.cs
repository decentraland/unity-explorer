using DCL.ExplorePanel;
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
        private readonly bool isInGameShopEnabled;

        public event Action? OpenedOverLobby;

        public ShopOpener(IMVCManager mvcManager, bool isInGameShopEnabled)
        {
            this.mvcManager = mvcManager;
            this.isInGameShopEnabled = isInGameShopEnabled;
        }

        public bool TryOpenShop() =>
            TryOpen(null, null);

        public bool TryOpenNames() =>
            TryOpen(ShopSection.Names, null);

        public bool TryOpenItem(string itemUrn) =>
            CreditPurchaseBuyHandler.TryParseCollectionItem(itemUrn, out string contractAddress, out string itemId)
            && TryOpen(null, ShopCatalogService.ItemKey(contractAddress, itemId));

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
