using Cysharp.Threading.Tasks;
using DCL.Browser;
using DCL.Diagnostics;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Profiles;
using DCL.Profiles.Self;
using DCL.UI.UpgradeGuestAccountPopup;
using DCL.Web3;
using DCL.Web3.Identities;
using MVC;
using System;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using Utility;

namespace DCL.UI.ProfileNames
{
    public class ProfileNameEditorController : ControllerBase<ProfileNameEditorView>
    {
        private readonly UnityAppWebBrowser webBrowser;
        private readonly IShopOpener shopOpener;
        private readonly SelfProfile selfProfile;
        private readonly INftNamesProvider nftNamesProvider;
        private readonly IDecentralandUrlsSource decentralandUrlsSource;
        private readonly ProfileChangesBus profileChangesBus;
        private readonly IMVCManager mvcManager;
        private readonly IWeb3IdentityCache identityCache;
        private readonly List<TMP_Dropdown.OptionData> dropdownOptions = new ();
        private UniTaskCompletionSource? lifeCycleTask;
        private CancellationTokenSource? saveCancellationToken;
        private CancellationTokenSource? setupCancellationToken;

        public override CanvasOrdering.SortingLayer Layer => CanvasOrdering.SortingLayer.Popup;

        public event Action? NameChanged;
        public event Action? NameClaimRequested;

        public ProfileNameEditorController(ViewFactoryMethod viewFactory,
            UnityAppWebBrowser webBrowser,
            IShopOpener shopOpener,
            SelfProfile selfProfile,
            INftNamesProvider nftNamesProvider,
            IDecentralandUrlsSource decentralandUrlsSource,
            ProfileChangesBus profileChangesBus,
            IMVCManager mvcManager,
            IWeb3IdentityCache identityCache) : base(viewFactory)
        {
            this.webBrowser = webBrowser;
            this.shopOpener = shopOpener;
            this.selfProfile = selfProfile;
            this.nftNamesProvider = nftNamesProvider;
            this.decentralandUrlsSource = decentralandUrlsSource;
            this.profileChangesBus = profileChangesBus;
            this.mvcManager = mvcManager;
            this.identityCache = identityCache;
        }

        protected override UniTask WaitForCloseIntentAsync(CancellationToken ct)
        {
            lifeCycleTask = new UniTaskCompletionSource();
            return lifeCycleTask.Task.AttachExternalCancellation(ct);
        }

        protected override void OnViewInstantiated()
        {
            base.OnViewInstantiated();

            ProfileNameEditorView.NonClaimedNameConfig nonClaimedConfig = viewInstance!.NonClaimedNameContainer;
            Initialize(nonClaimedConfig);

            ProfileNameEditorView.ClaimedNameConfig claimedConfig = viewInstance.ClaimedNameContainer;
            Initialize(claimedConfig.NonClaimedNameTabConfig);

            claimedConfig.ClaimedNameTabHeader.Select();
            claimedConfig.NonClaimedNameTabHeader.Deselect();

            claimedConfig.ClaimedNameTabHeader.SelectButton.onClick.AddListener(() =>
            {
                claimedConfig.ClaimedNameTabHeader.Select();
                claimedConfig.NonClaimedNameTabHeader.Deselect();
            });

            claimedConfig.NonClaimedNameTabHeader.SelectButton.onClick.AddListener(() =>
            {
                claimedConfig.ClaimedNameTabHeader.Deselect();
                claimedConfig.NonClaimedNameTabHeader.Select();
            });

            claimedConfig.cancelButton.onClick.AddListener(Close);
            claimedConfig.saveButton.onClick.AddListener(() => Save(claimedConfig));

            claimedConfig.claimedNameDropdown.onValueChanged.AddListener(i =>
            {
                claimedConfig.dropdownVerifiedIcon.SetActive(i != -1);
                claimedConfig.saveButtonInteractable = i != -1;
            });

            claimedConfig.clickeableLink.OnLinkClicked += url => webBrowser.OpenUrlMainThreadOnly(url);

            viewInstance.OverlayCloseButton.onClick.AddListener(Close);

            return;

            void Initialize(ProfileNameEditorView.NonClaimedNameConfig config)
            {
                config.cancelButton.onClick.AddListener(Close);
                config.saveButton.onClick.AddListener(() => Save(config));
                config.claimNameButton.onClick.AddListener(ClaimNewName);
                config.nameInputField.InputValueChanged += isValidName => { config.saveButtonInteractable = isValidName; };
            }
        }

