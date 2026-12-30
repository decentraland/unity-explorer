using Cysharp.Threading.Tasks;
using DCL.AvatarRendering.Emotes;
using DCL.Browser;
using DCL.ChangeRealmPrompt;
using DCL.Clipboard;
using DCL.CrdtEcsBridge.JsModulesImplementation;
using DCL.Diagnostics;
using DCL.ECSComponents;
using DCL.FeatureFlags;
using DCL.UI;
using Utility.Arch;
using DCL.ExternalUrlPrompt;
using DCL.NftPrompt;
using DCL.NotificationsBus;
using DCL.NotificationsBus.NotificationTypes;
using DCL.SceneRuntime.Apis.RestrictedActionsApi;
using DCL.TeleportPrompt;
using DCL.Utilities;
using DCL.WebRequests;
using Decentraland.Kernel.Apis;
using MVC;
using SceneRunner.Scene;
using SceneRuntime.ScenePermissions;
using System;
using System.Threading;
using UnityEngine;
using Utility;

namespace CrdtEcsBridge.RestrictedActions
{
    public class RestrictedActionsAPIImplementation : IRestrictedActionsAPI
    {
        private const uint USER_GESTURE_WINDOW_TICKS = 1;

        private readonly IMVCManager mvcManager;
        private readonly ISceneStateProvider sceneStateProvider;
        private readonly IGlobalWorldActions globalWorldActions;
        private readonly ISceneData sceneData;
        private readonly IJsApiPermissionsProvider permissionsProvider;
        private readonly ISystemClipboard systemClipboard;
        private readonly IExplorerUiActions explorerUiActions;
        private readonly Arch.Core.World sceneWorld;
        private readonly Arch.Core.Entity scenePlayerEntity;

        public RestrictedActionsAPIImplementation(
            IMVCManager mvcManager,
            ISceneStateProvider sceneStateProvider,
            IGlobalWorldActions globalWorldActions,
            ISceneData sceneData,
            IJsApiPermissionsProvider permissionsProvider,
            ISystemClipboard systemClipboard,
            Arch.Core.World sceneWorld,
            Arch.Core.Entity scenePlayerEntity,
            IExplorerUiActions explorerUiActions)
        {
            this.mvcManager = mvcManager;
            this.sceneStateProvider = sceneStateProvider;
            this.globalWorldActions = globalWorldActions;
            this.sceneData = sceneData;
            this.permissionsProvider = permissionsProvider;
            this.systemClipboard = systemClipboard;
            this.sceneWorld = sceneWorld;
            this.scenePlayerEntity = scenePlayerEntity;
            this.explorerUiActions = explorerUiActions;
        }

        public bool TryOpenExternalUrl(string url)
        {
            if (!permissionsProvider.CanOpenExternalUrl())
                return false;

            if (!sceneStateProvider.IsCurrent)
                return false;

            if (ExternalUrlPolicy.IsWebScheme(url) && !SceneUrlPolicy.AllowsExternalLink(url, sceneData.RequestPolicy))
            {
                ReportHub.LogError(ReportCategory.RESTRICTED_ACTIONS, $"OpenExternalUrl: Url '{url}' is not available to the scene");
                return false;
            }

            OpenUrlAsync(url).Forget();
            return true;
        }

