using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Utilities.Extensions;
using MVC.PopupsController.PopupCloser;
using System;
using System.Collections.Generic;
using System.Threading;
using Utility;

namespace MVC
{
    public class MVCManager : IMVCManager
    {
        private readonly Dictionary<Type, IController> controllers;
        private readonly IWindowsStackManager windowsStackManager;
        private readonly CancellationTokenSource destructionCancellationTokenSource;
        private readonly CancellationToken destructionToken;
        private readonly IPopupCloserView popupCloser;
        public IReadOnlyDictionary<Type, IController> Controllers => controllers;

        public event Action<IController>? OnViewShowed;
        public event Action<IController>? OnViewClosed;

        public MVCManager(
            IWindowsStackManager windowsStackManager,
            CancellationTokenSource destructionCancellationTokenSource,
            IPopupCloserView popupCloserView)
        {
            this.windowsStackManager = windowsStackManager;
            this.destructionCancellationTokenSource = destructionCancellationTokenSource;
            destructionToken = destructionCancellationTokenSource.Token;

            controllers = new Dictionary<Type, IController>(200);
            popupCloser = popupCloserView;
        }

        public void Dispose()
        {
            foreach (IController controllersValue in controllers.Values)
            {
                // One failing Dispose must not abort disposal of the remaining controllers and the windows stack
                try { controllersValue.Dispose(); }
                catch (Exception e) { ReportHub.LogException(e, ReportCategory.MVC); }
            }

            destructionCancellationTokenSource.SafeCancelAndDispose();
            windowsStackManager.Dispose();
        }

        /// <summary>
        ///     Instead of a builder just expose a method
        ///     to add controller gradually (from different plug-ins).
        ///     It should not be exposed to the interface as the interface is for consumers only
        /// </summary>
        public void RegisterController<TView, TInputData>(IController<TView, TInputData> controller) where TView: IView
        {
            // throw an exception if the same combination of <TView, TInputData> was already added
            controllers.Add(typeof(IController<TView, TInputData>), controller);
        }

        public void SetAllViewsCanvasActive(bool isActive)
        {
            foreach (IController controllersValue in controllers.Values)
                controllersValue.SetViewCanvasActive(isActive);
        }

        public void SetAllViewsCanvasActive(IController except, bool isActive)
        {
            foreach (IController controller in controllers.Values)
                if (controller != except)
                    controller.SetViewCanvasActive(isActive);
                else
                    controller.SetViewCanvasActive(!isActive);
        }

        public bool IsAnyModalViewShowing()
        {
            var info = windowsStackManager.GetNonPersistentControllersInfo();
            return info.PopupControllers.Count > 0 || info.FullscreenController != null;
        }

        public bool IsShowing<TView, TInputData>() where TView: IView =>
            controllers.TryGetValue(typeof(IController<TView, TInputData>), out IController controller)
            && controller.State != ControllerState.ViewHidden;

        public void CloseAllNonPersistentViews(CancellationToken ct = default)
        {
            var info = windowsStackManager.GetNonPersistentControllersInfo();

            // Hide all popups in the stack and clear it
            CloseAllPopups(info.PopupControllers);

            // Hide fullscreen UI if any
            if (info.FullscreenController != null)
                windowsStackManager.PopFullscreen(info.FullscreenController);

            if (info.OverlayController != null)
                windowsStackManager.PopOverlay(info.OverlayController);

            // Hide the popup closer
            popupCloser.HideAsync(ct).Forget();
        }

