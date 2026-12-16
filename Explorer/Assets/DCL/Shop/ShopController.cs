using Arch.Core;
using Cysharp.Threading.Tasks;
using DCL.AvatarRendering.Emotes;
using DCL.AvatarRendering.Wearables;
using DCL.AvatarRendering.Wearables.Helpers;
using DCL.Backpack;
using DCL.Backpack.Gifting.Styling;
using DCL.Browser;
using DCL.CharacterPreview;
using DCL.Communities;
using DCL.Diagnostics;
using DCL.FeatureFlags;
using DCL.Input;
using DCL.Input.Component;
using DCL.MarketplaceCredits.Purchase;
using DCL.MarketplaceCredits.Purchase.Cart;
using DCL.MarketplaceCredits.Purchase.Cart.UI;
using DCL.MarketplaceCredits.Purchase.Names;
using DCL.MarketplaceCredits.Purchase.UI;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.NotificationsBus;
using DCL.NotificationsBus.NotificationTypes;
using DCL.Passport.Modules;
using DCL.Profiles.Self;
using DCL.UI;
using DCL.UI.Profiles.Helpers;
using DCL.Utilities.Extensions;
using DCL.Utility.Types;
using DCL.Web3.Identities;
using MVC;
using System;
using System.Threading;
using UnityEngine;
using Utility;
using BigInteger = System.Numerics.BigInteger;

namespace DCL.Shop
{
    public class ShopController : IHostableSection, IShopEntryPoint, IDisposable
    {
        private const int COUNTDOWN_TICK_MS = 1000;
        private const int BOTTOM_RIGHT_CORNER = 3;
        private const string FAVORITE_ERROR_MESSAGE = "Your favorites could not be updated. Please try again.";

        // 0.01 MANA, the smallest balance the header counter can show as a number other than zero
        private static readonly BigInteger MIN_SHOWN_MANA_WEI = BigInteger.Pow(10, 16);

        // Hidden until those sections ship; the tabs stay in the prefab so they only need removing from this list
        private static readonly ShopSection[] UNRELEASED_SECTIONS = { ShopSection.Lands };

        private readonly ShopView view;
        private readonly Vector3[] cornersCache = new Vector3[4];
        private readonly RectTransform homeHost;
        private readonly ICursor cursor;
        private readonly IInputBlock inputBlock;
        private readonly IMVCManager mvcManager;
        private readonly ICreditsPurchaseService purchaseService;
        private readonly CreditsCartCheckoutService cartCheckoutService;
        private readonly NameClaimService nameClaimService;
        private readonly ManaTokenReader manaTokenReader;
        private readonly IWeb3IdentityCache identityCache;
        private readonly ShopCatalogService catalog;
        private readonly ShopCreatorCache creators;
        private readonly ShopItemCardPresenter presenter;
        private readonly Func<CancellationToken, UniTask> openBuyCreditsAsync;
        private readonly bool isJollydaysEnabled;

        private CancellationTokenSource? countdownCts;
        private CancellationTokenSource? modalCts;
        private CancellationTokenSource? manaBalanceCts;
        private CancellationTokenSource? requestedItemCts;
        private string? manaBalanceOwner;
        private bool isSectionActivated;
        private bool isSectionShown;
        private bool isItemPanelOpen;
        private readonly ShopPendingSection pendingSection = new (UNRELEASED_SECTIONS);

        public ShopOverviewController OverviewController { get; }

        public ShopGridSectionController WearablesController { get; }

        public ShopGridSectionController EmotesController { get; }

        public ShopFavoritesSectionController FavoritesController { get; }

        public ShopNamesSectionController NamesController { get; }

        public ShopFavorites Favorites { get; }

        public ShopCharacterPreviewController Preview { get; }

        public ShopItemPanelController ItemPanel { get; }

        public ShopCart Cart { get; }

        public ShopSection CurrentSection { get; private set; }

        public RectTransform? CurrentHost => view.transform.parent as RectTransform;

        public bool IsAtHome => CurrentHost == homeHost;

        public event Action<ShopSection>? SectionViewed;

