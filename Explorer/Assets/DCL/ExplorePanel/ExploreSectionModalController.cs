using Cysharp.Threading.Tasks;
using DCL.Places;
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
    public class ExploreSectionModalController : ControllerBase<ExploreSectionModalView, ExploreSectionModalParameter>
    {
        /// <summary>Draws the full-width shop layout smaller so the modal leaves a margin on a 1920x1080 canvas.</summary>
        private const float SHOP_SCALE = 0.9f;

        /// <summary>The shop is laid out for the full-width explore slot, so the modal frames that layout instead of the shared authored frame.</summary>
        private static readonly Vector2 SHOP_LAYOUT_SIZE = new (1920f, 1010f);

        private readonly IReadOnlyDictionary<ExploreSections, IHostableSection> sections;
        private readonly IPlacesSectionOpener placesSections;

        public override CanvasOrdering.SortingLayer Layer => CanvasOrdering.SortingLayer.Popup;

        private IHostableSection section => sections[inputData.Section];

        public ExploreSectionModalController(ViewFactoryMethod viewFactory, IReadOnlyDictionary<ExploreSections, IHostableSection> sections, IPlacesSectionOpener placesSections) : base(viewFactory)
        {
            this.sections = sections;
            this.placesSections = placesSections;
        }

        protected override void OnBeforeViewShow()
        {
            if (inputData.Section == ExploreSections.Shop)
                viewInstance!.SetFrame(SHOP_LAYOUT_SIZE, SHOP_SCALE);
            else
                viewInstance!.ResetFrame();

            section.AttachTo(viewInstance.SectionHost);
        }

        protected override void OnViewShow()
        {
            IHostableSection shown = section;
            shown.Activate();

            // The view may still sit on the OUT frame of its last hide.
            shown.ResetAnimator();

            // Activation resets the places to Browse.
            if (inputData.PlacesSection != null)
                placesSections.OpenSection(inputData.PlacesSection.Value);
        }

        protected override void OnViewClose()
        {
            IHostableSection shown = section;

            // Another host may already have claimed the view back.
            if (shown.CurrentHost != viewInstance!.SectionHost) return;

            shown.Deactivate();
            shown.AttachToHome();
        }

        protected override UniTask WaitForCloseIntentAsync(CancellationToken ct) =>
            viewInstance!.CloseButton.OnClickAsync(ct);
    }

    public readonly struct ExploreSectionModalParameter
    {
        public readonly ExploreSections Section;
        public readonly PlacesSection? PlacesSection;

        public ExploreSectionModalParameter(ExploreSections section, PlacesSection? placesSection = null)
        {
            Section = section;
            PlacesSection = placesSection;
        }
    }
}
