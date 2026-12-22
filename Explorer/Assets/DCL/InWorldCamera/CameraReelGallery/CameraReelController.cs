using Cysharp.Threading.Tasks;
using DCL.Input;
using DCL.InWorldCamera.CameraReelStorageService;
using DCL.InWorldCamera.CameraReelStorageService.Schemas;
using DCL.InWorldCamera.PhotoDetail;
using DCL.UI;
using DCL.Web3.Identities;
using DG.Tweening;
using MVC;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Utility;

namespace DCL.InWorldCamera.CameraReelGallery
{
    public class CameraReelController : IHostableSection, IDisposable
    {
        // The modal host is narrower than the explore panel's slot: one column fewer, the thumbnails shrunk so the
        // row still fills the width
        private const int COMPACT_GRID_COLUMNS = 5;
        private const int COMPACT_THUMBNAIL_WIDTH = 292;
        private const int COMPACT_THUMBNAIL_HEIGHT = 219;
        private const string STORAGE_FULL_TOAST_FORMAT = "Your Gallery is full: {0}/{0}. Please download/delete some photos to restore Camera access.";

        // Without a positive limit there is no gallery size to show
        private const string STORAGE_FULL_TOAST_NO_LIMIT = "Your Gallery is full. Please download/delete some photos to restore Camera access.";

        public event Action? Activated;
        public readonly CameraReelGalleryController CameraReelGalleryController;

        private readonly CameraReelView view;
        private readonly RectTransform homeHost;

        // The delete confirmation is authored beside the view, over the whole explore panel, rather than inside it
        private readonly RectTransform deleteModal;
        private readonly Transform deleteModalHome;
        private readonly int deleteModalHomeIndex;
        private readonly ICameraReelStorageService cameraReelStorageService;
        private readonly IWeb3IdentityCache web3IdentityCache;
        private readonly IMVCManager mvcManager;
        private readonly ICursor cursor;
        private readonly GalleryEventBus galleryEventBus;

        private CancellationTokenSource showCancellationTokenSource = new ();
        private bool isSectionActivated;

        public RectTransform? CurrentHost => view.transform.parent as RectTransform;

        public bool IsAtHome => CurrentHost == homeHost;

        public CameraReelController(
            CameraReelView view,
            CameraReelGalleryController cameraReelGalleryController,
            ICameraReelStorageService cameraReelStorageService,
            IWeb3IdentityCache web3IdentityCache,
            IMVCManager mvcManager,
            ICursor cursor,
            GalleryEventBus galleryEventBus,
            string storageProgressBarLabelText)
        {
            this.view = view;
            this.cameraReelStorageService = cameraReelStorageService;
            this.web3IdentityCache = web3IdentityCache;
            this.CameraReelGalleryController = cameraReelGalleryController;
            this.mvcManager = mvcManager;
            this.cursor = cursor;
            this.galleryEventBus = galleryEventBus;

            homeHost = view.transform.parent.GetComponent<RectTransform>();
            deleteModal = (RectTransform)view.CameraReelGalleryView.deleteReelModal.transform;
            deleteModalHome = deleteModal.parent;
            deleteModalHomeIndex = deleteModal.GetSiblingIndex();

            this.view.MouseEnter += StorageFullIconEnter;
            this.view.MouseExit += StorageFullIconExit;
            this.CameraReelGalleryController.ThumbnailClicked += ThumbnailClicked;
            this.CameraReelGalleryController.StorageUpdated += SetStorageStatus;
            this.view.goToCameraButton.onClick.AddListener(OnGoToCameraButtonClicked);

            view.storageProgressBar.SetLabelString(storageProgressBarLabelText);
        }

        private void OnGoToCameraButtonClicked()
        {
            //TODO (Lorenzo): Close gallery and open camera
        }

        private void ThumbnailClicked(List<CameraReelResponseCompact> reels, int index, 
            Action<CameraReelResponseCompact> reelDeleteIntention, Action<CameraReelResponseCompact> reelListRefreshIntention) =>
            mvcManager.ShowAsync(PhotoDetailController.IssueCommand(new PhotoDetailParameter(reels, index, 
                false, PhotoDetailParameter.CallerContext.CameraReel, reelDeleteIntention, 
                reelListRefreshIntention, galleryEventBus)));