        public async UniTask<bool> TryMovePlayerToAsync(Vector3 newRelativePosition, Vector3? cameraTarget, Vector3? avatarTarget, float duration, CancellationToken ct)
        {
            if (!sceneStateProvider.IsCurrent)
                return false;

            Vector3 newAbsolutePosition = sceneData.Geometry.BaseParcelPosition + newRelativePosition;
            Vector3? newAbsoluteCameraTarget = cameraTarget != null ? sceneData.Geometry.BaseParcelPosition + cameraTarget.Value : null;
            Vector3? newAbsoluteAvatarTarget = avatarTarget != null ? sceneData.Geometry.BaseParcelPosition + avatarTarget.Value : null;

            if (!IsPositionValid(newAbsolutePosition) && !sceneData.IsPortableExperience())
            {
                ReportHub.LogError(ReportCategory.RESTRICTED_ACTIONS, "MovePlayerTo: Position is out of scene");
                return false;
            }

            try
            {
                await UniTask.SwitchToMainThread();

                globalWorldActions.RotateCamera(newAbsoluteCameraTarget, newAbsolutePosition);
                return await globalWorldActions.MoveAndRotatePlayerAsync(newAbsolutePosition, newAbsoluteCameraTarget, newAbsoluteAvatarTarget, duration, ct);
            }
            catch (OperationCanceledException) { return false; }
            catch (Exception e)
            {
                ReportHub.LogException(e, new ReportData(ReportCategory.RESTRICTED_ACTIONS, sceneShortInfo: sceneData.SceneShortInfo));
                return false;
            }
        }

        public void TryTeleportTo(TeleportDestination destination)
        {
            if (!sceneStateProvider.IsCurrent)
                return;

            // A realm destination goes through the change-realm consent prompt, carrying the optional parcel.
            destination.Match(
                this,
                static (self, parcel) => self.TeleportAsync(parcel).Forget(),
                static (self, realm) =>
                {
                    if (self.IsRealmAvailable(realm.Realm))
                        self.ChangeRealmAsync(string.Empty, realm.Realm, realm.Parcel).Forget();
                }
            );
        }

        public bool TryChangeRealm(string message, string realm)
        {
            if (!sceneStateProvider.IsCurrent || !IsRealmAvailable(realm))
                return false;

            ChangeRealmAsync(message, realm).Forget();
            return true;
        }

        public void TryTriggerEmote(string predefinedEmote, AvatarEmoteMask mask)
        {
            if (!sceneStateProvider.IsCurrent)
                return;

            if (mask == AvatarEmoteMask.AemFullBody)
                globalWorldActions.TriggerEmote(predefinedEmote, false, mask);
            else
                TriggerMaskedEmoteOnSceneWorld(predefinedEmote, mask);
        }

        public async UniTask<bool> TryTriggerSceneEmoteAsync(string src, bool loop, AvatarEmoteMask mask, CancellationToken ct)
        {
            if (!sceneStateProvider.IsCurrent)
                return false;

            if (!sceneData.SceneContent.TryGetHash(src, out string hash))
                return false;

            try
            {
                await UniTask.SwitchToMainThread();

                var resolved = await globalWorldActions.TriggerSceneEmoteAsync(sceneData, src, hash, loop, mask, ct);

                if (resolved is not var (urn, isLooping))
                    return false;

                if (mask == AvatarEmoteMask.AemFullBody)
                    globalWorldActions.TriggerEmote(urn, isLooping, mask);
                else
                    TriggerMaskedEmoteOnSceneWorld(urn, mask);
            }
            catch (OperationCanceledException) { return false; }
            catch (Exception e)
            {
                ReportHub.LogException(e, new ReportData(ReportCategory.EMOTE, sceneShortInfo: sceneData.SceneShortInfo));
                return false;
            }

            return true;
        }

        public bool TryStopEmote()
        {
            if (!sceneStateProvider.IsCurrent)
                return false;

            // Stop full-body emote on global world
            globalWorldActions.StopEmote();

            // Stop masked emote on this scene's world
            if (sceneWorld.TryGet(scenePlayerEntity, out CharacterMaskedEmoteComponent masked))
            {
                masked.StopEmote = true;
                masked.EmoteUrn = default; // Permanent stop — don't replay on re-entry
                sceneWorld.Set(scenePlayerEntity, masked);
            }

            return true;
        }

        private void TriggerMaskedEmoteOnSceneWorld(CommunicationData.URLHelpers.URN urn, AvatarEmoteMask mask)
        {
            // Ensure the scene player entity has the masked emote component
            sceneWorld.AddOrGet(scenePlayerEntity, new CharacterMaskedEmoteComponent());

            // Create the intent on the scene world's player entity — SceneMaskedEmoteSystem will consume it
            sceneWorld.AddOrSet(scenePlayerEntity, new CharacterEmoteIntent
            {
                EmoteId = urn,
                Spatial = true,
                TriggerSource = TriggerSource.Scene,
                Mask = mask,
            });
        }