        protected override void OnBeforeViewShow()
        {
            base.OnBeforeViewShow();

            setupCancellationToken = setupCancellationToken.SafeRestart();
            SetUpAsync(setupCancellationToken.Token).Forget();
            return;

            async UniTaskVoid SetUpAsync(CancellationToken ct)
            {
                ProfileNameEditorView.ClaimedNameConfig claimedConfig = viewInstance!.ClaimedNameContainer;
                claimedConfig.claimedNameDropdown.ClearOptions();
                claimedConfig.claimedNameDropdown.value = -1;
                claimedConfig.dropdownVerifiedIcon.SetActive(false);
                claimedConfig.saveButtonInteractable = false;
                claimedConfig.saveLoading.SetActive(false);
                claimedConfig.NonClaimedNameTabConfig.saveButtonInteractable = false;
                claimedConfig.dropdownLoadingSpinner.SetActive(true);
                claimedConfig.claimedNameDropdown.gameObject.SetActive(false);

                ProfileNameEditorView.NonClaimedNameConfig nonClaimedConfig = viewInstance!.NonClaimedNameContainer;
                nonClaimedConfig.saveButtonInteractable = false;
                nonClaimedConfig.saveLoading.SetActive(false);

                ProfileReadResult read = await selfProfile.ProfileAsync(ct);

                if (!read.IsOk(out Profile? profile))
                {
                    claimedConfig.dropdownLoadingSpinner.SetActive(false);

                    if (read.IsError(out ProfileReadError error) && error is not (ProfileReadError.Cancelled or ProfileReadError.FetchFailed))
                        ReportHub.LogError(ReportCategory.PROFILE, $"Name editor cannot open: own profile read failed ({error})");

                    // Nothing in the editor works without the profile.
                    if (!read.IsCancelled)
                        Close();

                    return;
                }

                using INftNamesProvider.PaginatedNamesResponse names = await nftNamesProvider.GetAsync(new Web3Address(profile.UserId), 1, 100, ct);

                nonClaimedConfig.root.SetActive(names.TotalAmount <= 0);
                claimedConfig.NonClaimedNameTabConfig.root.SetActive(names.TotalAmount > 0);
                claimedConfig.dropdownLoadingSpinner.SetActive(false);
                claimedConfig.claimedNameDropdown.gameObject.SetActive(true);

                if (names.TotalAmount > 0)
                    SetUpClaimed(claimedConfig, profile, names);
                else
                    SetUpNonClaimed(nonClaimedConfig, profile);
            }

            void SetUpClaimed(ProfileNameEditorView.ClaimedNameConfig config, Profile profile, INftNamesProvider.PaginatedNamesResponse names)
            {
                SetUpNonClaimed(config.NonClaimedNameTabConfig, profile);

                // This provokes an undesired change in the tab navigation. Just keep the last state..
                // if (profile.HasClaimedName)
                // {
                //     config.ClaimedNameTabHeader.Select();
                //     config.NonClaimedNameTabHeader.Deselect();
                // }
                // else
                // {
                //     config.ClaimedNameTabHeader.Deselect();
                //     config.NonClaimedNameTabHeader.Select();
                // }

                dropdownOptions.Clear();

                foreach (string name in names.Names)
                    dropdownOptions.Add(new TMP_Dropdown.OptionData(name));

                config.claimedNameDropdown.options = dropdownOptions;

                // An unclaimed display name that matches an owned NFT name is not an equipped name:
                // keep the dropdown unselected so the entry stays selectable (selecting the pre-selected
                // entry never fires onValueChanged, which would leave Save permanently disabled)
                int selectedIndex = profile.HasClaimedName
                    ? config.claimedNameDropdown.options.FindIndex(option => option.text == profile.Name)
                    : -1;

                config.claimedNameDropdown.SetValueWithoutNotify(selectedIndex);
                // Always start as disabled as it makes no sense save your own current name again..
                config.saveButtonInteractable = false;
                config.saveLoading.SetActive(false);
            }

            void SetUpNonClaimed(ProfileNameEditorView.NonClaimedNameConfig config, Profile profile)
            {
                config.userHashLabel.text = $"#{profile.UserId.Value[^4..]}";
                config.saveButtonInteractable = false;
                config.nameInputField.SetValue(profile.HasClaimedName ? string.Empty : profile.Name);
                config.saveLoading.SetActive(false);
            }
        }

