using CommunicationData.URLHelpers;
using DCL.AvatarRendering.Wearables;
using DCL.Backpack.BackpackBus;
using DCL.CharacterPreview;
using DCL.UI;
using System;
using DCL.Browser;
using DCL.FeatureFlags;
using DCL.Multiplayer.Connections.DecentralandUrls;
using UnityEngine;

namespace DCL.Backpack
{
    public class AvatarController : ISection, IDisposable
    {
        private readonly AvatarView view;
        private readonly RectTransform rectTransform;
        private readonly UnityAppWebBrowser webBrowser;
        private readonly IShopOpener shopOpener;
        private readonly BackpackSlotsController slotsController;
        private readonly CategoriesPresenter categoriesPresenter;
        private readonly OutfitsPresenter outfitsPresenter;
        private readonly IDecentralandUrlsSource decentralandUrlsSource;
        private readonly BackpackCommandBus backpackCommandBus;
        private readonly BackpackInfoPanelController backpackInfoPanelController;
        private readonly BackpackGridController backpackGridController;
        private readonly AvatarTabsManager tabsManager;
        private readonly URLBuilder urlBuilder = new ();
        private readonly URLParameter marketplaceSourceParam = new ("utm_source", "client");

        public AvatarController(AvatarView view,
            UnityAppWebBrowser webBrowser,
            IShopOpener shopOpener,
            AvatarSlotView[] slotViews,
            NftTypeIconSO rarityBackgrounds,
            BackpackCommandBus backpackCommandBus,
            IBackpackEventBus backpackEventBus,
            BackpackInfoPanelController backpackInfoPanelController,
            BackpackGridController backpackGridController,
            CategoriesPresenter categoriesPresenter,
            OutfitsPresenter outfitsPresenter,
            IThumbnailProvider thumbnailProvider,
            IDecentralandUrlsSource decentralandUrlsSource)
        {
            this.view = view;
            this.webBrowser = webBrowser;
            this.shopOpener = shopOpener;
            this.backpackCommandBus = backpackCommandBus;
            this.backpackInfoPanelController = backpackInfoPanelController;
            this.backpackGridController = backpackGridController;
            this.categoriesPresenter = categoriesPresenter;
            this.outfitsPresenter = outfitsPresenter;
            this.decentralandUrlsSource = decentralandUrlsSource;

            rectTransform = view.GetComponent<RectTransform>();

            view.marketplaceButton.onClick.AddListener(OnOpenMarketplace);

            slotsController = new BackpackSlotsController(slotViews,
                backpackCommandBus,
                backpackEventBus,
                rarityBackgrounds,
                thumbnailProvider);

            tabsManager = AvatarTabsManager.CreateFromView(
                view,
                categoriesPresenter,
                outfitsPresenter,
                (RectTransform) view.transform);

            bool isOutfitsEnabled = FeaturesRegistry.Instance.IsEnabled(FeatureId.BackpackOutfits);
            if (!isOutfitsEnabled)
                tabsManager.SetTabEnabled(AvatarSubSection.Outfits, false);

            tabsManager.InitializeAndEnable();
        }

        private void OnOpenMarketplace()
        {
            if (shopOpener.TryOpenShop())
                return;

            urlBuilder.Clear();
            urlBuilder.AppendDomain(URLDomain.FromString(decentralandUrlsSource.Url(DecentralandUrl.ShopLink)));
            urlBuilder.AppendParameter(marketplaceSourceParam);
            webBrowser.OpenUrlMainThreadOnly(urlBuilder.Build());
        }

        public void Dispose()
        {
            tabsManager.Dispose();
            slotsController?.Dispose();
            categoriesPresenter?.Dispose();
            outfitsPresenter?.Dispose();
            backpackInfoPanelController?.Dispose();
            view.marketplaceButton.onClick.RemoveAllListeners();
        }

        public void Activate()
        {
            tabsManager.Show();
        }

        public void Deactivate()
        {
            tabsManager.DeactivateAll();

            backpackCommandBus.SendCommand(new BackpackFilterCommand(string.Empty,
                AvatarWearableCategoryEnum.Body, string.Empty));

            backpackGridController.Deactivate();
            categoriesPresenter.Deactivate();
        }

        public void Animate(int triggerId) =>
            view.gameObject.SetActive(triggerId == UIAnimationHashes.IN);

        public void ResetAnimator() { }

        public RectTransform GetRectTransform() =>
            rectTransform;
    }
}
