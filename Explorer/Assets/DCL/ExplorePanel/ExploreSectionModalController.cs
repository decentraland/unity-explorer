using Cysharp.Threading.Tasks;
using DCL.Places;
using DCL.Shop;
using DCL.UI;
using MVC;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace DCL.ExplorePanel
{
    /// <summary>
    ///     Shows one explore section on its own over the panel that opened it, borrowing the single view the explore panel hosts.
    /// </summary>
    public class ExploreSectionModalController : ControllerBase<ExploreSectionModalView, ExploreSectionModalParameter>, IReshowController<ExploreSectionModalParameter>
    {
        /// <summary>Draws the full-width shop layout smaller so the modal leaves a margin on a 1920x1080 canvas.</summary>
        private const float SHOP_SCALE = 0.9f;

        /// <summary>The shop is laid out for the full-width explore slot, so the modal frames that layout instead of the shared authored frame.</summary>
        private static readonly Vector2 SHOP_LAYOUT_SIZE = new (1920f, 1010f);

        private readonly IReadOnlyDictionary<ExploreSections, IHostableSection> sections;
        private readonly IPlacesSectionOpener placesSections;
        private readonly IShopEntryPoint shop;

        private ExploreSections shownSection;

        public override CanvasOrdering.SortingLayer Layer => CanvasOrdering.SortingLayer.Popup;

        public ExploreSectionModalController(ViewFactoryMethod viewFactory, IReadOnlyDictionary<ExploreSections, IHostableSection> sections, IPlacesSectionOpener placesSections, IShopEntryPoint shop) : base(viewFactory)
        {
            this.sections = sections;
            this.placesSections = placesSections;
            this.shop = shop;
        }

        public void OnReshowWhileVisible(ExploreSectionModalParameter parameter)
        {
            if (parameter.Section == shownSection)
            {
                RequestShopContent(parameter);
                OpenPlacesSection(parameter);
                return;
            }

            ReturnShownSectionHome();
            Host(parameter.Section);
            Activate(parameter);
        }

        protected override void OnBeforeViewShow() =>
            Host(inputData.Section);

        protected override void OnViewShow() =>
            Activate(inputData);

        protected override void OnViewClose() =>
            ReturnShownSectionHome();

        protected override UniTask WaitForCloseIntentAsync(CancellationToken ct) =>
            viewInstance!.CloseButton.OnClickAsync(ct);

        private void Host(ExploreSections section)
        {
            shownSection = section;

            if (section == ExploreSections.Shop)
                viewInstance!.SetFrame(SHOP_LAYOUT_SIZE, SHOP_SCALE);
            else
                viewInstance!.ResetFrame();

            sections[section].AttachTo(viewInstance.SectionHost);
        }

        private void Activate(in ExploreSectionModalParameter parameter)
        {
            RequestShopContent(parameter);

            IHostableSection shown = sections[parameter.Section];
            shown.Activate();

            // The view may still sit on the OUT frame of its last hide.
            shown.ResetAnimator();

            // Activation resets the places to Browse.
            OpenPlacesSection(parameter);
        }

        private void RequestShopContent(in ExploreSectionModalParameter parameter)
        {
            if (parameter.Section != ExploreSections.Shop)
                return;

            if (parameter.ShopSection != null)
                shop.RequestSection(parameter.ShopSection.Value);

            if (parameter.ShopItemId != null)
                shop.RequestItem(parameter.ShopItemId);
        }

        private void OpenPlacesSection(in ExploreSectionModalParameter parameter)
        {
            if (parameter.PlacesSection != null)
                placesSections.OpenSection(parameter.PlacesSection.Value);
        }

        private void ReturnShownSectionHome()
        {
            IHostableSection shown = sections[shownSection];

            // Another host may already have claimed the view back.
            if (shown.CurrentHost != viewInstance!.SectionHost) return;

            shown.Deactivate();
            shown.AttachToHome();
        }
    }

    public readonly struct ExploreSectionModalParameter
    {
        public readonly ExploreSections Section;
        public readonly PlacesSection? PlacesSection;
        public readonly ShopSection? ShopSection;
        public readonly string? ShopItemId;

        public ExploreSectionModalParameter(ExploreSections section, PlacesSection? placesSection = null, ShopSection? shopSection = null, string? shopItemId = null)
        {
            Section = section;
            PlacesSection = placesSection;
            ShopSection = shopSection;
            ShopItemId = shopItemId;
        }
    }
}