        public ShopController(
            ShopView view,
            ICursor cursor,
            IInputBlock inputBlock,
            IMVCManager mvcManager,
            MarketplaceShopAPIClient api,
            ShopCart cart,
            ICreditsPurchaseService purchaseService,
            CreditsCartCheckoutService cartCheckoutService,
            ManaTokenReader manaTokenReader,
            NameClaimService nameClaimService,
            CreditPurchaseBuyHandler buyHandler,
            IWearableStylingCatalog styling,
            NftTypeIconSO rarityInfoPanelBackgrounds,
            ThumbnailLoader thumbnailLoader,
            ProfileRepositoryWrapper profileRepositoryWrapper,
            UnityAppWebBrowser webBrowser,
            IDecentralandUrlsSource urlsSource,
            IWeb3IdentityCache identityCache,
            ICharacterPreviewFactory characterPreviewFactory,
            World world,
            CharacterPreviewEventBus characterPreviewEventBus,
            IWearableStorage wearableStorage,
            SelfProfile selfProfile,
            IWearablesProvider wearablesProvider,
            IEmoteProvider emoteProvider,
            Func<CancellationToken, UniTask> openBuyCreditsAsync)
        {
            this.view = view;
            homeHost = view.transform.parent.GetComponent<RectTransform>();
            this.cursor = cursor;
            this.inputBlock = inputBlock;
            this.mvcManager = mvcManager;
            this.purchaseService = purchaseService;
            this.cartCheckoutService = cartCheckoutService;
            this.nameClaimService = nameClaimService;
            this.manaTokenReader = manaTokenReader;
            this.identityCache = identityCache;
            this.openBuyCreditsAsync = openBuyCreditsAsync;
            Cart = cart;

            catalog = new ShopCatalogService(api);
            creators = new ShopCreatorCache(profileRepositoryWrapper);
            Favorites = new ShopFavorites(api, identityCache);
            presenter = new ShopItemCardPresenter(cart, buyHandler, api, webBrowser, urlsSource, identityCache, styling, thumbnailLoader, creators);
            OverviewController = new ShopOverviewController(view.OverviewView, catalog, presenter, creators, thumbnailLoader, api, cart);
            WearablesController = new ShopGridSectionController(view.WearablesView, api, presenter, creators, styling, ShopCategoryTree.WEARABLE);
            EmotesController = new ShopGridSectionController(view.EmotesView, api, presenter, creators, styling, ShopCategoryTree.EMOTE);
            FavoritesController = new ShopFavoritesSectionController(view.FavoritesView, api, presenter, creators, Favorites);
            NamesController = new ShopNamesSectionController(view.NamesView, view.PreviewNametagRoot, view.PreviewNametag, nameClaimService, api, selfProfile, mvcManager, webBrowser, urlsSource);
            Preview = new ShopCharacterPreviewController(view.CharacterPreview, characterPreviewFactory, world, characterPreviewEventBus, wearableStorage, selfProfile);
            ItemPanel = new ShopItemPanelController(view.ItemPanel, presenter, creators, api, styling, rarityInfoPanelBackgrounds, thumbnailLoader, wearablesProvider, emoteProvider, Favorites);

            view.SectionTabClicked += ShowSection;
            view.CartButtonClicked += OnCartButtonClicked;
            view.SearchBarSelected += DisableShortcutsInput;
            view.SearchBarDeselected += RestoreShortcutsInput;
            view.SearchChanged += OnSearchChanged;
            view.SortChanged += OnSortChanged;
            view.JollydaysToggleChanged += SetJollydaysOnly;
            view.Filters.Initialize(styling);
            view.Filters.PriceRangeChanged += OnFilterPriceRangeChanged;
            view.Filters.RaritySelected += OnFilterRaritySelected;
            view.Filters.StatusChanged += OnFilterStatusChanged;
            view.Filters.DealsChanged += OnFilterDealsChanged;
            view.Filters.SmartChanged += OnFilterSmartChanged;
            view.Filters.InputSelected += DisableShortcutsInput;
            view.Filters.InputDeselected += RestoreShortcutsInput;
            view.NamesView.InputSelected += DisableShortcutsInput;
            NamesController.TabChanged += OnNamesTabChanged;
            view.NamesView.InputDeselected += RestoreShortcutsInput;
            OverviewController.ViewAllClicked += OnBrowseClicked;
            OverviewController.ItemClicked += OpenItem;
            OverviewController.OpenCartRequested += OnOpenCartRequested;
            OverviewController.JollydaysBannerClicked += OnJollydaysBannerClicked;
            WearablesController.BrowseClicked += OnBrowseClicked;
            WearablesController.ItemClicked += OnGridItemClicked;
            EmotesController.BrowseClicked += OnBrowseClicked;
            EmotesController.ItemClicked += OnGridItemClicked;
            FavoritesController.BrowseClicked += OnBrowseClicked;
            FavoritesController.ItemClicked += OnGridItemClicked;
            Favorites.ToggleFailed += OnFavoriteToggleFailed;
            ItemPanel.CloseClicked += CloseItem;
            ItemPanel.OpenCartRequested += OnOpenCartRequested;
            ItemPanel.WearableResolved += Preview.TryOnWearable;
            ItemPanel.PreviewUnavailable += Preview.RestoreOwnAvatar;

            cart.Changed += OnCartChanged;
            cart.ItemAdded += OnCartItemAdded;
            purchaseService.StateChanged += OnPurchaseStateChanged;
            cartCheckoutService.CheckoutCompleted += OnCartCheckoutCompleted;
            nameClaimService.StageChanged += OnNameClaimStageChanged;

            view.SetItemPanelOpen(false);
            view.HideManaBalance();

            foreach (ShopSection section in UNRELEASED_SECTIONS)
                view.SetSectionTabVisible(section, false);

            isJollydaysEnabled = FeaturesRegistry.Instance.IsEnabled(FeatureId.ShopJollydays);
            OverviewController.SetJollydaysBannerVisible(isJollydaysEnabled);
        }

