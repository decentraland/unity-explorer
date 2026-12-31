using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.WebRequests;
using DCL.WebRequests.Tests;
using NSubstitute;
using NUnit.Framework;
using SceneRunner.Scene;
using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.TestTools;

namespace DCL.SDKComponents.MediaStream.Tests
{
    public class UrlResolverServiceShould
    {
        private const string SIGNED_VIMEO_URL = "https://player.vimeo.com/external/123456.m3u8?s=secret-token";

        private IWebRequestController webRequestController = null!;
        private IYouTubeUrlResolver youTubeResolver = null!;
        private ISceneData sceneData = null!;
        private UrlResolverService service = null!;

        [SetUp]
        public void SetUp()
        {
            webRequestController = Substitute.For<IWebRequestController>();
            youTubeResolver = Substitute.For<IYouTubeUrlResolver>();
            sceneData = Substitute.For<ISceneData>();
            sceneData.RequestPolicy.Returns(CommonArguments.SchemePolicy.HttpsOnly);
            sceneData.ContentPolicy.Returns(CommonArguments.SchemePolicy.HttpsOnly);
            service = new UrlResolverService(webRequestController, youTubeResolver, sceneData);
        }

        // --- YouTube routing ---

        [TestCase("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
        [TestCase("https://youtu.be/dQw4w9WgXcQ")]
        [TestCase("https://www.youtube.com/live/abc123def456")]
        [TestCase("https://www.youtube.com/shorts/abc123def456")]
        public async Task ResolveAsync_WhenYouTubeUrl_DelegatesToYouTubeResolver(string url)
        {
            youTubeResolver.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                           .Returns(UniTask.FromResult<ResolvedYouTubeUrl?>(null));

            await service.ResolveAsync(url, default, CancellationToken.None).AsTask();

            await youTubeResolver.Received(1).ResolveAsync(url, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task ResolveAsync_WhenYouTubeResolverReturnsNull_ReturnsUnreachable()
        {
            const string URL = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";

            youTubeResolver.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                           .Returns(UniTask.FromResult<ResolvedYouTubeUrl?>(null));

            ResolvedMediaUrl result = await service.ResolveAsync(URL, default, CancellationToken.None).AsTask();

            Assert.That(result.DirectUrl, Is.EqualTo(URL));
            Assert.That(result.IsReachable, Is.False);
        }

        [Test]
        public async Task ResolveAsync_WhenYouTubeResolverSucceeds_ReturnsDirectUrl()
        {
            const string URL = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
            const string DIRECT_URL = "https://rr1---sn-example.googlevideo.com/videoplayback?id=xyz";

            var resolved = new ResolvedYouTubeUrl(DIRECT_URL, isLiveStream: false, expiresAtRealtimeSinceStartup: 999f);

            youTubeResolver.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                           .Returns(UniTask.FromResult<ResolvedYouTubeUrl?>(resolved));

            ResolvedMediaUrl result = await service.ResolveAsync(URL, default, CancellationToken.None).AsTask();

            Assert.That(result.DirectUrl, Is.EqualTo(DIRECT_URL));
            Assert.That(result.IsReachable, Is.True);
            Assert.That(result.IsLiveStream, Is.False);
            Assert.That(result.ExpiresAtRealtimeSinceStartup, Is.EqualTo(999f));
        }

        [Test]
        public async Task ResolveAsync_WhenYouTubeResolverSucceedsWithLiveStream_SetsLiveStreamFlag()
        {
            const string URL = "https://www.youtube.com/live/abc123def456";
            const string HLS_URL = "https://manifest.googlevideo.com/api/manifest/hls_playlist/id=abc";

            var resolved = new ResolvedYouTubeUrl(HLS_URL, isLiveStream: true, expiresAtRealtimeSinceStartup: 500f);

            youTubeResolver.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                           .Returns(UniTask.FromResult<ResolvedYouTubeUrl?>(resolved));

            ResolvedMediaUrl result = await service.ResolveAsync(URL, default, CancellationToken.None).AsTask();

            Assert.That(result.DirectUrl, Is.EqualTo(HLS_URL));
            Assert.That(result.IsReachable, Is.True);
            Assert.That(result.IsLiveStream, Is.True);
        }

        // --- Google Drive routing ---

        [TestCase("https://drive.google.com/drive/folders/abc123")]
        [TestCase("https://drive.google.com/file/d/")]
        [TestCase("https://drive.google.com/open?foo=bar")]
        public async Task ResolveAsync_WhenGoogleDriveUrl_WithUnextractableFileId_ReturnsUnreachable(string url)
        {
            ResolvedMediaUrl result = await service.ResolveAsync(url, default, CancellationToken.None).AsTask();

            Assert.That(result.DirectUrl, Is.EqualTo(url));
            Assert.That(result.IsReachable, Is.False);
        }

        // --- Direct URL reachability ---

        [Test]
        public async Task ResolveAsync_WhenDirectHttpUrl_AndHeadProbeFails_ReturnsUnreachableWithoutThrowing()
        {
            // Arrange
            // A non-loopback http host: with the project's "insecure http not allowed" setting the GET fallback's
            // SendWebRequest throws InvalidOperationException synchronously, which must be answered as unreachable
            const string URL = "http://media.invalid/stream.mp4";
            sceneData.RequestPolicy.Returns(CommonArguments.SchemePolicy.HttpOrHttps);

            webRequestController
               .SendAsync<GenericHeadRequest, GenericHeadArguments, WebRequestUtils.NoOp<GenericHeadRequest>, WebRequestUtils.NoResult>(
                    Arg.Any<RequestEnvelope<GenericHeadRequest, GenericHeadArguments>>(),
                    Arg.Any<WebRequestUtils.NoOp<GenericHeadRequest>>(),
                    Arg.Any<long>(),
                    Arg.Any<IProgress<float>?>())
               .Returns(UniTask.FromException<WebRequestUtils.NoResult>(new Exception("HEAD probe failed")));

            // Act
            ResolvedMediaUrl result = await service.ResolveAsync(URL, default, CancellationToken.None).AsTask();

            // Assert
            Assert.That(result.DirectUrl, Is.EqualTo(URL));
            Assert.That(result.IsReachable, Is.False);

            _ = webRequestController.ReceivedWithAnyArgs(1)
                                    .SendAsync<GenericHeadRequest, GenericHeadArguments, WebRequestUtils.NoOp<GenericHeadRequest>, WebRequestUtils.NoResult>(
                                         default, default, default);
        }

        [Test]
        public async Task ResolveAsync_WhenSignedVimeoUrl_SkipsHeadProbe()
        {
            // Arrange
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            // Act
            await service.ResolveAsync(SIGNED_VIMEO_URL, default, cts.Token).AsTask();

            // Assert
            _ = webRequestController.DidNotReceiveWithAnyArgs()
                                    .SendAsync<GenericHeadRequest, GenericHeadArguments, WebRequestUtils.NoOp<GenericHeadRequest>, WebRequestUtils.NoResult>(
                                         default, default, default);
        }

        [Test]
        public async Task ResolveAsync_WhenDirectUrl_LogsItWithoutQuery()
        {
            // Arrange
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            LogAssert.Expect(LogType.Log, new Regex(@"Resource <https://player\.vimeo\.com/external/123456\.m3u8> isReachable"));

            // Act & Assert
            await service.ResolveAsync(SIGNED_VIMEO_URL, default, cts.Token).AsTask();
        }

        [TestCase("file:///unused.mp4", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase("file:///unused.mp4", CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("https://localhost:3000/stream.mp4", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase("http://localhost:8123/stream.mp4", CommonArguments.SchemePolicy.HttpOrHttps)]
        public async Task ResolveAsync_WhenAddressIsNotAvailableToScene_ReturnsUnreachableWithoutRequest(string url, CommonArguments.SchemePolicy policy)
        {
            // Arrange
            sceneData.RequestPolicy.Returns(policy);

            // Act
            ResolvedMediaUrl result = await service.ResolveAsync(url, default, CancellationToken.None).AsTask();

            // Assert
            Assert.That(result.IsReachable, Is.False);

            _ = webRequestController.DidNotReceiveWithAnyArgs()
                                    .SendAsync<GenericHeadRequest, GenericHeadArguments, WebRequestUtils.NoOp<GenericHeadRequest>, WebRequestUtils.NoResult>(
                                         default, default, default);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ResolveAsync_WhenRedirected_FollowsOnlyAvailableAddresses(bool toReservedPort)
        {
            // Arrange
            using var target = new LocalHttpServer(static (request, response) =>
            {
                if (request.Method != "HEAD") LocalHttpServer.Respond(response, "stream");
            });

            if (toReservedPort)
                SceneUrlPolicy.ReservePorts(target.Port, 1);

            var redirectUrl = $"{target.Url}/stream.mp4";

            // HEAD is refused, so the reachability is defined by the GET fallback
            using var origin = new LocalHttpServer((request, response) =>
            {
                if (request.Method == "HEAD") response.StatusCode = 404;
                else LocalHttpServer.Redirect(response, 302, redirectUrl);
            });

            sceneData.RequestPolicy.Returns(CommonArguments.SchemePolicy.HttpOrHttps);
            service = new UrlResolverService(IWebRequestController.TEST, youTubeResolver, sceneData);

            // Act
            ResolvedMediaUrl result = await service.ResolveAsync($"{origin.Url}/stream.mp4", ReportCategory.MEDIA_STREAM, CancellationToken.None).AsTask();

            // Assert
            Assert.That(result.IsReachable, Is.EqualTo(!toReservedPort));
            Assert.That(target.Requests, Is.EqualTo(toReservedPort ? Array.Empty<string>() : new[] { "GET /stream.mp4" }));
        }

        [TestCase(200, false)]
        [TestCase(302, false)]
        [TestCase(200, true)]
        public async Task ResolveAsync_WhenHeadIsRefused_IsReachableOnlyWithBodyOfTheResource(int code, bool hasBody)
        {
            // Arrange
            using var origin = new LocalHttpServer((request, response) =>
            {
                if (request.Method == "HEAD")
                    response.StatusCode = 404;
                else
                {
                    response.StatusCode = code;
                    if (hasBody || code == 302) LocalHttpServer.Respond(response, "body");
                }
            });

            sceneData.RequestPolicy.Returns(CommonArguments.SchemePolicy.HttpOrHttps);
            service = new UrlResolverService(IWebRequestController.TEST, youTubeResolver, sceneData);

            // Act
            ResolvedMediaUrl result = await service.ResolveAsync($"{origin.Url}/stream.mp4", ReportCategory.MEDIA_STREAM, CancellationToken.None).AsTask();

            // Assert
            Assert.That(result.IsReachable, Is.EqualTo(hasBody));
        }

        [TestCase("/files/stream.mp4", true)]
        [TestCase("/other/stream.mp4", false)]
        public async Task ResolveAsync_AppliesContentRulesOnlyToSceneFiles(string path, bool expected)
        {
            // Arrange
            using var origin = new LocalHttpServer(static (request, response) =>
            {
                if (request.Method == "HEAD") response.StatusCode = 404;
                else LocalHttpServer.Respond(response, "stream");
            });

            sceneData.ContentPolicy.Returns(CommonArguments.SchemePolicy.HttpOrHttps);
            ISceneContent content = Substitute.For<ISceneContent>();
            content.ContentBaseUrl.Returns(URLDomain.FromString($"{origin.Url}/files/"));
            sceneData.SceneContent.Returns(content);
            service = new UrlResolverService(IWebRequestController.TEST, youTubeResolver, sceneData);

            // Act
            ResolvedMediaUrl result = await service.ResolveAsync($"{origin.Url}{path}", ReportCategory.MEDIA_STREAM, CancellationToken.None).AsTask();

            // Assert
            Assert.That(result.IsReachable, Is.EqualTo(expected));
            Assert.That(origin.Requests.Length > 0, Is.EqualTo(expected));
        }

        // --- Cancellation ---

        [TestCase("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
        [TestCase("https://youtu.be/dQw4w9WgXcQ")]
        [TestCase("https://www.youtube.com/live/abc123def456")]
        public async Task ResolveAsync_WhenYouTubeUrl_AndCancelled_ReturnsUnreachable(string url)
        {
            youTubeResolver.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                           .Returns(UniTask.FromResult<ResolvedYouTubeUrl?>(null));

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            ResolvedMediaUrl result = await service.ResolveAsync(url, default, cts.Token).AsTask();

            Assert.That(result.DirectUrl, Is.EqualTo(url));
            Assert.That(result.IsReachable, Is.False);
        }
    }
}
