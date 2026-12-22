using Cysharp.Threading.Tasks;
using MVC.PopupsController.PopupCloser;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MVC.Tests
{
    public class MVCManagerShould
    {
        private IWindowsStackManager windowsStackManager = null!;
        private MVCManager mvcManager = null!;
        private IPopupCloserView popupCloserView = null!;
        private List<IController> showed = null!;
        private List<IController> closed = null!;

        [SetUp]
        public void Setup()
        {
            windowsStackManager = Substitute.For<IWindowsStackManager>();
            windowsStackManager.PushFullscreen(Arg.Any<IController>()).Returns(new FullscreenPushInfo(new List<(IController, int)>(), new CanvasOrdering(), new UniTaskCompletionSource()));
            windowsStackManager.PushOverlay(Arg.Any<IController>()).Returns(new OverlayPushInfo(new List<(IController, int)>(), null, new CanvasOrdering()));
            popupCloserView = Substitute.For<IPopupCloserView>();
            mvcManager = new MVCManager(windowsStackManager, new CancellationTokenSource(), popupCloserView);

            showed = new List<IController>();
            closed = new List<IController>();

            mvcManager.OnViewShowed += showed.Add;
            mvcManager.OnViewClosed += closed.Add;
        }

        // The controllers are NSubstitute proxies built for both interfaces, so the cross-interface cast is
        // valid at runtime even though no declared type inherits from both.
        private static IReshowController<TestInputData> AsReshow(IController<ITestView, TestInputData> controller)
        {
            // ReSharper disable once SuspiciousTypeConversion.Global
            return (IReshowController<TestInputData>)controller;
        }

        [Test]
        public void RegisterController()
        {
            // Arrange
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();

            // Act
            mvcManager.RegisterController(controller);

            // Assert
            Assert.AreEqual(1, mvcManager.Controllers.Count);
        }

        [Test]
        public void RegisterControllerThrowsExceptionWhenSameControllerIsAddedTwice()
        {
            // Arrange
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();

            // Act
            mvcManager.RegisterController(controller);

            // Assert
            Assert.Throws<ArgumentException>(() => mvcManager.RegisterController(controller));
        }

        [Test]
        public async Task ReshowFullscreenControllerWhenAlreadyVisible()
        {
            // Arrange
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>, IReshowController<TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);
            controller.State.Returns(ControllerState.ViewFocused);
            windowsStackManager.CurrentFullscreenController.Returns(controller);

            IController popup = Substitute.For<IController>();
            var popups = new List<(IController, int)> { (popup, 2) };
            windowsStackManager.GetNonPersistentControllersInfo().Returns(new NonPersistentControllersInfo(popups, controller, null));

            mvcManager.RegisterController(controller);
            var input = new TestInputData();

            // Act
            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>(input));

            // Assert
            AsReshow(controller).Received(1).OnReshowWhileVisible(input);
            windowsStackManager.Received(1).PopPopup(popup);
            await popupCloserView.Received().HideAsync(Arg.Any<CancellationToken>());
            windowsStackManager.DidNotReceive().PushFullscreen(Arg.Any<IController>());
            Assert.AreEqual(0, popups.Count);
        }

        [Test]
        public async Task SilentlyReturnWhenVisibleControllerIsNotReshowable()
        {
            // Arrange
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);
            controller.State.Returns(ControllerState.ViewFocused);
            windowsStackManager.CurrentFullscreenController.Returns(controller);

            mvcManager.RegisterController(controller);

            // Act
            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>(new TestInputData()));

            // Assert
            windowsStackManager.DidNotReceive().PopPopup(Arg.Any<IController>());
            windowsStackManager.DidNotReceive().PushFullscreen(Arg.Any<IController>());
            await controller.DidNotReceive().LaunchViewLifeCycleAsync(Arg.Any<CanvasOrdering>(), Arg.Any<TestInputData>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task NotReshowWhenControllerIsNotCurrentFullscreen()
        {
            // Arrange
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>, IReshowController<TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);
            controller.State.Returns(ControllerState.ViewFocused);
            windowsStackManager.CurrentFullscreenController.Returns(Substitute.For<IController>());

            mvcManager.RegisterController(controller);

            // Act
            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>(new TestInputData()));

            // Assert
            AsReshow(controller).DidNotReceive().OnReshowWhileVisible(Arg.Any<TestInputData>());
            windowsStackManager.DidNotReceive().PopPopup(Arg.Any<IController>());
        }

        [Test]
        [TestCase(ControllerState.ViewShowing)]
        [TestCase(ControllerState.ViewHiding)]
        public async Task NotReshowWhileTransitioning(ControllerState state)
        {
            // Arrange
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>, IReshowController<TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);
            controller.State.Returns(state);
            windowsStackManager.CurrentFullscreenController.Returns(controller);

            mvcManager.RegisterController(controller);

            // Act
            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>(new TestInputData()));

            // Assert
            AsReshow(controller).DidNotReceive().OnReshowWhileVisible(Arg.Any<TestInputData>());
            windowsStackManager.DidNotReceive().PopPopup(Arg.Any<IController>());
        }

        [Test]
        [TestCase(ControllerState.ViewFocused)]
        [TestCase(ControllerState.ViewBlurred)]
        public async Task ReshowPopupControllerAndCloseThePopupsAboveIt(ControllerState state)
        {
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>, IReshowController<TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Popup);
            controller.State.Returns(state);

            IController below = Substitute.For<IController>();
            IController above = Substitute.For<IController>();
            var popups = new List<(IController, int)> { (below, 2), (controller, 4), (above, 6) };
            var closerOrdering = new CanvasOrdering(CanvasOrdering.SortingLayer.Popup, 3);
            windowsStackManager.PopPopup(above).Returns(new PopupPopInfo(closerOrdering, controller));
            windowsStackManager.GetNonPersistentControllersInfo().Returns(new NonPersistentControllersInfo(popups, null, null));

            mvcManager.RegisterController(controller);
            var input = new TestInputData();

            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>(input));

            Received.InOrder(() =>
            {
                windowsStackManager.PopPopup(above);
                popupCloserView.SetDrawOrder(closerOrdering);
                controller.Focus();
                AsReshow(controller).OnReshowWhileVisible(input);
            });

            windowsStackManager.DidNotReceive().PopPopup(below);
            windowsStackManager.DidNotReceive().PopPopup(controller);
            windowsStackManager.DidNotReceive().PushPopup(Arg.Any<IController>());
        }

        [Test]
        public async Task NotReshowPopupControllerThatIsNotInTheStack()
        {
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>, IReshowController<TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Popup);
            controller.State.Returns(ControllerState.ViewFocused);

            IController other = Substitute.For<IController>();
            windowsStackManager.GetNonPersistentControllersInfo().Returns(new NonPersistentControllersInfo(new List<(IController, int)> { (other, 2) }, null, null));

            mvcManager.RegisterController(controller);

            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>(new TestInputData()));

            AsReshow(controller).DidNotReceive().OnReshowWhileVisible(Arg.Any<TestInputData>());
            windowsStackManager.DidNotReceive().PopPopup(Arg.Any<IController>());
        }

        [Test]
        public async Task SilentlyReturnWhenVisiblePopupControllerIsNotReshowable()
        {
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Popup);
            controller.State.Returns(ControllerState.ViewFocused);

            IController above = Substitute.For<IController>();
            windowsStackManager.GetNonPersistentControllersInfo().Returns(new NonPersistentControllersInfo(new List<(IController, int)> { (controller, 2), (above, 4) }, null, null));

            mvcManager.RegisterController(controller);

            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>(new TestInputData()));

            windowsStackManager.DidNotReceive().PopPopup(Arg.Any<IController>());
            windowsStackManager.DidNotReceive().PushPopup(Arg.Any<IController>());
        }

        [Test]
        public async Task NotRaiseShowEventsOnReshow()
        {
            // Arrange
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>, IReshowController<TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);
            controller.State.Returns(ControllerState.ViewFocused);
            windowsStackManager.CurrentFullscreenController.Returns(controller);
            windowsStackManager.GetNonPersistentControllersInfo().Returns(new NonPersistentControllersInfo(new List<(IController, int)>(), controller, null));

            mvcManager.RegisterController(controller);

            var showedRaised = false;
            var closedRaised = false;
            mvcManager.OnViewShowed += _ => showedRaised = true;
            mvcManager.OnViewClosed += _ => closedRaised = true;

            // Act
            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>(new TestInputData()));

            // Assert
            AsReshow(controller).Received(1).OnReshowWhileVisible(Arg.Any<TestInputData>());
            Assert.IsFalse(showedRaised);
            Assert.IsFalse(closedRaised);
        }

        [Test]
        [TestCase(CanvasOrdering.SortingLayer.Popup)]
        [TestCase(CanvasOrdering.SortingLayer.Fullscreen)]
        [TestCase(CanvasOrdering.SortingLayer.Overlay)]
        [TestCase(CanvasOrdering.SortingLayer.Persistent)]
        public async Task Show(CanvasOrdering.SortingLayer layer)
        {
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();
            controller.Layer.Returns(layer);

            mvcManager.RegisterController(controller);

            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>());

            switch (layer)
            {
                case CanvasOrdering.SortingLayer.Popup:
                    await popupCloserView.Received().ShowAsync(Arg.Any<CancellationToken>());
                    windowsStackManager.Received().PushPopup(controller);
                    break;
                case CanvasOrdering.SortingLayer.Fullscreen:
                    await popupCloserView.DidNotReceive().ShowAsync(Arg.Any<CancellationToken>());
                    windowsStackManager.Received().PushFullscreen(controller);
                    break;
                case CanvasOrdering.SortingLayer.Overlay:
                    await popupCloserView.DidNotReceive().ShowAsync(Arg.Any<CancellationToken>());
                    windowsStackManager.Received().PushOverlay(controller);
                    break;
                case CanvasOrdering.SortingLayer.Persistent:
                    await popupCloserView.DidNotReceive().ShowAsync(Arg.Any<CancellationToken>());
                    windowsStackManager.Received().PushPersistent(controller);
                    break;
            }
        }

        [Test]
        public async Task RaiseViewClosedWhenTheViewLifeCycleIsCancelled()
        {
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);

            var viewLifeCycle = new UniTaskCompletionSource();

            controller.LaunchViewLifeCycleAsync(Arg.Any<CanvasOrdering>(), Arg.Any<TestInputData>(), Arg.Any<CancellationToken>())
                      .Returns(viewLifeCycle.Task);

            mvcManager.RegisterController(controller);

            UniTask show = mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>());

            viewLifeCycle.TrySetCanceled();

            await show;

            // Guards the test itself: without this the assertion below would also hold for a run that
            // never entered the show path at all.
            Assert.That(showed, Is.EqualTo(new[] { controller }));

            // ShowFullScreenAsync tears the view down in a finally block and pops it off the stack, so a
            // cancelled life cycle still ends with the view hidden. Subscribers are told about every other
            // way it can end, and they have no other signal to pair with OnViewShowed.
            Assert.That(closed, Is.EqualTo(new[] { controller }));
        }

        [Test]
        public async Task RaiseViewClosedOnceWhenTheViewLifeCycleCompletes()
        {
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);

            mvcManager.RegisterController(controller);

            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>());

            // Exact sequences rather than counts: the show path leaves the view hidden the ordinary way
            // too, and the pairing is one to one, so a second OnViewClosed here would be a duplicate.
            Assert.That(showed, Is.EqualTo(new[] { controller }));
            Assert.That(closed, Is.EqualTo(new[] { controller }));
        }

        [Test]
        public void RaiseViewClosedWhenTheViewLifeCycleFails()
        {
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);

            var viewLifeCycle = new UniTaskCompletionSource();

            controller.LaunchViewLifeCycleAsync(Arg.Any<CanvasOrdering>(), Arg.Any<TestInputData>(), Arg.Any<CancellationToken>())
                      .Returns(viewLifeCycle.Task);

            mvcManager.RegisterController(controller);

            UniTask show = mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>());

            viewLifeCycle.TrySetException(new InvalidOperationException());

            // Only cancellation is swallowed, so this one travels out of ShowAsync — and the view is torn
            // down on the way, which is what subscribers are told about.
            Assert.ThrowsAsync<InvalidOperationException>(async () => await show);
            Assert.That(closed, Is.EqualTo(new[] { controller }));
        }

        [Test]
        public async Task CloseAFullscreenViewWhoseEscapeArrivedWhileItWasShowing()
        {
            // Arrange
            var escape = new UniTaskCompletionSource();
            windowsStackManager.PushFullscreen(Arg.Any<IController>()).Returns(new FullscreenPushInfo(new List<(IController, int)>(), new CanvasOrdering(), escape));

            var showAnimation = new UniTaskCompletionSource();
            ITestView view = Substitute.For<ITestView>();
            view.ShowAsync(Arg.Any<CancellationToken>()).Returns(showAnimation.Task);

            var controller = new LifeCycleController(() => view);
            mvcManager.RegisterController(controller);

            UniTask show = mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>());

            // Act
            // Escape lands while the view is still fading in, then the fade finishes
            escape.TrySetResult();
            Assert.That(show.Status, Is.EqualTo(UniTaskStatus.Pending));
            showAnimation.TrySetResult();
            await show;

            // Assert
            // Reproduces the soft lock: closing mid-show used to run OnViewClose first and OnViewShow afterwards, which left
            // the controller focused on a hidden view and its input blocks held forever
            Assert.That(controller.Callbacks, Is.EqualTo(new[] { "Show", "Close" }));
            Assert.That(controller.State, Is.EqualTo(ControllerState.ViewHidden));
            Assert.That(mvcManager.IsShowing<ITestView, TestInputData>(), Is.False);
            windowsStackManager.Received(1).PopFullscreen(controller);
            Assert.That(closed, Is.EqualTo(new[] { controller }));

            // The controller is reusable afterwards
            controller.CloseIntent.TrySetResult();
            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>());
            await view.Received(2).ShowAsync(Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task RaiseNoViewEventsForAControllerThatIsNotHidden()
        {
            IController<ITestView, TestInputData> controller = Substitute.For<IController<ITestView, TestInputData>>();
            controller.Layer.Returns(CanvasOrdering.SortingLayer.Fullscreen);
            controller.State.Returns(ControllerState.ViewFocused);

            mvcManager.RegisterController(controller);

            await mvcManager.ShowAsync(new ShowCommand<ITestView, TestInputData>());

            // ShowAsync returns before showing anything in this case, so there is no session to report
            // either end of.
            Assert.That(showed, Is.Empty);
            Assert.That(closed, Is.Empty);
        }

        private class LifeCycleController : ControllerBase<ITestView, TestInputData>
        {
            public readonly UniTaskCompletionSource CloseIntent = new ();

            public readonly List<string> Callbacks = new ();

            public override CanvasOrdering.SortingLayer Layer => CanvasOrdering.SortingLayer.Fullscreen;

            public LifeCycleController(ViewFactoryMethod viewFactory) : base(viewFactory) { }

            protected override void OnViewShow() =>
                Callbacks.Add("Show");

            protected override void OnViewClose() =>
                Callbacks.Add("Close");

            protected override UniTask WaitForCloseIntentAsync(CancellationToken ct) =>
                CloseIntent.Task;
        }
    }

    public class TestInputData { }

    public interface ITestView : IView { }
}
