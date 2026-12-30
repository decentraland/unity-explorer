using Cysharp.Threading.Tasks;
using DCL.Utilities.Extensions;
using DCL.Utility.Types;
using DCL.WebRequests;
using ECS.StreamableLoading.Cache.Disk;
using ECS.StreamableLoading.Cache.Disk.Cacheables;
using ECS.StreamableLoading.Cache.Generic;
using ECS.StreamableLoading.Cache.InMemory;
using SceneRuntime.Factory.WebSceneSource;
using System;
using System.Threading;

namespace SceneRuntime.Factory.JsSource
{
    public class CachedWebJsSources : IWebJsSources
    {
        private readonly IWebJsSources origin;
        private readonly IGenericCache<string, string> cache;
        private const string EXTENSION = "js";

        public CachedWebJsSources(IWebJsSources origin, IMemoryCache<string, string> cache, IDiskCache<string> diskCache)
        {
            this.origin = origin;
            this.cache = new GenericCache<string, string>(cache, diskCache, DiskHashCompute.INSTANCE, EXTENSION);
        }

        public async UniTask<string> SceneSourceCodeAsync(CommonArguments commonArguments, CancellationToken ct)
        {
            string key = commonArguments.URL.Value;

            if (key.StartsWith("file://", StringComparison.Ordinal))
                return await origin.SceneSourceCodeAsync(commonArguments, ct);

            EnumResult<Option<string>, TaskError> result = await cache.ContentOrFetchAsync(key, (origin, commonArguments), true, static v => SceneSourceCodeAsync(v), ct);

            if (result.Success == false)
                throw new Exception($"CachedWebJsSources: SceneSourceCodeAsync failed for url {key}: {result.Error!.Value.State} {result.Error!.Value.Message}");

            return result.Unwrap().Value.EnsureNotNull();
        }

        private static UniTask<string> SceneSourceCodeAsync((string key, (IWebJsSources origin, CommonArguments commonArguments) ctx, CancellationToken token) value) =>
            value.ctx.origin.SceneSourceCodeAsync(value.ctx.commonArguments, value.token);

        private class DiskHashCompute : AbstractDiskHashCompute<string>
        {
            public static readonly DiskHashCompute INSTANCE = new ();

            protected override void FillPayload(IHashKeyPayload keyPayload, in string asset)
            {
                keyPayload.Put(asset);
            }
        }
    }
}