        public bool TryOpenNftDialog(string urn)
        {
            if (!sceneStateProvider.IsCurrent)
                return false;

            if (!NftUtils.TryParseUrn(urn, out string chain, out string contractAddress, out string tokenId))
            {
                ReportHub.LogError(ReportCategory.RESTRICTED_ACTIONS, $"OpenNftDialog: Urn '{urn}' is not valid");
                return false;
            }

            OpenNftDialogAsync(chain, contractAddress, tokenId).Forget();
            return true;
        }

        public async UniTask<OpenExplorerUiResult> TryOpenExplorerUiAsync(ExplorerUi ui, uint requestId, string itemUrn, CancellationToken ct)
        {
            // Every rejection below returns before the first await, so only an accepted request pays for
            // the hop to the main thread.
            if (!sceneStateProvider.IsCurrent)
                return OpenExplorerUiResult.RejectedNotCurrentScene;

            // Accept only calls made within USER_GESTURE_WINDOW_TICKS of the last recorded pointer gesture.
            // The "== 0" guard is not redundant: 0 means "no input was ever recorded".
            uint lastUserInputTick = sceneStateProvider.LastUserInputTick;

            if (lastUserInputTick == 0 || lastUserInputTick + USER_GESTURE_WINDOW_TICKS < sceneStateProvider.TickNumber)
            {
                ReportHub.LogWarning(ReportCategory.RESTRICTED_ACTIONS, "OpenExplorerUi: rejected, call did not originate from a recent user gesture");
                return OpenExplorerUiResult.RejectedNoUserGesture;
            }

            if (ui == ExplorerUi.EuItemPurchase)
            {
                // A purchase is offered only by the scene the player stands in, never by an experience that
                // travels with them.
                if (sceneData.IsPortableExperience())
                {
                    ReportHub.LogWarning(ReportCategory.RESTRICTED_ACTIONS, "OpenExplorerUi: rejected, a portable experience cannot offer item purchases");
                    return OpenExplorerUiResult.RejectedFeatureDisabled;
                }

                return await explorerUiActions.OpenItemPurchaseAsync(itemUrn, requestId, ct);
            }

            if (!TryMapExplorerUi(ui, out ExploreSections section, out FeatureId? gatingFeature))
            {
                ReportHub.LogWarning(ReportCategory.RESTRICTED_ACTIONS, $"OpenExplorerUi: unsupported ui value '{ui}'");
                return OpenExplorerUiResult.RejectedFeatureDisabled;
            }

            if (gatingFeature.HasValue && !FeaturesRegistry.Instance.IsEnabled(gatingFeature.Value))
            {
                ReportHub.Log(ReportCategory.RESTRICTED_ACTIONS, $"OpenExplorerUi: feature '{gatingFeature.Value}' is disabled");
                return OpenExplorerUiResult.RejectedFeatureDisabled;
            }

            return await explorerUiActions.OpenSectionAsync(ui, section, requestId, ct);
        }

        public void Dispose() { }

        public void TryCopyToClipboard(string text)
        {
            if (!sceneStateProvider.IsCurrent)
                return;

            CopyToClipboardAsync(text).Forget();
        }

        private async UniTask OpenUrlAsync(string url)
        {
            await UniTask.SwitchToMainThread();
            await mvcManager.ShowAsync(ExternalUrlPromptController.IssueCommand(new ExternalUrlPromptController.Params(url)));
        }

        private bool IsPositionValid(Vector3 floorPosition)
        {
            // Avoid teleporting below ground level
            floorPosition.y = Mathf.Max(floorPosition.y, 0);

            var parcelToCheck = floorPosition.ToParcel();

            foreach (Vector2Int sceneParcel in sceneData.Parcels)
            {
                if (sceneParcel == parcelToCheck)
                    return true;
            }

            return false;
        }