        public void Dispose()
        {
            view.SectionTabClicked -= ShowSection;
            view.CartButtonClicked -= OnCartButtonClicked;
            view.SearchBarSelected -= DisableShortcutsInput;
            view.SearchBarDeselected -= RestoreShortcutsInput;
            view.SearchChanged -= OnSearchChanged;
            view.SortChanged -= OnSortChanged;
            view.JollydaysToggleChanged -= SetJollydaysOnly;
            view.Filters.PriceRangeChanged -= OnFilterPriceRangeChanged;
            view.Filters.RaritySelected -= OnFilterRaritySelected;
            view.Filters.StatusChanged -= OnFilterStatusChanged;
            view.Filters.DealsChanged -= OnFilterDealsChanged;
            view.Filters.SmartChanged -= OnFilterSmartChanged;
            view.Filters.InputSelected -= DisableShortcutsInput;
            view.Filters.InputDeselected -= RestoreShortcutsInput;
            view.NamesView.InputSelected -= DisableShortcutsInput;
            NamesController.TabChanged -= OnNamesTabChanged;
            view.NamesView.InputDeselected -= RestoreShortcutsInput;
            OverviewController.ViewAllClicked -= OnBrowseClicked;
            OverviewController.ItemClicked -= OpenItem;
            OverviewController.JollydaysBannerClicked -= OnJollydaysBannerClicked;
            WearablesController.BrowseClicked -= OnBrowseClicked;
            WearablesController.ItemClicked -= OnGridItemClicked;
            EmotesController.BrowseClicked -= OnBrowseClicked;
            EmotesController.ItemClicked -= OnGridItemClicked;
            FavoritesController.BrowseClicked -= OnBrowseClicked;
            FavoritesController.ItemClicked -= OnGridItemClicked;
            Favorites.ToggleFailed -= OnFavoriteToggleFailed;
            ItemPanel.CloseClicked -= CloseItem;
            ItemPanel.OpenCartRequested -= OnOpenCartRequested;
            ItemPanel.WearableResolved -= Preview.TryOnWearable;
            ItemPanel.PreviewUnavailable -= Preview.RestoreOwnAvatar;

            Cart.Changed -= OnCartChanged;
            Cart.ItemAdded -= OnCartItemAdded;
            purchaseService.StateChanged -= OnPurchaseStateChanged;
            cartCheckoutService.CheckoutCompleted -= OnCartCheckoutCompleted;
            nameClaimService.StageChanged -= OnNameClaimStageChanged;

            OverviewController.Dispose();
            WearablesController.Dispose();
            EmotesController.Dispose();
            FavoritesController.Dispose();
            NamesController.Dispose();
            ItemPanel.Dispose();
            Favorites.Dispose();
            Preview.Dispose();
            creators.Dispose();
            countdownCts.SafeCancelAndDispose();
            modalCts.SafeCancelAndDispose();
            manaBalanceCts.SafeCancelAndDispose();
            requestedItemCts.SafeCancelAndDispose();
        }

