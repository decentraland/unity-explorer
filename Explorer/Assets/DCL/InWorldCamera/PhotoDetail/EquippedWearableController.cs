using Cysharp.Threading.Tasks;
using DCL.AvatarRendering.Wearables;
using DCL.AvatarRendering.Wearables.Components;
using DCL.Backpack;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.UI;
using System;
using System.Threading;
using Utility;

namespace DCL.InWorldCamera.PhotoDetail
{
    /// <summary>
    ///     Handles the logic for the equipped wearable item in the photo detail view.
    ///     It is the main child of the visible person item which holds the wearable data.
    /// </summary>
    public class EquippedWearableController : IDisposable
    {
        internal event Action MarketClicked;
        internal readonly EquippedWearableView view;
        private readonly IShopOpener shopOpener;
        private readonly IDecentralandUrlsSource decentralandUrlsSource;
        private readonly IThumbnailProvider thumbnailProvider;
        private readonly NftTypeIconSO rarityBackgrounds;
        private readonly NFTColorsSO rarityColors;
        private readonly NftTypeIconSO categoryIcons;

        private IWearable currentWearable;
        private CancellationTokenSource buyCts = new ();

		public EquippedWearableController(EquippedWearableView view,
            IShopOpener shopOpener,
            IDecentralandUrlsSource decentralandUrlsSource,
            IThumbnailProvider thumbnailProvider,
            NftTypeIconSO rarityBackgrounds,
            NFTColorsSO rarityColors,
            NftTypeIconSO categoryIcons)
	    {
            this.view = view;
            this.shopOpener = shopOpener;
            this.decentralandUrlsSource = decentralandUrlsSource;
            this.thumbnailProvider = thumbnailProvider;
            this.rarityBackgrounds = rarityBackgrounds;
            this.rarityColors = rarityColors;
            this.categoryIcons = categoryIcons;

            this.view.wearableBuyButton.onClick.AddListener(BuyWearableButtonClicked);
        }

        public async UniTask LoadWearableAsync(IWearable wearable, CancellationToken ct)
        {
            currentWearable = wearable;

            view.wearableName.text = wearable.DTO.Metadata.name;
            view.rarityBackground.sprite = rarityBackgrounds.GetTypeImage(wearable.GetRarity());
            view.flapBackground.color = rarityColors.GetColor(wearable.GetRarity());
            view.categoryImage.sprite = categoryIcons.GetTypeImage(wearable.GetCategory());

            view.wearableIcon.sprite = await thumbnailProvider.GetAsync(wearable, ct);
        }

        internal void Release() =>
            buyCts.SafeCancelAndDispose();

        private void BuyWearableButtonClicked()
        {
            buyCts = buyCts.SafeRestart();
            MarketClicked?.Invoke();
            AnimateAndOpenAsync(currentWearable.GetUrn().ToString(), currentWearable.GetMarketplaceLink(decentralandUrlsSource), buyCts.Token).Forget();
        }

        private async UniTaskVoid AnimateAndOpenAsync(string itemUrn, string marketplaceLink, CancellationToken ct)
        {
            bool isCanceled = await UniTask.Delay((int)(view.buyButtonAnimationDuration * 1000), cancellationToken: ct).SuppressCancellationThrow();

            if (isCanceled)
                return;

            shopOpener.OpenItem(itemUrn, marketplaceLink);
        }

        public void Dispose()
        {
            view.wearableBuyButton.onClick.RemoveAllListeners();
            MarketClicked = null;
            buyCts.SafeCancelAndDispose();
        }
    }
}