        private void ClaimNewName()
        {
            if (identityCache.IsGuest())
            {
                mvcManager.ShowAndForget(UpgradeGuestAccountPopupController.IssueCommand(new UpgradeGuestAccountPopupController.Params(GuestUpgradeTrigger.NameClaim)));
                return;
            }

            if (!shopOpener.TryOpenNames())
                webBrowser.OpenUrlMainThreadOnly(decentralandUrlsSource.Url(DecentralandUrl.MarketplaceClaimName));

            NameClaimRequested?.Invoke();
        }

        private void Save(ProfileNameEditorView.NonClaimedNameConfig config)
        {
            saveCancellationToken = saveCancellationToken.SafeRestart();
            SaveAsync(saveCancellationToken.Token).Forget();
            return;

            async UniTaskVoid SaveAsync(CancellationToken ct)
            {
                config.saveButtonInteractable = false;
                config.saveLoading.SetActive(true);

                if ((await selfProfile.ProfileAsync(ct)).IsOk(out Profile? profile))
                {
                    // Copy so the read profile is not mutated in place
                    Profile newProfile = new ProfileBuilder().From(profile).Build();
                    newProfile.Name = config.nameInputField.Text;
                    newProfile.ClaimedNameColor = null;
                    newProfile.HasClaimedName = false;

                    await DeployNameAsync(newProfile, ct);
                }

                if (ct.IsCancellationRequested)
                    return;

                config.saveButtonInteractable = true;
                config.saveLoading.SetActive(false);

                Close();
            }
        }

        private void Save(ProfileNameEditorView.ClaimedNameConfig config)
        {
            saveCancellationToken = saveCancellationToken.SafeRestart();
            SaveAsync(saveCancellationToken.Token).Forget();
            return;

            async UniTaskVoid SaveAsync(CancellationToken ct)
            {
                config.saveButtonInteractable = false;
                config.saveLoading.SetActive(true);

                if ((await selfProfile.ProfileAsync(ct)).IsOk(out Profile? profile))
                {
                    // Copy so the read profile is not mutated in place
                    Profile newProfile = new ProfileBuilder().From(profile).Build();
                    newProfile.Name = config.claimedNameDropdown.options[config.claimedNameDropdown.value].text;
                    newProfile.HasClaimedName = true;

                    await DeployNameAsync(newProfile, ct);
                }

                if (ct.IsCancellationRequested)
                    return;

                config.saveButtonInteractable = true;
                config.saveLoading.SetActive(false);

                Close();
            }
        }

        private async UniTask DeployNameAsync(Profile newProfile, CancellationToken ct)
        {
            ProfileDeployResult deploy = await selfProfile.DeployProfileAsync(newProfile, ct);

            if (deploy.IsOk(out Profile? updatedProfile))
            {
                NameChanged?.Invoke();
                profileChangesBus.PushUpdate(updatedProfile);
            }
        }

        private void Close() =>
            lifeCycleTask?.TrySetResult();
    }
}