        public void Activate()
        {
            if (isSectionActivated)
                return;

            isSectionActivated = true;

            bool userAllowed = CreditsFeatureAccess.Instance.IsUserAllowed();
            bool purchasesEnabled = FeaturesRegistry.Instance.IsEnabled(FeatureId.CreditsWearablePurchase) && FeaturesRegistry.Instance.IsEnabled(FeatureId.UserCredits) && userAllowed;
            presenter.PurchasesEnabled = purchasesEnabled;

            view.SetViewActive(true);
            view.SetCartButtonVisible(purchasesEnabled);
            view.SetCartBadge(Cart.TotalUnits);
            RefreshManaBalance();

            WearablesController.ResetFilters();
            EmotesController.ResetFilters();
            isSectionShown = false;
            Favorites.Reload();
            Preview.Show();
            string? requestedItemId = pendingSection.TakeItem();
            ShowSection(pendingSection.Take());

            if (requestedItemId != null)
                ShowRequestedItem(requestedItemId);

            cursor.Unlock();

            countdownCts = countdownCts.SafeRestart();
            TickCountdownsAsync(countdownCts.Token).Forget();
        }

        public void Deactivate()
        {
            if (view.IsSearchBarFocused)
                RestoreShortcutsInput();

            isSectionActivated = false;
            isSectionShown = false;
            CloseItemPanel(restoreAvatar: false);
            Preview.Hide();
            OverviewController.Deactivate();
            WearablesController.Deactivate();
            EmotesController.Deactivate();
            FavoritesController.Deactivate();
            DeactivateNames();
            countdownCts.SafeCancelAndDispose();
            manaBalanceCts.SafeCancelAndDispose();
            requestedItemCts.SafeCancelAndDispose();
            view.SetViewActive(false);
        }

        public void Animate(int triggerId) =>
            view.PlayAnimator(triggerId);

        public void ResetAnimator() =>
            view.ResetAnimator();

        public RectTransform GetRectTransform() =>
            homeHost;

        public void AttachTo(RectTransform host)
        {
            var viewRect = (RectTransform)view.transform;

            if (isSectionActivated && viewRect.parent != host)
                Deactivate();

            if (!SectionHosting.MoveUnder(viewRect, host)) return;

            view.SetCompactLayout(host != homeHost);
        }

        public void AttachToHome() =>
            AttachTo(homeHost);

        /// <summary>
        ///     Shows <paramref name="section" /> now if the shop is active, otherwise on its next activation. Unreleased sections are ignored.
        /// </summary>
        public void RequestSection(ShopSection section)
        {
            if (isSectionActivated)
                ShowSection(section);
            else
                pendingSection.Request(section);
        }

        public void RequestItem(string catalogItemId)
        {
            if (isSectionActivated)
                ShowRequestedItem(catalogItemId);
            else
                pendingSection.RequestItem(catalogItemId);
        }

        public void ShowSection(ShopSection section)
        {
            if (isSectionShown && section == CurrentSection)
                return;

            if (Array.IndexOf(UNRELEASED_SECTIONS, section) >= 0)
                return;

            if (isSectionShown)
            {
                CloseItem();
                OverviewController.Deactivate();
                SectionFor(CurrentSection)?.Deactivate();
                DeactivateNames();
            }

            CurrentSection = section;
            isSectionShown = true;
            view.ShowSection(section);

            RefreshSearchAndSort();

            IShopGridSection? grid = SectionFor(section);

            if (grid != null)
                grid.Activate();
            else if (section == ShopSection.All)
                OverviewController.Activate();
            else if (section == ShopSection.Names)
                NamesController.Activate();

            SectionViewed?.Invoke(section);
        }

        /// <summary>
        ///     Opens the right-side panel for the item and dresses the preview with it.
        /// </summary>
        public void OpenItem(ShopItemCardModel model, ShopCartSource source)
        {
            if (!isItemPanelOpen)
            {
                isItemPanelOpen = true;
                view.SetItemPanelOpen(true);
                view.AlignItemPanelTop(CurrentSection);
                SetCompact(true);
            }

            bool wasPlayingEmote = ItemPanel.Model?.IsEmote == true;
            ItemPanel.Show(model, source, BuySourceFor(source), Preview.BodyShape);
            OverviewController.SetSelected(model.Key);
            WearablesController.SetSelected(model.Key);
            EmotesController.SetSelected(model.Key);
            FavoritesController.SetSelected(model.Key);

            // A wearable dresses the avatar once its entity resolves (see WearableResolved); until then an emote must not keep playing
            if (model.IsEmote)
                Preview.TryOnEmote(model.Urn);
            else if (wasPlayingEmote)
                Preview.RestoreOwnAvatar();
        }

