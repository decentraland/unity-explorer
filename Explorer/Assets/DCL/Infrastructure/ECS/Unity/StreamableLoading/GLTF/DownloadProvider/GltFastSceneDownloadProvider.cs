using Arch.Core;
using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Optimization.PerformanceBudgeting;
using DCL.Diagnostics;
using DCL.WebRequests;
using ECS.Prioritization.Components;
using SceneRunner.Scene;
using System;
using System.Collections.Generic;
using Promise = ECS.StreamableLoading.Common.AssetPromise<ECS.StreamableLoading.Textures.TextureData, ECS.StreamableLoading.Textures.GetTextureIntention>;

namespace ECS.StreamableLoading.GLTF.DownloadProvider
{
    internal class GltFastSceneDownloadProvider : GltFastDownloadProviderBase
    {
        private readonly string targetGltfOriginalPath;
        private readonly ISceneData sceneData;

        private List<GltfExternalDependency>? externalDependencies;

        public override IReadOnlyList<GltfExternalDependency>? ExternalDependencies => externalDependencies;

        public GltFastSceneDownloadProvider(World world, ISceneData sceneData, IPartitionComponent partitionComponent, string targetGltfOriginalPath, ReportData reportData,
            IWebRequestController webRequestController, IAcquiredBudget? acquiredBudget)
            : base(world, partitionComponent, reportData, webRequestController, acquiredBudget, sceneData.ContentPolicy)
        {
            this.sceneData = sceneData;
            this.targetGltfOriginalPath = targetGltfOriginalPath;
        }

        protected override Uri GetDownloadUri(Uri uri)
        {
            bool isBaseGltfFetch = uri.OriginalString.Equals(targetGltfOriginalPath);
            string originalFilePath = GetFileOriginalPathFromUri(uri);

            if (!sceneData.SceneContent.TryGetContentUrl(originalFilePath, out URLAddress tryGetContentUrlResult))
            {
                if (isBaseGltfFetch) acquiredBudget?.Release();
                throw new Exception($"Error on GLTF download ({targetGltfOriginalPath} - {originalFilePath}): NOT FOUND");
            }

            // The base GLTF's own hash is part of the load-cache key, so only the external files it
            // pulls in (textures, buffers) need recording for cache-hit revalidation.
            if (!isBaseGltfFetch)
                (externalDependencies ??= new List<GltfExternalDependency>()).Add(new GltfExternalDependency(originalFilePath, tryGetContentUrlResult.Value));

            return new Uri(tryGetContentUrlResult);
        }

        protected override string GetErrorMessage(Uri downloadUri, UnityWebRequestException e)
        {
            return $"Error on GLTF download ({targetGltfOriginalPath} - {downloadUri}): {e.Error} - {e.Message}";
        }

        protected override bool ShouldReleaseBudget(Uri uri)
        {
            return uri.OriginalString.Equals(targetGltfOriginalPath);
        }

        protected override string GetTextureErrorMessage(Promise promiseResult)
        {
            return $"Error on GLTF Texture download: {promiseResult.Result.Value.Exception!.Message}";
        }

        private string GetFileOriginalPathFromUri(Uri uri)
        {
            // On windows the URI may come with some invalid '\' in parts of the path
            string patchedUri = uri.OriginalString.Replace('\\', '/');
            return patchedUri.Replace(sceneData.SceneContent.ContentBaseUrl.Value, string.Empty);
        }
    }
}
