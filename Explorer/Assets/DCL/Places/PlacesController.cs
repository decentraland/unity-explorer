using DCL.Browser;
using DCL.Communities;
using DCL.EventsApi;
using DCL.Friends;
using DCL.Input;
using DCL.Input.Component;
using DCL.MapRenderer.MapLayers.HomeMarker;
using DCL.PlacesAPIService;
using DCL.PrivateWorlds;
using DCL.Profiles.Self;
using DCL.UI;
using DCL.UI.Profiles.Helpers;
using DCL.Web3.Identities;
using MVC;
using System;
using UnityEngine;

namespace DCL.Places
{
    public class PlacesController : IHostableSection, IPlacesSectionOpener, IDisposable
    {
        public event Action<PlacesFilters>? FiltersChanged;
        public event Action? PlacesClosed;

        public PlacesResultsController PlacesResultsController { get; }
        public PlacesCardSocialActionsController PlaceCardActionsController { get; }

        public RectTransform? CurrentHost => view.transform.parent as RectTransform;

        public bool IsAtHome => CurrentHost == homeHost;

        private readonly PlacesView view;
        private readonly RectTransform homeHost;
        private readonly ICursor cursor;

        private bool isSectionActivated;
        private readonly PlacesStateService placesStateService;
        private readonly PlaceCategoriesSO placesCategories;
        private readonly IInputBlock inputBlock;

        public PlacesController(
            PlacesView view,
            ICursor cursor,
            IPlacesAPIService placesAPIService,
            PlaceCategoriesSO placesCategories,
            IInputBlock inputBlock,
            SelfProfile selfProfile,
            UnityAppWebBrowser webBrowser,
            IShopOpener shopOpener,
            IFriendsService? friendsService,
            ProfileRepositoryWrapper profileRepositoryWrapper,
            IMVCManager mvcManager,
            ThumbnailLoader thumbnailLoader,
            PlacesCardSocialActionsController placesCardSocialActionsController,
            HomePlaceEventBus homePlaceEventBus,
            IWorldPermissionsService worldPermissionsService,
            HttpEventsApiService eventsApiService,
            IWeb3IdentityCache identityCache)
        {
            this.view = view;
            homeHost = view.transform.parent.GetComponent<RectTransform>();
            this.cursor = cursor;
            this.placesCategories = placesCategories;
            this.inputBlock = inputBlock;
            PlaceCardActionsController = placesCardSocialActionsController;

            placesStateService = new PlacesStateService();
            PlacesResultsController = new PlacesResultsController(view.PlacesResultsView, this, placesAPIService, placesStateService, selfProfile, webBrowser, shopOpener,
                friendsService, profileRepositoryWrapper, mvcManager, thumbnailLoader, placesCardSocialActionsController, homePlaceEventBus, eventsApiService, worldPermissionsService,
                identityCache);

            view.AnyFilterChanged += OnAnyFilterChanged;
            view.SearchBarSelected += DisableShortcutsInput;
            view.SearchBarDeselected += RestoreShortcutsInput;
        }

        public void Dispose()
        {
            view.AnyFilterChanged -= OnAnyFilterChanged;
            view.SearchBarSelected -= DisableShortcutsInput;
            view.SearchBarDeselected -= RestoreShortcutsInput;

            placesStateService.Dispose();
            PlacesResultsController.Dispose();
        }

        public void Activate()
        {
            if (isSectionActivated)
                return;

            isSectionActivated = true;
            view.SetViewActive(true);
            view.ResetCurrentFilters();
            view.ResetFiltersDropdown();
            view.SetCategories(placesCategories.categories);
            view.OpenSection(PlacesSection.Browse, force: true);
            cursor.Unlock();
        }

        public void Deactivate()
        {
            // Must be before setting the view inactive, or the focus state will be false regardless
            if (view.IsSearchBarFocused)
                RestoreShortcutsInput();

            isSectionActivated = false;
            view.SetViewActive(false);
            view.ClearCategories();
            PlacesClosed?.Invoke();
        }

        public void Animate(int triggerId) =>
            view.PlayAnimator(triggerId);

        public void ResetAnimator() =>
            view.ResetAnimator();

        // The slot rather than the view, which may sit under another host at the time.
        public RectTransform GetRectTransform() =>
            homeHost;

        public void AttachTo(RectTransform host)
        {
            var viewRect = (RectTransform)view.transform;

            // The previous host may still be showing the view, so it is deactivated there first.
            if (isSectionActivated && viewRect.parent != host)
                Deactivate();

            if (!SectionHosting.MoveUnder(viewRect, host)) return;

            view.SetCompactLayout(host != homeHost);
        }

        public void AttachToHome() =>
            AttachTo(homeHost);

        public void OpenSection(PlacesSection section, bool force = false, bool invokeEvent = true, bool cleanSearch = true, bool resetCategory = false)
        {
            view.SetFiltersVisible(section == PlacesSection.Browse);
            view.OpenSection(section, force, invokeEvent, cleanSearch, resetCategory);
        }

        void IPlacesSectionOpener.OpenSection(PlacesSection section) =>
            OpenSection(section);

        private void OnAnyFilterChanged(PlacesFilters newFilters)
        {
            view.SetFiltersVisible(newFilters.Section == PlacesSection.Browse);
            view.SetFiltersInteractable(!newFilters.IsBrowsingFeatured);
            view.SetCategoriesVisible(newFilters.Section == PlacesSection.Browse && string.IsNullOrEmpty(newFilters.SearchText));
            FiltersChanged?.Invoke(newFilters);
        }

        private void DisableShortcutsInput() =>
            inputBlock.Disable(InputMapComponent.Kind.Shortcuts, InputMapComponent.Kind.InWorldCamera);

        private void RestoreShortcutsInput() =>
            inputBlock.Enable(InputMapComponent.Kind.Shortcuts, InputMapComponent.Kind.InWorldCamera);
    }
}