        public void CloseItem() =>
            CloseItemPanel(restoreAvatar: true);

        /// <summary>
        ///     Opens the shop's buy-credits flow; the header credits pill points here.
        /// </summary>
        public void OpenBuyCredits()
        {
            modalCts = modalCts.SafeRestart();
            OpenBuyCreditsAsync(modalCts.Token).Forget();
        }

        private void ShowRequestedItem(string catalogItemId)
        {
            if (isItemPanelOpen && ItemPanel.Model != null && string.Equals(ShopFavorites.KeyOf(ItemPanel.Model), catalogItemId, StringComparison.OrdinalIgnoreCase))
                return;

            ShowSection(ShopSection.All);
            requestedItemCts = requestedItemCts.SafeRestart();
            OpenRequestedItemAsync(catalogItemId, requestedItemCts.Token).Forget();
        }

        private async UniTaskVoid OpenRequestedItemAsync(string catalogItemId, CancellationToken ct)
        {
            Result<ShopItemCardModel?> result = await catalog.GetItemAsync(catalogItemId, ct).SuppressToResultAsync(ReportCategory.UI);

            if (ct.IsCancellationRequested || CurrentSection != ShopSection.All)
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

            OpenItem(result.Value, ShopCartSource.Grid);
        }

        private IShopGridSection? SectionFor(ShopSection section) =>
            section switch
            {
                ShopSection.Wearables => WearablesController,
                ShopSection.Emotes => EmotesController,
                ShopSection.Favorites => FavoritesController,
                _ => null,
            };

        private void RefreshSearchAndSort()
        {
            ShopGridSectionController? filteredGrid = FilteredGridFor(CurrentSection);
            bool resaleNames = CurrentSection == ShopSection.Names && NamesController.IsResaleShown;

            view.SetSearchAndSortVisible(filteredGrid != null || resaleNames);
            view.SetJollydaysToggleVisible(isJollydaysEnabled && filteredGrid != null);
            view.LimitSortOptions(resaleNames ? ShopNamesResaleController.SORT_OPTION_COUNT : null);

            if (filteredGrid != null)
            {
                view.SetSearchText(filteredGrid.Filters.SearchText);
                view.SetSort(filteredGrid.Filters.Sort);
                view.SetJollydaysToggle(filteredGrid.Filters.JollydaysOnly);
            }
            else if (resaleNames)
            {
                view.SetSearchText(NamesController.Resale.SearchText);
                view.SetSort(NamesController.Resale.Sort);
            }

            RefreshJollydaysBackdrop();
            RefreshFilters();
        }

        private void RefreshJollydaysBackdrop() =>
            view.JollydaysBackdrop.SetVisible(isJollydaysEnabled && FilteredGridFor(CurrentSection) is { Filters: { JollydaysOnly: true } });

        private void RefreshFilters()
        {
            ShopGridSectionController? filteredGrid = FilteredGridFor(CurrentSection);

            view.SetFiltersVisible(filteredGrid != null);

            if (filteredGrid != null)
                view.Filters.ApplyState(filteredGrid.Filters, smartAvailable: CurrentSection == ShopSection.Wearables);
        }

        // A focused field that is hidden never reports its deselection, which would leave the shortcuts blocked
        private void OnNamesTabChanged(ShopNamesTab _)
        {
            if (view.IsSearchBarFocused)
                RestoreShortcutsInput();

            RefreshSearchAndSort();
        }

        // Search and sort apply to the catalog grids and to the resale names grid
        private ShopGridSectionController? FilteredGridFor(ShopSection section) =>
            section switch
            {
                ShopSection.Wearables => WearablesController,
                ShopSection.Emotes => EmotesController,
                _ => null,
            };

        // A focused field that is hidden never reports its deselection, which would leave the shortcuts blocked
        private void DeactivateNames()
        {
            if (view.NamesView.IsInputFocused)
                RestoreShortcutsInput();

            NamesController.Deactivate();
        }