        private async UniTask TeleportAsync(Vector2Int coords)
        {
            await UniTask.SwitchToMainThread();
            await mvcManager.ShowAsync(TeleportPromptController.IssueCommand(new TeleportPromptController.Params(coords)));
        }

        /// <summary>
        ///     World names and realm aliases never contain a colon, so a realm that does is an address.
        /// </summary>
        private bool IsRealmAvailable(string realm)
        {
            if (realm.IndexOf(':') < 0 || SceneUrlPolicy.AllowsWebRequest(realm, sceneData.RequestPolicy))
                return true;

            ReportHub.LogError(ReportCategory.RESTRICTED_ACTIONS, $"ChangeRealm: Realm '{realm}' is not available to the scene");
            return false;
        }

        private async UniTask ChangeRealmAsync(string message, string realm, Vector2Int? position = null)
        {
            await UniTask.SwitchToMainThread();
            await mvcManager.ShowAsync(ChangeRealmPromptController.IssueCommand(new ChangeRealmPromptController.Params(message, realm, position)));
        }

        private async UniTask OpenNftDialogAsync(string chain, string contractAddress, string tokenId)
        {
            await UniTask.SwitchToMainThread();
            await mvcManager.ShowAsync(NftPromptController.IssueCommand(new NftPromptController.Params(chain, contractAddress, tokenId)));
        }

        private async UniTask CopyToClipboardAsync(string text)
        {
            await UniTask.SwitchToMainThread();
            systemClipboard.Set(text);

            // Raised on every write so a clipboard change driven by the scene, instead of by the user, is never
            // silent: whatever the user had copied is gone and pasting now yields scene-controlled text. A scene
            // can write on every tick, so the type is collapsible — the toast never queues more than one deep.
            NotificationsBusController.Instance.AddNotification(new SceneClipboardWriteNotification());
        }

        /// <summary>
        ///     Maps a protocol <see cref="ExplorerUi" /> value to its explore panel section and, when the
        ///     section is behind a synchronous feature flag, the <see cref="FeatureId" /> that gates it.
        ///     Returns false for unknown values, and for the item purchase modal, which is not a section.
        /// </summary>
        private static bool TryMapExplorerUi(ExplorerUi ui, out ExploreSections section, out FeatureId? gatingFeature)
        {
            switch (ui)
            {
                case ExplorerUi.EuMap:
                    section = ExploreSections.Navmap;
                    gatingFeature = null;
                    return true;
                case ExplorerUi.EuSettings:
                    section = ExploreSections.Settings;
                    gatingFeature = null;
                    return true;
                case ExplorerUi.EuBackpack:
                    section = ExploreSections.Backpack;
                    gatingFeature = null;
                    return true;
                case ExplorerUi.EuCameraReel:
                    section = ExploreSections.CameraReel;
                    gatingFeature = FeatureId.CameraReel;
                    return true;
                case ExplorerUi.EuCommunities:
                    section = ExploreSections.Communities;
                    // FeatureId.Communities is never populated in FeaturesRegistry (its state is
                    // identity-dependent), so the gate lives in the IExplorerUiActions implementation,
                    // which can reach CommunitiesFeatureAccess.
                    gatingFeature = null;
                    return true;
                case ExplorerUi.EuPlaces:
                    section = ExploreSections.Places;
                    gatingFeature = FeatureId.Discover;
                    return true;
                case ExplorerUi.EuEvents:
                    section = ExploreSections.Events;
                    gatingFeature = FeatureId.Discover;
                    return true;
                case ExplorerUi.EuShop:
                case ExplorerUi.EuShopNames:
                    section = ExploreSections.Shop;
                    gatingFeature = FeatureId.InGameShop;
                    return true;
                default:
                    section = default(ExploreSections);
                    gatingFeature = null;
                    return false;
            }
        }
    }
}