        private void StorageFullIconEnter() =>
            view.storageFullToast.DOFade(1f, view.storageFullToastFadeTime);

        private void StorageFullIconExit() =>
            view.storageFullToast.DOFade(0f, view.storageFullToastFadeTime);

        private async UniTask ShowAsync(CancellationToken ct)
        {
            view.CameraReelGalleryView.gameObject.SetActive(false);

            IWeb3Identity? identity = web3IdentityCache.Identity;

            if (identity == null) return;

            CameraReelStorageStatus storageStatus = await cameraReelStorageService.GetUserGalleryStorageInfoAsync(identity.Address, ct);
            SetStorageStatus(storageStatus);

            await CameraReelGalleryController.ShowWalletGalleryAsync(identity.Address, ct, storageStatus);
        }

        private void SetStorageStatus(CameraReelStorageStatus storageStatus)
        {
            view.storageProgressBar.SetPercentageValue(storageStatus.ScreenshotsAmount * 1.0f / storageStatus.MaxScreenshots * 100, 0 , storageStatus.MaxScreenshots);
            view.storageFullIcon.SetActive(!storageStatus.HasFreeSpace);

            if (view.storageFullToastText != null)
                view.storageFullToastText.text = StorageFullToastText(storageStatus.MaxScreenshots);

            if (storageStatus.ScreenshotsAmount == 0)
                view.emptyState.SetActive(true);

            view.CameraReelGalleryView.gameObject.SetActive(storageStatus.ScreenshotsAmount > 0);
        }

        internal static string StorageFullToastText(int maxScreenshots) =>
            maxScreenshots > 0 ? string.Format(STORAGE_FULL_TOAST_FORMAT, maxScreenshots) : STORAGE_FULL_TOAST_NO_LIMIT;

        public void Activate()
        {
            isSectionActivated = true;
            showCancellationTokenSource = showCancellationTokenSource.SafeRestart();
            view.gameObject.SetActive(true);
            cursor.Unlock();
            ShowAsync(showCancellationTokenSource.Token).SuppressCancellationThrow().Forget();

            Activated?.Invoke();
        }

        public void Deactivate()
        {
            isSectionActivated = false;
            view.gameObject.SetActive(false);
            showCancellationTokenSource.SafeCancelAndDispose();
        }

        public void Animate(int triggerId)
        {
            view.panelAnimator.SetTrigger(triggerId);
            view.headerAnimator.SetTrigger(triggerId);
        }

        public void ResetAnimator()
        {
            view.panelAnimator.Rebind();
            view.headerAnimator.Rebind();
            view.panelAnimator.Update(0);
            view.headerAnimator.Update(0);
        }

        // The slot rather than the view, which may sit under another host at the time.
        public RectTransform GetRectTransform() =>
            homeHost;

        public void AttachTo(RectTransform host)
        {
            var viewRect = (RectTransform)view.transform;

            // The previous host may still be showing the view, so it is deactivated there first; that clears the
            // rows, so the next show lays them out for the new host.
            if (isSectionActivated && viewRect.parent != host)
                Deactivate();

            if (!SectionHosting.MoveUnder(viewRect, host)) return;

            // The delete confirmation follows the view: stretched over the host, above the view, so it shows and takes
            // the clicks wherever the section is shown
            if (host == homeHost)
            {
                deleteModal.SetParent(deleteModalHome, false);
                deleteModal.SetSiblingIndex(deleteModalHomeIndex);
                CameraReelGalleryController.RestoreGridLayout();
            }
            else
            {
                deleteModal.SetParent(host, false);
                deleteModal.SetAsLastSibling();
                CameraReelGalleryController.SetGridLayout(COMPACT_GRID_COLUMNS, COMPACT_THUMBNAIL_WIDTH, COMPACT_THUMBNAIL_HEIGHT);
            }
        }

        public void AttachToHome() =>
            AttachTo(homeHost);

        public void Dispose()
        {
            view.MouseEnter -= StorageFullIconEnter;
            view.MouseExit -= StorageFullIconExit;
            CameraReelGalleryController.Dispose();
            view.goToCameraButton.onClick.RemoveAllListeners();
        }
    }
}
