using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using System;
using System.Collections.Generic;
using System.Threading;
using DCL.DebugUtilities.UIBindings;
using DCL.Utilities.Extensions;
using DCL.Utility.Types;
using DCL.WebRequests.CustomDownloadHandlers;
using System.Buffers;
using UnityEngine;
using UnityEngine.Networking;

namespace DCL.WebRequests
{
    public static partial class WebRequestControllerExtensions
    {
        private const string CONTENT_RANGE_HEADER = "Content-Range";
        private const string CONTENT_LENGTH_HEADER = "Content-Length";
        private static readonly byte[] PARTIAL_DOWNLOAD_BUFFER = new byte[1024 * 1024];

        public static UniTask<TResult> SendAsync<TWebRequest, TWebRequestArgs, TWebRequestOp, TResult>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            TWebRequestArgs args,
            TWebRequestOp op,
            CancellationToken ct,
            ReportData reportData,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null,
            ISet<long>? ignoreErrorCodes = null,
            bool suppressErrors = false,
            DownloadHandler? downloadHandler = null,
            bool ignoreIrrecoverableErrors = false,
            long expectedContentLength = -1,
            IProgress<float>? progressReporter = null
        )
            where TWebRequestArgs: struct
            where TWebRequest: struct, ITypedWebRequest
            where TWebRequestOp: struct, IWebRequestOp<TWebRequest, TResult> =>
            controller.SendAsync<TWebRequest, TWebRequestArgs, TWebRequestOp, TResult>(
                new RequestEnvelope<TWebRequest, TWebRequestArgs>(
                    controller.RequestHub.RequestDelegateFor<TWebRequestArgs, TWebRequest>(),
                    commonArguments,
                    args,
                    ct,
                    reportData,
                    headersInfo ?? WebRequestHeadersInfo.NewEmpty(),
                    signInfo,
                    ignoreErrorCodes,
                    suppressErrors,
                    downloadHandler,
                    ignoreIrrecoverableErrors
                ), op, expectedContentLength, progressReporter
            )!;

