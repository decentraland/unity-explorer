using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.WebRequests;
using SceneRunner.Scene;
using System;
using System.Threading;
using UnityEngine.Networking;

namespace DCL.SDKComponents.MediaStream
{
    public class UrlResolverService : IUrlResolverService
    {
        private const string VIMEO_EXTERNAL_PREFIX = "https://player.vimeo.com/external/";

        private readonly IWebRequestController webRequestController;
        private readonly IYouTubeUrlResolver youTubeResolver;
        private readonly ISceneData sceneData;

        public UrlResolverService(IWebRequestController webRequestController, ISceneData sceneData)
            : this(webRequestController, new YouTubeUrlResolver(webRequestController), sceneData) { }

        internal UrlResolverService(IWebRequestController webRequestController, IYouTubeUrlResolver youTubeResolver, ISceneData sceneData)
        {
            this.webRequestController = webRequestController;
            this.youTubeResolver = youTubeResolver;
            this.sceneData = sceneData;
        }

        public async UniTask<ResolvedMediaUrl> ResolveAsync(string url, ReportData reportData, CancellationToken ct)
        {
            // YouTube resolution
            if (url.IsYouTubeUrl())
                return await ResolveYouTubeAsync(url, ct);

            // Google Drive resolution
            if (url.IsGoogleDriveUrl())
                return await ResolveGoogleDriveAsync(url, ct);

            // Direct URL — just check reachability
            return await ResolveDirectUrlAsync(url, reportData, ct);
        }

        private async UniTask<ResolvedMediaUrl> ResolveYouTubeAsync(string url, CancellationToken ct)
        {
            ResolvedYouTubeUrl? resolved = await youTubeResolver.ResolveAsync(url, ct);

            if (resolved == null)
            {
                ReportHub.LogWarning(ReportCategory.MEDIA_STREAM, $"[YouTube] Failed to resolve: {url}");
                return new ResolvedMediaUrl(url, isReachable: false);
            }

            string directUrl = resolved.Value.DirectUrl;
            ReportHub.Log(ReportCategory.MEDIA_STREAM, $"[YouTube] Resolved to direct stream (live={resolved.Value.IsLiveStream})");

            return new ResolvedMediaUrl(
                directUrl,
                isReachable: true,
                isLiveStream: resolved.Value.IsLiveStream,
                expiresAtRealtimeSinceStartup: resolved.Value.ExpiresAtRealtimeSinceStartup
            );
        }

        private async UniTask<ResolvedMediaUrl> ResolveGoogleDriveAsync(string url, CancellationToken ct)
        {
            string? directUrl = url.ResolveGoogleDriveDirectUrl();

            if (directUrl == null)
            {
                ReportHub.LogWarning(ReportCategory.MEDIA_STREAM, $"[GoogleDrive] Could not extract file ID from URL: {url}");
                return new ResolvedMediaUrl(url, isReachable: false);
            }

            ReportHub.Log(ReportCategory.MEDIA_STREAM, $"[GoogleDrive] Resolved to direct URL");

            // Skip HEAD request for Google Drive — it causes exceptions in Unity's web request handler.
            bool isReachable = await IsGetReachableAsync(directUrl, ct);
            ReportHub.Log(ReportCategory.MEDIA_STREAM, $"Resource <{directUrl}> isReachable = <{isReachable}>");

            return new ResolvedMediaUrl(directUrl, isReachable);
        }

        private async UniTask<ResolvedMediaUrl> ResolveDirectUrlAsync(string url, ReportData reportData, CancellationToken ct)
        {
            int queryStart = url.IndexOf('?');
            bool hasSignedQuery = queryStart >= 0 && url.StartsWith(VIMEO_EXTERNAL_PREFIX, StringComparison.Ordinal);
            bool isReachable = !hasSignedQuery && await webRequestController.IsHeadReachableAsync(reportData, URLAddress.FromString(url), ct, 5, true, sceneData.PolicyFor(url));

            // Fallback: some servers don't handle HEAD requests correctly
            if (!isReachable)
                isReachable = await IsGetReachableAsync(url, ct);

            ReportHub.Log(ReportCategory.MEDIA_STREAM, $"Resource <{(queryStart < 0 ? url : url[..queryStart])}> isReachable = <{isReachable}>");

            return new ResolvedMediaUrl(url, isReachable);
        }

        private async UniTask<bool> IsGetReachableAsync(string url, CancellationToken ct)
        {
            CommonArguments.SchemePolicy allowedSchemes = sceneData.PolicyFor(url);
            string? address = url;

            for (var i = 0; i <= RequestRedirect.MAX_COUNT && SceneUrlPolicy.AllowsWebRequest(address, allowedSchemes); i++)
            {
                (bool isReachable, string? redirectUrl) = await TryGetAsync(address, ct);

                if (isReachable)
                    return true;

                address = redirectUrl;
            }

            return false;
        }

        /// <summary>
        ///     Waits for the first bytes of the response without following a redirect, which is returned instead.
        /// </summary>
        private static async UniTask<(bool isReachable, string? redirectUrl)> TryGetAsync(string url, CancellationToken ct)
        {
            UnityWebRequest request = UnityWebRequest.Get(url);
            request.redirectLimit = 0;

            try
            {
                // Throws synchronously for cleartext http when the player disallows insecure connections
                try { request.SendWebRequest(); }
                catch (InvalidOperationException e)
                {
                    ReportHub.LogWarning(ReportCategory.MEDIA_STREAM, $"Resource <{url}> is not reachable: {e.Message}");
                    return (false, null);
                }

                while (request.downloadedBytes == 0 && !request.isDone)
                {
                    if (ct.IsCancellationRequested)
                        return (false, null);

                    await UniTask.Yield();
                }

                // A redirect can have a body too, which is not the requested resource
                if (RequestRedirect.IsRedirectCode(request.responseCode))
                    return (false, RequestRedirect.TryRead(request, null, out RequestRedirect redirect) ? redirect.Url : null);

                return (request.downloadedBytes > 0, null);
            }
            finally
            {
                request.Abort();
                request.Dispose();
            }
        }
    }
}