        public async UniTask ShowAsync<TView, TInputData>(ShowCommand<TView, TInputData> command, CancellationToken ct = default) where TView: IView
        {
            // Find the controller
            IController controller = controllers[typeof(IController<TView, TInputData>)];

            if (controller.State != ControllerState.ViewHidden)
            {
                if (controller is not IReshowController<TInputData> reshowable)
                    return;

                if (windowsStackManager.CurrentFullscreenController == controller
                    && controller.State == ControllerState.ViewFocused)
                {
                    CloseAllPopups(windowsStackManager.GetNonPersistentControllersInfo().PopupControllers);
                    popupCloser.HideAsync(CancellationToken.None).Forget();
                    reshowable.OnReshowWhileVisible(command.InputData);
                }
                else if (controller.Layer == CanvasOrdering.SortingLayer.Popup
                         && controller.State is ControllerState.ViewFocused or ControllerState.ViewBlurred
                         && TryClosePopupsAbove(controller))
                    reshowable.OnReshowWhileVisible(command.InputData);

                return;
            }

            ct = ct.Equals(CancellationToken.None)
                ? destructionToken
                : CancellationTokenSource.CreateLinkedTokenSource(ct, destructionToken).Token;

            try
            {
                OnViewShowed?.Invoke(controller);

                switch (controller.Layer)
                {
                    case CanvasOrdering.SortingLayer.Popup:
                        await ShowPopupAsync(command, controller, ct);
                        break;
                    case CanvasOrdering.SortingLayer.Fullscreen:
                        await ShowFullScreenAsync(command, controller, ct);
                        break;
                    case CanvasOrdering.SortingLayer.Persistent:
                        await ShowPersistentAsync(command, controller, ct);
                        break;
                    case CanvasOrdering.SortingLayer.Overlay:
                        await ShowOverlayAsync(command, controller, ct);
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                // TODO (Vit) : handle revert of command. Proposal - extend WizardCommands interface with Revert method and call it in case of cancellation.
                ReportHub.LogWarning(ReportCategory.MVC, $"ShowAsync was cancelled for {controller.GetType()}");
            }
            finally
            {
                // Raised here so that every OnViewShowed is followed by exactly one OnViewClosed
                OnViewClosed?.Invoke(controller);
            }
        }

        private async UniTask ShowOverlayAsync<TView, TInputData>(ShowCommand<TView, TInputData> command, IController controller, CancellationToken ct)
            where TView: IView
        {
            // Push new fullscreen controller
            OverlayPushInfo overlayPushInfo = windowsStackManager.PushOverlay(controller);

            // Hide all popups in the stack and clear it
            CloseAllPopups(overlayPushInfo.PopupControllers);

            // Hide fullscreen UI if any
            if (overlayPushInfo.FullscreenController != null)
                windowsStackManager.PopFullscreen(overlayPushInfo.FullscreenController);

            // Hide the popup closer
            await popupCloser.HideAsync(ct);

            try
            {
                await UniTask.WhenAny(command.Execute(controller, overlayPushInfo.ControllerOrdering, ct),
                    windowsStackManager.GetControllerClosure(controller)?.Task ?? UniTask.Never(ct));
            }
            finally
            {
                // Teardown must always finish: None (not ct) so a cancel can't wedge the view, suppressed so it can't throw out of finally before cleanup.
                if (controller.State != ControllerState.ViewHidden)
                    await controller.HideViewAsync(CancellationToken.None).SuppressToResultAsync(ReportCategory.MVC);
            }
        }

        private async UniTask ShowPersistentAsync<TView, TInputData>(ShowCommand<TView, TInputData> command, IController controller, CancellationToken ct)
            where TView: IView
        {
            // Push a new persistent controller
            PersistentPushInfo persistentPushInfo = windowsStackManager.PushPersistent(controller);

            try { await UniTask.WhenAny(command.Execute(controller, persistentPushInfo.ControllerOrdering, ct), windowsStackManager.GetControllerClosure(controller)?.Task ?? UniTask.Never(ct)); }
            finally
            {
                // If an exception occured in the life cycle of the persistent view, we must remove it from the stack
                // Otherwise, it will be in an indefinite state upon calling Focus/Blur

                ReportHub.LogWarning(ReportCategory.MVC, $"Emergency occured in the persistent controller {controller.GetType().Name}\n"
                                                         + "It will be removed from the stack");

                windowsStackManager.RemovePersistent(controller);
            }
        }

        private void CloseAllPopups(List<(IController, int)> popupControllers)
        {
            // Hide all popups in the stack and clear it
            for (int i = popupControllers.Count - 1; i >= 0; i--)
                windowsStackManager.PopPopup(popupControllers[i].Item1);

            popupControllers.Clear();
        }

        private bool TryClosePopupsAbove(IController controller)
        {
            List<(IController, int)> popups = windowsStackManager.GetNonPersistentControllersInfo().PopupControllers;
            var index = -1;

            for (var i = 0; i < popups.Count; i++)
                if (popups[i].Item1 == controller)
                {
                    index = i;
                    break;
                }

            if (index < 0)
                return false;

            PopupPopInfo popInfo = default;

            for (int i = popups.Count - 1; i > index; i--)
                popInfo = windowsStackManager.PopPopup(popups[i].Item1);

            if (popInfo.NewTopMostController == controller)
            {
                popupCloser.SetDrawOrder(popInfo.PopupCloserOrdering);
                controller.Focus();
            }

            return true;
        }

        private async UniTask ShowFullScreenAsync<TView, TInputData>(ShowCommand<TView, TInputData> command, IController controller, CancellationToken ct)
            where TView: IView
        {
            if (windowsStackManager.CurrentFullscreenController == controller)
                return;

            //Hide current fullscreen if any so it's safe to push a new one
            if (windowsStackManager.CurrentFullscreenController != null)
                windowsStackManager.PopFullscreen(windowsStackManager.CurrentFullscreenController);

            // Push new fullscreen controller
            FullscreenPushInfo fullscreenPushInfo = windowsStackManager.PushFullscreen(controller);

            try
            {
                CloseAllPopups(fullscreenPushInfo.PopupControllers);

                await popupCloser.HideAsync(ct);

                await UniTask.WhenAny(command.Execute(controller, fullscreenPushInfo.ControllerOrdering, ct),
                    fullscreenPushInfo.OnClose?.Task ?? UniTask.Never(ct),
                    windowsStackManager.GetControllerClosure(controller)?.Task ?? UniTask.Never(ct));
            }
            finally
            {
                // Teardown must always finish: None (not ct) so a cancel can't wedge the view, suppressed so it can't throw out of finally before cleanup.
                if (controller.State != ControllerState.ViewHidden)
                    await controller.HideViewAsync(CancellationToken.None).SuppressToResultAsync(ReportCategory.MVC);

                windowsStackManager.PopFullscreen(controller);
            }
        }

        private async UniTask ShowPopupAsync<TView, TInputData>(ShowCommand<TView, TInputData> command, IController controller, CancellationToken ct)
            where TView: IView
        {
            PopupPushInfo pushPopupPush = windowsStackManager.PushPopup(controller);

            popupCloser.SetDrawOrder(pushPopupPush.PopupCloserOrdering);

            try
            {
                pushPopupPush.PreviousController?.Blur();

                await UniTask.WhenAny(
                    UniTask.WhenAll(command.Execute(controller, pushPopupPush.ControllerOrdering, ct), popupCloser.ShowAsync(ct)),
                    WaitForPopupCloserClickAsync(controller, ct),
                    pushPopupPush.OnClose?.Task ?? UniTask.Never(ct),
                    windowsStackManager.GetControllerClosure(controller)?.Task ?? UniTask.Never(ct));
            }
            finally
            {
                // Teardown must always finish: None (not ct) so a cancel can't wedge the view, suppressed so it can't throw out of finally before cleanup.
                if (controller.State != ControllerState.ViewHidden)
                    await controller.HideViewAsync(CancellationToken.None).SuppressToResultAsync(ReportCategory.MVC);

                // Pop the stack
                PopupPopInfo popupPopInfo = windowsStackManager.PopPopup(controller, windowsStackManager.GetControllerClosure(controller)?.Task.Status != UniTaskStatus.Succeeded);

                if (popupPopInfo.NewTopMostController != null)
                {
                    popupCloser.SetDrawOrder(popupPopInfo.PopupCloserOrdering);
                    popupPopInfo.NewTopMostController.Focus();
                }
                else
                    await popupCloser.HideAsync(CancellationToken.None);
            }
        }

        private async UniTask WaitForPopupCloserClickAsync(IController currentController, CancellationToken ct)
        {
            do
                await UniTask.WhenAll(popupCloser.CloseButton.OnClickAsync(ct),
                    UniTask.WaitUntil(() => currentController.State == ControllerState.ViewFocused, cancellationToken: ct));
            while (currentController != windowsStackManager.TopMostPopup.controller);
        }
    }
}