        private void CloseItemPanel(bool restoreAvatar)
        {
            if (!isItemPanelOpen)
                return;

            isItemPanelOpen = false;
            ItemPanel.Hide();
            view.SetItemPanelOpen(false);
            SetCompact(false);
            OverviewController.SetSelected(null);
            WearablesController.SetSelected(null);
            EmotesController.SetSelected(null);
            FavoritesController.SetSelected(null);

            if (restoreAvatar)
                Preview.RestoreOwnAvatar();
        }

        private void SetCompact(bool compact)
        {
            OverviewController.SetCompact(compact);
            WearablesController.SetCompact(compact);
            EmotesController.SetCompact(compact);
            FavoritesController.SetCompact(compact);
        }

        private static string BuySourceFor(ShopCartSource source) =>
            source switch
            {
                ShopCartSource.Trending => CreditPurchaseModalControllerParams.SOURCE_SHOP_TRENDING,
                ShopCartSource.NewCreations => CreditPurchaseModalControllerParams.SOURCE_SHOP_NEW_CREATIONS,
                _ => CreditPurchaseModalControllerParams.SOURCE_SHOP_GRID,
            };

        private void OnGridItemClicked(ShopItemCardModel model) =>
            OpenItem(model, ShopCartSource.Grid);

        private void OnBrowseClicked() =>
            ShowSection(ShopSection.Wearables);

        private void OnJollydaysBannerClicked()
        {
            SetJollydaysOnly(true);
            ShowSection(ShopSection.Wearables);
        }

        private void SetJollydaysOnly(bool jollydaysOnly)
        {
            WearablesController.SetJollydaysOnly(jollydaysOnly);
            EmotesController.SetJollydaysOnly(jollydaysOnly);
            RefreshJollydaysBackdrop();
            RefreshFilters();
        }

        private void OnFavoriteToggleFailed() =>
            NotificationsBusController.Instance.AddNotification(new ServerErrorNotification(FAVORITE_ERROR_MESSAGE));

        private void OnSearchChanged(string text)
        {
            if (CurrentSection == ShopSection.Names)
                NamesController.Resale.SetSearch(text);
            else
            {
                FilteredGridFor(CurrentSection)?.SetSearch(text);

                // Searching switches the default status, which the panel shows
                RefreshFilters();
            }
        }

        private void OnFilterPriceRangeChanged(int? minCredits, int? maxCredits) =>
            FilteredGridFor(CurrentSection)?.SetPriceRange(minCredits, maxCredits);

        private void OnFilterRaritySelected(string? rarity) =>
            FilteredGridFor(CurrentSection)?.SetRarity(rarity);

        private void OnFilterStatusChanged(ShopStatusFilter status)
        {
            FilteredGridFor(CurrentSection)?.SetStatus(status);
            RefreshFilters();
        }

        private void OnFilterDealsChanged(bool deals) =>
            FilteredGridFor(CurrentSection)?.SetDeals(deals);

        private void OnFilterSmartChanged(bool smart) =>
            FilteredGridFor(CurrentSection)?.SetSmart(smart);

        private void OnSortChanged(ShopSortOption sort)
        {
            if (CurrentSection == ShopSection.Names)
                NamesController.Resale.SetSort(sort);
            else
                FilteredGridFor(CurrentSection)?.SetSort(sort);
        }

        private void OnCartChanged()
        {
            view.SetCartBadge(Cart.TotalUnits);

            if (!isSectionActivated)
                return;

            OverviewController.RefreshCartState();
            SectionFor(CurrentSection)?.RefreshCartState();
            ItemPanel.RefreshCartState();
        }

        private void OnCartItemAdded(ShopCartLine line, ShopCartSource source) =>
            view.PlayCartBump();

        /// <summary>
        ///     Reads the Polygon MANA of the current identity into the header counter, which stays hidden for an
        ///     empty balance and while MANA payments are off.
        /// </summary>
        private void RefreshManaBalance()
        {
            manaBalanceCts = manaBalanceCts.SafeRestart();

            IWeb3Identity? identity = identityCache.Identity;
            string? owner = identity == null ? null : (string)identity.Address;

            // The balance left on screen while the new one loads must belong to the same account
            if (owner != manaBalanceOwner)
                view.HideManaBalance();

            manaBalanceOwner = owner;

            if (owner == null || !FeaturesRegistry.Instance.IsEnabled(FeatureId.ManaPayments))
            {
                view.HideManaBalance();
                return;
            }

            RefreshManaBalanceAsync(owner, manaBalanceCts.Token).Forget();
        }

