using Arch.Core;
using Arch.SystemGroups;
using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Profiles;
using DCL.SDKComponents.MediaStream;
using DCL.Utilities.Extensions;
using DCL.WebRequests;
using ECS.Prioritization.Components;
using ECS.StreamableLoading.Cache;
using ECS.StreamableLoading.Cache.Disk;
using ECS.StreamableLoading.Common.Components;
using ECS.StreamableLoading.Common.Systems;
using SceneRunner.Scene;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace ECS.StreamableLoading.Textures
{
    [UpdateInGroup(typeof(StreamableLoadingGroup))]
    [LogCategory(ReportCategory.TEXTURES)]
    public partial class LoadTextureSystem : LoadSystemBase<TextureData, GetTextureIntention>
    {
        private const int AVATAR_TEXTURE_MAX_ATTEMPTS = 6;
        private const int AVATAR_TEXTURE_REQUEST_DELAY_MS = 5000;
        private static readonly HashSet<long> RECOVERABLE_CODES = new () {
            404
        };

        private readonly IWebRequestController webRequestController;
        private readonly IProfileRepository profileRepository;
        private readonly ISceneData? sceneData;
        private readonly bool isConverterLocal;

        /// <param name="sceneData">The scene that requests the textures, or null when the client does</param>
        /// <param name="isConverterLocal">Whether the textures are requested from a media converter served by this machine</param>
        internal LoadTextureSystem(World world, IStreamableCache<TextureData, GetTextureIntention> cache, IWebRequestController webRequestController, IDiskCache<TextureData> diskCache,
            IProfileRepository profileRepository, ISceneData? sceneData, bool isConverterLocal)
            : base(
                world, cache,
                new DiskCacheOptions<TextureData, GetTextureIntention>(diskCache, GetTextureIntention.DiskHashCompute.INSTANCE, "tex")
            )
        {
            this.webRequestController = webRequestController;
            this.profileRepository = profileRepository;
            this.sceneData = sceneData;
            this.isConverterLocal = isConverterLocal;
        }

        protected override async UniTask<StreamableLoadingResult<TextureData>> FlowInternalAsync(GetTextureIntention intention, StreamableLoadingState state, IPartitionComponent partition, CancellationToken ct)
        {
            if (intention.IsVideoTexture) throw new NotSupportedException($"{nameof(LoadTextureSystem)} does not support video textures. They should be handled by {nameof(MediaFactory)} synchronously");

            Texture2D? result;

            if (intention.IsAvatarTexture)
            {
                Profile.CompactInfo? profile = await profileRepository.GetCompactAsync(intention.AvatarTextureUserId!, ct);

                if (profile == null)
                    throw new Exception($"No profile found for {intention.AvatarTextureUserId}");

                result = await TryResolveAvatarTextureAsync(profile.Value.FaceSnapshotUrl, intention, ct);
            }
            else
            {
                ReportHub.Log(ReportCategory.UNSPECIFIED, $"[TextureSystem] processing request for {intention.CommonArguments.URL}");

                // Attempts should be always 1 as there is a repeat loop in `LoadSystemBase`
                result = await webRequestController.GetTextureAsync(
                    ((CommonArguments)intention.CommonArguments).RestrictedTo(PolicyFor(intention.CommonArguments.URL)),
                    new GetTextureArguments(intention.TextureType),
                    GetTextureWebRequest.CreateTexture(intention.WrapMode, intention.FilterMode),
                    ct,
                    GetReportData()
                );
            }

            return new StreamableLoadingResult<TextureData>(new TextureData(AnyTexture.FromTexture2D(result.EnsureNotNull())));
        }

        private CommonArguments.SchemePolicy PolicyFor(string url)
        {
            if (sceneData == null) return CommonArguments.SchemePolicy.Any;

            // The converter takes the place of the original address until KTX turns out to be unsupported
            CommonArguments.SchemePolicy policy = isConverterLocal && KtxNativeSupport.IsSupported ? sceneData.ContentPolicy : sceneData.PolicyFor(url);

            return policy == CommonArguments.SchemePolicy.HttpsOnly ? CommonArguments.SchemePolicy.HttpsOrConverted : policy;
        }

        private async UniTask<Texture2D?> TryResolveAvatarTextureAsync(URLAddress url, GetTextureIntention intention, CancellationToken ct)
        {
            // Snapshots are served by the realm
            CommonArguments.SchemePolicy allowedSchemes = sceneData?.ContentPolicy ?? CommonArguments.SchemePolicy.Any;
            var newCommonArgs = new CommonArguments(url, RetryPolicy.WithRetries(AVATAR_TEXTURE_MAX_ATTEMPTS, AVATAR_TEXTURE_REQUEST_DELAY_MS, forceRecoverableCodes: RECOVERABLE_CODES), allowedSchemes: allowedSchemes);

            GetTextureWebRequest.CreateTextureOp textureOp = GetTextureWebRequest.CreateTexture(intention.WrapMode, intention.FilterMode);
            GetTextureArguments textureArguments = new GetTextureArguments(intention.TextureType, false);

            var result = await webRequestController.GetTextureAsync(
                newCommonArgs,
                textureArguments,
                textureOp,
                ct,
                GetReportData(),
                suppressErrors: true
            )!.SuppressAnyExceptionWithFallback(null);

            if (result != null) return result;

            CommonLoadingArguments newArgs = intention.CommonArguments;
            newArgs.URL = url;
            intention.CommonArguments = newArgs;

            result = await webRequestController.GetTextureAsync(
                ((CommonArguments)intention.CommonArguments).RestrictedTo(allowedSchemes),
                textureArguments,
                textureOp,
                ct,
                GetReportData()
            );

            return result;
        }
    }
}