        /// <summary>
        ///     Make a generic get request to download arbitrary data
        /// </summary>
        public static UniTask<TResult> GetAsync<TOp, TResult>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            TOp webRequestOp,
            CancellationToken ct,
            ReportData reportData,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null,
            ISet<long>? ignoreErrorCodes = null
        ) where TOp: struct, IWebRequestOp<GenericGetRequest, TResult> =>
            controller.SendAsync<GenericGetRequest, GenericGetArguments, TOp, TResult>(commonArguments, default(GenericGetArguments), webRequestOp, ct, reportData, headersInfo, signInfo, ignoreErrorCodes);

        public static UniTask<PartialDownloadedData> GetPartialAsync(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            CancellationToken ct,
            ReportData reportData,
            ArrayPool<byte> buffersPool,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null,
            ISet<long>? ignoreErrorCodes = null
        )
        {
            PartialDownloadHandler handler = new PartialDownloadHandler(PARTIAL_DOWNLOAD_BUFFER, buffersPool);
            return controller.SendAsync<PartialDownloadRequest, GenericGetArguments, PartialDownloadOp, PartialDownloadedData>(commonArguments, default(GenericGetArguments), new PartialDownloadOp(), ct, reportData, headersInfo, signInfo, ignoreErrorCodes, downloadHandler: handler, suppressErrors: true);
        }

        public static UniTask<TResult> PostAsync<TOp, TResult>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            TOp webRequestOp,
            GenericPostArguments arguments,
            CancellationToken ct,
            ReportData reportCategory,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null) where TOp: struct, IWebRequestOp<GenericPostRequest, TResult> =>
            controller.SendAsync<GenericPostRequest, GenericPostArguments, TOp, TResult>(commonArguments, arguments, webRequestOp, ct, reportCategory, headersInfo, signInfo);

        public static UniTask<TResult> PutAsync<TOp, TResult>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            TOp webRequestOp,
            GenericPostArguments arguments,
            CancellationToken ct,
            ReportData reportCategory,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null) where TOp: struct, IWebRequestOp<GenericPutRequest, TResult> =>
            controller.SendAsync<GenericPutRequest, GenericPostArguments, TOp, TResult>(commonArguments, arguments, webRequestOp, ct, reportCategory, headersInfo, signInfo);

        public static UniTask<TResult> DeleteAsync<TOp, TResult>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            TOp webRequestOp,
            GenericPostArguments arguments,
            CancellationToken ct,
            ReportData reportCategory,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null
        ) where TOp: struct, IWebRequestOp<GenericDeleteRequest, TResult> =>
            controller.SendAsync<GenericDeleteRequest, GenericPostArguments, TOp, TResult>(commonArguments, arguments, webRequestOp, ct, reportCategory, headersInfo, signInfo);

        public static UniTask<TResult> PatchAsync<TOp, TResult>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            TOp webRequestOp,
            GenericPostArguments arguments,
            CancellationToken ct,
            ReportData reportCategory,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null) where TOp: struct, IWebRequestOp<GenericPatchRequest, TResult> =>
            controller.SendAsync<GenericPatchRequest, GenericPostArguments, TOp, TResult>(commonArguments, arguments, webRequestOp, ct, reportCategory, headersInfo, signInfo);

        public static UniTask<TResult> HeadAsync<TOp, TResult>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            TOp webRequestOp,
            GenericHeadArguments arguments,
            CancellationToken ct,
            ReportData reportCategory,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null,
            bool suppressErrors = false) where TOp: struct, IWebRequestOp<GenericHeadRequest, TResult> =>
            controller.SendAsync<GenericHeadRequest, GenericHeadArguments, TOp, TResult>(commonArguments, arguments, webRequestOp, ct, reportCategory, headersInfo, signInfo, suppressErrors: suppressErrors);

        public static async UniTask<bool> IsHeadReachableAsync(this IWebRequestController controller, ReportData reportData, URLAddress url, CancellationToken ct, int timeout = 0, bool suppressErrors = false,
            CommonArguments.SchemePolicy allowedSchemes = CommonArguments.SchemePolicy.Any)
        {
            await UniTask.SwitchToMainThread();

            try { await HeadAsync<WebRequestUtils.NoOp<GenericHeadRequest>, WebRequestUtils.NoResult>(controller, new CommonArguments(url, RetryPolicy.NONE, timeout, allowedSchemes), new WebRequestUtils.NoOp<GenericHeadRequest>(), default(GenericHeadArguments), ct, reportData, suppressErrors: suppressErrors); }
            catch (UnityWebRequestException unityWebRequestException)
            {
                // Endpoint was unreacheable
                if (unityWebRequestException.Result == UnityWebRequest.Result.ConnectionError)
                    return false;

                // HEAD request might not be fully supported by the streaming platforms
                switch (unityWebRequestException.ResponseCode)
                {
                    // It means there is no such end-point at all
                    case WebRequestUtils.BAD_REQUEST:
                    case WebRequestUtils.FORBIDDEN_ACCESS:
                    case WebRequestUtils.NOT_FOUND:
                        return false;
                }

                // Assume everything else means that there is such an endpoint for Non-HEAD ops
                return true;
            }
            catch (Exception) { return false; }

            return true;
        }

        public static async UniTask<bool> IsGetReachableAsync(this IWebRequestController controller, ReportData reportData, URLAddress url, CancellationToken ct)
        {
            await UniTask.SwitchToMainThread();

            try { await GetAsync<WebRequestUtils.NoOp<GenericGetRequest>, WebRequestUtils.NoResult>(controller, new CommonArguments(url), new WebRequestUtils.NoOp<GenericGetRequest>(), ct, reportData); }
            catch (UnityWebRequestException) { return false; }

            return true;
        }

        /// <summary>
        ///     Make a request that is optimized for texture creation
        /// </summary>
        public static UniTask<Texture2D> GetTextureAsync<TOp>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            GetTextureArguments args,
            TOp webRequestOp,
            CancellationToken ct,
            ReportData reportData,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null,
            bool suppressErrors = false,
            bool ignoreIrrecoverableErrors = false
        ) where TOp: struct, IWebRequestOp<GetTextureWebRequest, Texture2D> =>
            controller.SendAsync<GetTextureWebRequest, GetTextureArguments, TOp, Texture2D>(commonArguments, args, webRequestOp, ct, reportData, headersInfo, signInfo, suppressErrors: suppressErrors, ignoreIrrecoverableErrors: ignoreIrrecoverableErrors);

        /// <summary>
        ///     Make a request that is optimized for audio clip
        /// </summary>
        public static UniTask<AudioClip> GetAudioClipAsync<TOp>(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            GetAudioClipArguments args,
            TOp webRequestOp,
            CancellationToken ct,
            ReportData reportData,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null) where TOp: struct, IWebRequestOp<GetAudioClipWebRequest, AudioClip> =>
            controller.SendAsync<GetAudioClipWebRequest, GetAudioClipArguments, TOp, AudioClip>(commonArguments, args, webRequestOp, ct, reportData, headersInfo, signInfo);

        public static UniTask<AssetBundleLoadingResult> GetAssetBundleAsync(
            this IWebRequestController controller,
            CommonArguments commonArguments,
            GetAssetBundleArguments args,
            CancellationToken ct,
            string reportCategory = ReportCategory.ASSET_BUNDLES,
            WebRequestHeadersInfo? headersInfo = null,
            WebRequestSignInfo? signInfo = null,
            bool suppressErrors = false,
            long expectedContentLength = -1,
            IProgress<float>? progressReporter = null
            ) =>
            controller.SendAsync<GetAssetBundleWebRequest, GetAssetBundleArguments, GetAssetBundleWebRequest.CreateAssetBundleOp, AssetBundleLoadingResult>(commonArguments, args, new GetAssetBundleWebRequest.CreateAssetBundleOp(), ct, reportCategory, headersInfo, signInfo, suppressErrors: suppressErrors, expectedContentLength: expectedContentLength, progressReporter: progressReporter);

        public static async UniTask<long> GetDecompressedContentLengthAsync(
            this IWebRequestController controller,
            URLAddress url,
            CancellationToken ct,
            int timeoutMs = 500)
        {
            if (url.Value.StartsWith("file://"))
                return -1;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            // No try/catch here on purpose. IL2CPP/MSVC emitted a miscompiled catch funclet for this
            // method (merged OCE+Exception dispatcher with a broken entry point that dereferences an
            // uninitialized register), crashing deterministically on the first HEAD timeout.
            // SuppressToResultAsync keeps the exception handling in shared generic code instead.
            Result<long> result = await controller.HeadAsync<GetDecompressedContentLengthOp, long>(
                                                       new CommonArguments(url, RetryPolicy.NONE),
                                                       new GetDecompressedContentLengthOp(),
                                                       default(GenericHeadArguments),
                                                       cts.Token,
                                                       ReportCategory.ASSET_BUNDLES)
                                                  .SuppressToResultAsync();

            if (result.Success)
                return result.Value;

            // Timeouts (cancellation) are expected for slow first connections and stay silent;
            // anything else is worth a warning before falling back.
            if (result.ErrorMessage != nameof(OperationCanceledException))
                ReportHub.LogWarning(ReportCategory.ASSET_BUNDLES,
                    $"HEAD for decompressed content length failed for {url}: {result.ErrorMessage}. Falling back to count-based progress.");

            return -1;
        }

        public static IWebRequestController WithArtificialDelay(this IWebRequestController origin, ArtificialDelayWebRequestController.IReadOnlyOptions options) =>
            new ArtificialDelayWebRequestController(origin, options);

        public static IWebRequestController WithDebugMetrics(this IWebRequestController origin,
            ElementBinding<ulong> requestCannotConnectDebugMetric, ElementBinding<ulong> requestCompleteDebugMetric) =>
            new DebugMetricsWebRequestController(origin, requestCannotConnectDebugMetric,
                requestCompleteDebugMetric);
    }
}