        private async UniTaskVoid RefreshManaBalanceAsync(string owner, CancellationToken ct)
        {
            Result<BigInteger> balance = await manaTokenReader.BalanceOfAsync(owner, ct).SuppressToResultAsync(ReportCategory.CREDITS_PURCHASE);

            if (ct.IsCancellationRequested)
                return;

            if (balance.Success && balance.Value >= MIN_SHOWN_MANA_WEI)
                view.ShowManaBalance(PaymentAmountFormat.ManaBalance(balance.Value));
            else
                view.HideManaBalance();
        }

        private void OnPurchaseStateChanged(CreditsPurchaseState state)
        {
            if (state == CreditsPurchaseState.Success)
                InvalidateAndReload();
        }

        private void OnCartCheckoutCompleted(CartCheckoutResult result)
        {
            if (result.AnyBought)
                InvalidateAndReload();
        }

        private void OnNameClaimStageChanged(NameClaimStage stage)
        {
            // Registering starts once the payment settled, and a payment topped up with MANA drew from the balance.
            if (stage == NameClaimStage.Registering && isSectionActivated)
                RefreshManaBalance();
        }

        private void InvalidateAndReload()
        {
            catalog.Invalidate();

            if (!isSectionActivated)
                return;

            RefreshManaBalance();

            OverviewController.Reload();
            SectionFor(CurrentSection)?.Reload();
        }

        private void OnCartButtonClicked() =>
            OpenCart(ShopCartModalParams.SOURCE_SHOP_HEADER);

        private void OnOpenCartRequested() =>
            OpenCart(ShopCartModalParams.SOURCE_ADD_TO_CART);

        private void OpenCart(string source)
        {
            modalCts = modalCts.SafeRestart();
            ShowCartAsync(source, modalCts.Token).Forget();
        }

        private async UniTaskVoid ShowCartAsync(string source, CancellationToken ct)
        {
            try
            {
                if (HasCheckoutToShow())
                {
                    await mvcManager.ShowAsync(ShopCartCheckoutModalController.IssueCommand(), ct);
                    return;
                }

                ((RectTransform)view.CartButton.transform).GetWorldCorners(cornersCache);
                var parameter = new ShopCartModalParams(source, cornersCache[BOTTOM_RIGHT_CORNER], Favorites);
                await mvcManager.ShowAsync(ShopCartModalController.IssueCommand(parameter), ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                ReportHub.LogException(e, new ReportData(ReportCategory.CREDITS_PURCHASE));
            }
        }

        // A checkout that is still running, or whose result was never seen, is shown by the checkout popup. A
        // cancelled one bought and held nothing: it is dropped so the cart opens as usual.
        private bool HasCheckoutToShow()
        {
            if (cartCheckoutService.IsCheckoutInFlight)
                return true;

            CartCheckoutResult? lastResult = cartCheckoutService.LastResult;

            if (lastResult == null)
                return false;

            if (lastResult.Outcome != CartCheckoutOutcome.Cancelled)
                return true;

            cartCheckoutService.AcknowledgeResult();
            return false;
        }

        private async UniTaskVoid OpenBuyCreditsAsync(CancellationToken ct)
        {
            try { await openBuyCreditsAsync(ct); }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                ReportHub.LogException(e, new ReportData(ReportCategory.CREDITS_PURCHASE));
            }
        }

        private async UniTaskVoid TickCountdownsAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                if (await UniTask.Delay(COUNTDOWN_TICK_MS, cancellationToken: ct).SuppressCancellationThrow())
                    return;

                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                OverviewController.RefreshCountdowns(now);
                SectionFor(CurrentSection)?.RefreshCountdowns(now);
            }
        }

        private void DisableShortcutsInput() =>
            inputBlock.Disable(InputMapComponent.Kind.Shortcuts, InputMapComponent.Kind.InWorldCamera);

        private void RestoreShortcutsInput() =>
            inputBlock.Enable(InputMapComponent.Kind.Shortcuts, InputMapComponent.Kind.InWorldCamera);
    }
}
