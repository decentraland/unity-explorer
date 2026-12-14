using Cysharp.Threading.Tasks;
using DCL.Places;
using DCL.Shop;
using DCL.UI;
using MVC;
using NSubstitute;
using NUnit.Framework;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DCL.ExplorePanel.Tests
{
    public class ExploreSectionModalControllerShould
    {
        private const string SHOP_ITEM_ID = "0x2222222222222222222222222222222222222222-3";

        private static readonly CanvasOrdering ORDERING = new (CanvasOrdering.SortingLayer.Popup, 0);
        private static readonly Vector2 AUTHORED_PANEL_SIZE = new (1542f, 1000f);

        private GameObject viewObject = null!;
        private InstantModalView view = null!;
        private IHostableSection places = null!;
        private IHostableSection events = null!;
        private IHostableSection shop = null!;
        private IPlacesSectionOpener placesSections = null!;
        private IShopEntryPoint shopEntryPoint = null!;
        private ExploreSectionModalController controller = null!;

        [SetUp]
        public void SetUp()
        {
            viewObject = new GameObject(nameof(ExploreSectionModalControllerShould));
            view = viewObject.AddComponent<InstantModalView>();
            view.Panel = NewRect("Panel");
            view.Panel.sizeDelta = AUTHORED_PANEL_SIZE;
            view.SectionHost = NewRect("SectionHost");
            view.CloseButton = new GameObject("Close").AddComponent<Button>();
            view.CloseButton.transform.SetParent(viewObject.transform, false);

            places = Substitute.For<IHostableSection>();
            events = Substitute.For<IHostableSection>();
            shop = Substitute.For<IHostableSection>();
            placesSections = Substitute.For<IPlacesSectionOpener>();
            shopEntryPoint = Substitute.For<IShopEntryPoint>();

            controller = new ExploreSectionModalController(() => view, new Dictionary<ExploreSections, IHostableSection>
            {
                { ExploreSections.Places, places },
                { ExploreSections.Events, events },
                { ExploreSections.Shop, shop },
            }, placesSections, shopEntryPoint);
        }

        [TearDown]
        public void TearDown()
        {
            controller.Dispose();
            Object.DestroyImmediate(viewObject);
        }

        [Test]
        public async Task HostActivateAndResetTheRequestedSectionOnShow()
        {
            // Act
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Events), CancellationToken.None);

            // Assert
            Received.InOrder(() =>
            {
                events.AttachTo(view.SectionHost);
                events.Activate();
                events.ResetAnimator();
            });

            places.DidNotReceive().AttachTo(Arg.Any<RectTransform>());
            places.DidNotReceive().Activate();

            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        [Test]
        public async Task OpenTheRequestedPlacesSectionOnceThePlacesAreActive()
        {
            // Act
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Places, PlacesSection.RecentlyVisited), CancellationToken.None);

            // Assert
            Received.InOrder(() =>
            {
                places.Activate();
                placesSections.OpenSection(PlacesSection.RecentlyVisited);
            });

            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        [Test]
        public async Task LeaveThePlacesOnTheirDefaultSectionWhenNoneIsRequested()
        {
            // Act
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Places), CancellationToken.None);

            // Assert
            placesSections.DidNotReceive().OpenSection(Arg.Any<PlacesSection>());

            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        [Test]
        public async Task CloseWhenTheFrameButtonIsClicked()
        {
            // Arrange
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Places), CancellationToken.None);
            Assert.That(lifecycle.Status, Is.EqualTo(UniTaskStatus.Pending));

            // Act
            view.CloseButton.onClick.Invoke();

            // Assert
            Assert.That(lifecycle.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            await lifecycle;
        }

        [Test]
        public async Task ReturnTheSectionHomeOnClose()
        {
            // Arrange
            places.CurrentHost.Returns(view.SectionHost);
            await ShowAndRequestCloseAsync(ExploreSections.Places);

            // Act
            await controller.HideViewAsync(CancellationToken.None);

            // Assert
            Received.InOrder(() =>
            {
                places.Deactivate();
                places.AttachToHome();
            });
        }

        [Test]
        public async Task LeaveTheSectionToTheHostThatClaimedItOnClose()
        {
            // Arrange
            places.CurrentHost.Returns(NewRect("ExplorePanelSlot"));
            await ShowAndRequestCloseAsync(ExploreSections.Places);

            // Act
            await controller.HideViewAsync(CancellationToken.None);

            // Assert
            places.DidNotReceive().Deactivate();
            places.DidNotReceive().AttachToHome();
        }

        [Test]
        public async Task DrawTheShopFullWidthLayoutScaledDown()
        {
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Shop), CancellationToken.None);

            Assert.That(view.Panel.sizeDelta, Is.EqualTo(new Vector2(1920f, 1010f)));
            Assert.That(view.Panel.localScale, Is.EqualTo(new Vector3(0.9f, 0.9f, 1f)));

            Received.InOrder(() =>
            {
                shop.AttachTo(view.SectionHost);
                shop.Activate();
            });

            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        [Test]
        public async Task GiveTheAuthoredFrameBackToTheSectionShownAfterTheShop()
        {
            await ShowAndRequestCloseAsync(ExploreSections.Shop);
            await controller.HideViewAsync(CancellationToken.None);

            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Places), CancellationToken.None);

            Assert.That(view.Panel.sizeDelta, Is.EqualTo(AUTHORED_PANEL_SIZE));
            Assert.That(view.Panel.localScale, Is.EqualTo(Vector3.one));

            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        [Test]
        public async Task RequestTheShopSectionAndItemBeforeTheShopIsActivated()
        {
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Shop, shopSection: ShopSection.Names, shopItemId: SHOP_ITEM_ID), CancellationToken.None);

            Received.InOrder(() =>
            {
                shopEntryPoint.RequestSection(ShopSection.Names);
                shopEntryPoint.RequestItem(SHOP_ITEM_ID);
                shop.Activate();
            });

            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        [Test]
        public async Task SwitchToTheSectionRequestedWhileAnotherIsShown()
        {
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Events), CancellationToken.None);
            events.CurrentHost.Returns(view.SectionHost);

            controller.OnReshowWhileVisible(new ExploreSectionModalParameter(ExploreSections.Shop, shopItemId: SHOP_ITEM_ID));

            Received.InOrder(() =>
            {
                events.Deactivate();
                events.AttachToHome();
                shop.AttachTo(view.SectionHost);
                shopEntryPoint.RequestItem(SHOP_ITEM_ID);
                shop.Activate();
            });

            Assert.That(view.Panel.sizeDelta, Is.EqualTo(new Vector2(1920f, 1010f)));

            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        [Test]
        public async Task ReturnTheSectionShownLastHomeOnCloseAfterASwitch()
        {
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Events), CancellationToken.None);
            controller.OnReshowWhileVisible(new ExploreSectionModalParameter(ExploreSections.Shop));
            shop.CurrentHost.Returns(view.SectionHost);
            view.CloseButton.onClick.Invoke();
            await lifecycle;

            await controller.HideViewAsync(CancellationToken.None);

            Received.InOrder(() =>
            {
                shop.Deactivate();
                shop.AttachToHome();
            });
        }

        [Test]
        public async Task ForwardARequestForTheShownSectionWithoutActivatingItAgain()
        {
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(ExploreSections.Shop), CancellationToken.None);

            controller.OnReshowWhileVisible(new ExploreSectionModalParameter(ExploreSections.Shop, shopItemId: SHOP_ITEM_ID));

            shopEntryPoint.Received(1).RequestItem(SHOP_ITEM_ID);
            shop.Received(1).Activate();
            shop.DidNotReceive().Deactivate();

            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        private async UniTask ShowAndRequestCloseAsync(ExploreSections section)
        {
            UniTask lifecycle = controller.LaunchViewLifeCycleAsync(ORDERING, new ExploreSectionModalParameter(section), CancellationToken.None);
            view.CloseButton.onClick.Invoke();
            await lifecycle;
        }

        private RectTransform NewRect(string name)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(viewObject.transform, false);
            return rect;
        }

        // The DOTween fades need the player loop, which the edit mode runner does not tick.
        private class InstantModalView : ExploreSectionModalView
        {
            protected override UniTask PlayShowAnimationAsync(CancellationToken ct) =>
                UniTask.CompletedTask;

            protected override UniTask PlayHideAnimationAsync(CancellationToken ct) =>
                UniTask.CompletedTask;
        }
    }
}
