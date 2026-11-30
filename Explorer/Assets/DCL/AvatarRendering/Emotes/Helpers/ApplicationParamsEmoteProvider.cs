using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.AvatarRendering.Loading;
using DCL.AvatarRendering.Loading.Components;
using DCL.Diagnostics;
using ECS.StreamableLoading.Common.Components;
using Global.AppArgs;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine.Pool;

namespace DCL.AvatarRendering.Emotes
{
    public class ApplicationParamsEmoteProvider : IEmoteProvider
    {
        private readonly IAppArgs appArgs;
        private readonly IEmoteProvider source;
        private readonly string builderCatalogUrl;

        public ApplicationParamsEmoteProvider(IAppArgs appArgs, IEmoteProvider source, string builderCatalogUrl)
        {
            this.appArgs = appArgs;
            this.source = source;
            this.builderCatalogUrl = builderCatalogUrl;
        }

        public async UniTask<(IReadOnlyList<ITrimmedEmote> results, int totalAmount)> GetTrimmedByParamsAsync(
            IEmoteProvider.OwnedEmotesRequestOptions requestOptions,
            CancellationToken ct,
            List<ITrimmedEmote>? results = null,
            CommonLoadingArguments? loadingArguments = null,
            bool needsBuilderAPISigning = false)
        {
            if (appArgs.TryGetValue(AppArgsFlags.SELF_PREVIEW_EMOTES, out string? emotesCsv))
            {
                URN[] pointers = Array.ConvertAll(emotesCsv!.Split(',', StringSplitOptions.RemoveEmptyEntries), static value => new URN(value));

                results ??= new List<ITrimmedEmote>();

                using var bufferScope = ListPool<IEmote>.Get(out var localBuffer);
                await source.GetMetadataByPointersAsync(pointers, ct, localBuffer);
                AppendPage(localBuffer, requestOptions, results);

                return (results, localBuffer.Count);
            }

            if (appArgs.TryGetValue(AppArgsFlags.SELF_PREVIEW_BUILDER_COLLECTIONS, out string? collectionsCsv))
            {
                string[] collections = collectionsCsv!.Split(',', StringSplitOptions.RemoveEmptyEntries);

                results ??= new List<ITrimmedEmote>();
                using var bufferScope = ListPool<ITrimmedEmote>.Get(out var localBuffer);
                for (var i = 0; i < collections.Length; i++)
                {
                    if (!BuilderCollectionIds.IsValid(collections[i], ReportCategory.EMOTE))
                        continue;

                    // localBuffer accumulates the loaded emotes
                    await source.GetTrimmedByParamsAsync(requestOptions, ct, localBuffer,
                        loadingArguments: new CommonLoadingArguments(
                            builderCatalogUrl.Replace(LoadingConstants.BUILDER_DTO_URL_COL_ID_PLACEHOLDER, collections[i]),
                            cancellationTokenSource: new CancellationTokenSource()
                        ),
                        needsBuilderAPISigning: true);
                }

                AppendPage(localBuffer, requestOptions, results);
                return (results, localBuffer.Count);
            }

            // Regular path without any "self-preview" element
            return await source.GetTrimmedByParamsAsync(requestOptions, ct, results);
        }

        public UniTask GetMetadataByPointersAsync(IReadOnlyCollection<URN> pointers, CancellationToken ct, List<IEmote> results) =>
            source.GetMetadataByPointersAsync(pointers, ct, results);

        public async UniTask<IReadOnlyCollection<IEmote>?> GetByPointersAsync(IReadOnlyCollection<URN> emoteIds, BodyShape bodyShape, CancellationToken ct, List<IEmote>? results = null) =>
            await source.GetByPointersAsync(emoteIds, bodyShape, ct, results);

        private static void AppendPage(IReadOnlyList<ITrimmedEmote> emotes, IEmoteProvider.OwnedEmotesRequestOptions options, List<ITrimmedEmote> results)
        {
            int start = 0;
            int count = emotes.Count;
            if (options.PageNum is int pageNum && options.PageSize is int pageSize)
            {
                if (pageSize <= 0) return;

                long offset = (Math.Max(1, pageNum) - 1L) * pageSize;
                start = (int)Math.Min(offset, count);
                count = Math.Min(pageSize, count - start);
            }

            for (int i = 0; i < count; i++)
                results.Add(emotes[start + i]);
        }
    }
}
