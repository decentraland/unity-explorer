// GLTFast forces usage of Task that is not compatible with WebGL
// TRUST_WEBGL_SYSTEM_TASKS_SAFETY_FLAG
#if !UNITY_WEBGL

using Arch.Core;
using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Optimization.PerformanceBudgeting;
using DCL.Diagnostics;
using DCL.Ipfs;
using DCL.WebRequests;
using ECS.Prioritization.Components;
using ECS.StreamableLoading.Common;
using ECS.StreamableLoading.Common.Components;
using ECS.StreamableLoading.Textures;
using GLTFast.Loading;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.Networking;
using Promise = ECS.StreamableLoading.Common.AssetPromise<ECS.StreamableLoading.Textures.TextureData, ECS.StreamableLoading.Textures.GetTextureIntention>;

namespace ECS.StreamableLoading.GLTF.DownloadProvider
{
    internal abstract class GltFastDownloadProviderBase : IGLTFastDisposableDownloadProvider
    {
        protected const int ATTEMPTS_COUNT = 6;

        // Nullable: StreamableLoadingState can null its budget on teardown/cancellation.
        protected readonly IAcquiredBudget? acquiredBudget;
        protected readonly World world;
        protected readonly IPartitionComponent partitionComponent;
        protected readonly IWebRequestController webRequestController;
        protected readonly ReportData reportData;

        private readonly CommonArguments.SchemePolicy allowedSchemes;

        protected GltFastDownloadProviderBase(World world, IPartitionComponent partitionComponent, ReportData reportData, IWebRequestController webRequestController, IAcquiredBudget? acquiredBudget,
            CommonArguments.SchemePolicy allowedSchemes)
        {
            this.world = world;
            this.partitionComponent = partitionComponent;
            this.reportData = reportData;
            this.webRequestController = webRequestController;
            this.acquiredBudget = acquiredBudget;
            this.allowedSchemes = allowedSchemes;
        }

        public virtual IReadOnlyList<GltfExternalDependency>? ExternalDependencies => null;

        public void Dispose()
        {
            acquiredBudget?.Release();
        }

        public virtual void SetContentMappings(ContentDefinition[] contentMappings)
        {
        }

        protected static string GetUrl(Uri uri) =>
            (uri.IsAbsoluteUri ? uri.AbsoluteUri : uri.ToString()) ?? string.Empty;

        // RequestAsync is used for fetching the GLTF file itself + some external textures. Whenever this
        // method's request of the base GLTF is finished, the propagated budget for assets loading must be released.
        public async Task<IDownload> RequestAsync(Uri uri)
        {
            var downloadUri = GetDownloadUri(uri);

            byte[] data = Array.Empty<byte>();
            string error = string.Empty;
            string text = string.Empty;
            bool success;

            DownloadHandler? downloadHandler = null;

            try
            {
                string url = GetUrl(downloadUri);
                var commonArguments = new CommonArguments(URLAddress.FromString(url), allowedSchemes: SceneUrlPolicy.Narrow(url, allowedSchemes));
                downloadHandler = await webRequestController.GetAsync(commonArguments, new CancellationToken(), reportData).ExposeDownloadHandlerAsync();
                data = downloadHandler.data;

                if (!GltfValidator.IsGltfBinaryFormat(downloadHandler.nativeData))
                    text = downloadHandler.text;

                error = downloadHandler.error;
            }
            catch (UnityWebRequestException e)
            {
                error = GetErrorMessage(downloadUri, e);
            }
            finally
            {
                if (ShouldReleaseBudget(uri))
                    acquiredBudget?.Release();
                success = string.IsNullOrEmpty(error);
                downloadHandler?.Dispose();
            }

            return new GltfDownloadResult(data, text, error, success);
        }

        public async Task<ITextureDownload> RequestTextureAsync(Uri uri, bool nonReadable, bool forceLinear)
        {
            var downloadUri = GetDownloadUri(uri);
            var texturePromise = Promise.Create(world, new GetTextureIntention
            {
                CommonArguments = new CommonLoadingArguments(downloadUri.AbsoluteUri, attempts: ATTEMPTS_COUNT),
                ReportSource = nameof(GltFastDownloadProviderBase),
            }, partitionComponent);

            // The textures fetching need to finish before the GLTF loading can continue its flow...
            Promise promiseResult = await texturePromise.ToUniTaskAsync(world, cancellationToken: new CancellationToken());

            // Surface the failure through the ITextureDownload contract (Success/Error), like RequestAsync does for the GLTF itself
            if (promiseResult.Result is { Succeeded: false })
                return new TextureDownloadResult(null)
                {
                    Error = GetTextureErrorMessage(promiseResult),
                    Success = false,
                };

            return new TextureDownloadResult(promiseResult.Result?.Asset!.EnsureTexture2D())
            {
                Error = promiseResult.Result?.Exception?.Message,
                Success = (bool)promiseResult.Result?.Succeeded,
            };
        }

        protected abstract Uri GetDownloadUri(Uri uri);
        protected abstract string GetErrorMessage(Uri downloadUri, UnityWebRequestException e);
        protected abstract bool ShouldReleaseBudget(Uri uri);
        protected abstract string GetTextureErrorMessage(Promise promiseResult);
    }
}

#endif
