using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.MarketplaceCredits.Purchase.Cart;
using DCL.NotificationsBus;
using DCL.NotificationsBus.NotificationTypes;
using DCL.Utilities.Extensions;
using DCL.Utility.Types;
using System;
using System.Threading;
using Utility;

namespace DCL.Shop
{
    public class ShopItemRequest : IDisposable
    {
        private readonly IShopItemHost host;
        private readonly ShopCatalogService catalog;

        private CancellationTokenSource? fetchCts;
        private string? pendingItemId;
        private bool isActive;

        public ShopItemRequest(IShopItemHost host, ShopCatalogService catalog)
        {
            this.host = host;
            this.catalog = catalog;
        }

        public void Dispose() =>
            fetchCts.SafeCancelAndDispose();

        public void Request(string catalogItemId)
        {
            if (isActive)
                Show(catalogItemId);
            else
                pendingItemId = catalogItemId;
        }

        public void Activate()
        {
            isActive = true;

            string? requested = pendingItemId;
            pendingItemId = null;

            if (requested != null)
                Show(requested);
        }

        public void Deactivate()
        {
            isActive = false;
            fetchCts.SafeCancelAndDispose();
        }

        private void Show(string catalogItemId)
        {
            fetchCts = fetchCts.SafeRestart();

            if (host.OpenedItem != null && string.Equals(ShopFavorites.KeyOf(host.OpenedItem), catalogItemId, StringComparison.OrdinalIgnoreCase))
                return;

            host.ShowSection(ShopSection.All);
            FetchAndOpenAsync(catalogItemId, host.OpenedItem, fetchCts.Token).Forget();
        }

        private async UniTaskVoid FetchAndOpenAsync(string catalogItemId, ShopItemCardModel? openedWhenRequested, CancellationToken ct)
        {
            Result<ShopItemCardModel?> result = await catalog.GetItemAsync(catalogItemId, ct).SuppressToResultAsync(ReportCategory.UI);

            if (ct.IsCancellationRequested || host.CurrentSection != ShopSection.All || host.OpenedItem != openedWhenRequested)
                return;

            if (!result.Success)
            {
                NotificationsBusController.Instance.AddNotification(new ServerErrorNotification(ShopItemCardPresenter.ITEM_LOAD_FAILED_MESSAGE));
                return;
            }

            if (result.Value == null)
            {
                NotificationsBusController.Instance.AddNotification(new ServerErrorNotification(ShopItemCardPresenter.ITEM_UNAVAILABLE_MESSAGE));
                return;
            }

            host.OpenItem(result.Value, ShopCartSource.Grid);
        }
    }
}
