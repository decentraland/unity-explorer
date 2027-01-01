using Arch.Core;
using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.DebugUtilities.UIBindings;
using DCL.Diagnostics;
using DCL.Diagnostics.Tests;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Optimization.PerformanceBudgeting;
using DCL.Profiles;
using DCL.Time;
using DCL.Web3.Identities;
using DCL.WebRequests;
using DCL.WebRequests.Analytics;
using DCL.WebRequests.RequestsHub;
using DCL.WebRequests.Tests;
using ECS.Prioritization.Components;
using ECS.StreamableLoading.AudioClips;
using ECS.StreamableLoading.Cache;
using ECS.StreamableLoading.Cache.Disk;
using ECS.StreamableLoading.Common;
using ECS.StreamableLoading.Common.Components;
using ECS.StreamableLoading.Common.Systems;
using ECS.StreamableLoading.NFTShapes;
using ECS.StreamableLoading.Textures;
using NSubstitute;
using NUnit.Framework;
using SceneRunner.Scene;
using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace ECS.StreamableLoading.Tests
{
    /// <summary>
    ///     A reserved port stands in for an address outside of the rules: the server that listens on it expects no requests.
    /// </summary>
    public class SceneResourceAddressShould
    {
        private const string PUBLIC_HTTP_IMAGE = "http://example.com/image.png";

        private MockedReportScope mockedReportScope = null!;
        private World world = null!;
        private LocalHttpServer content = null!;
        private LocalHttpServer reserved = null!;

        [SetUp]
        public void SetUp()
        {
            KtxNativeSupport.Reset();
            mockedReportScope = new MockedReportScope();
            world = World.Create();
            world.Create(new SceneShortInfo(Vector2Int.zero, "TEST"));

            byte[] image = File.ReadAllBytes($"{Application.dataPath}/../TestResources/Images/alphaTexture.png");

            content = new LocalHttpServer((request, response) =>
            {
                switch (request.Path)
                {
                    case "/redirect":
                        LocalHttpServer.Redirect(response, 302, $"{reserved.Url}/next");
                        break;
                    case "/nft":
                        LocalHttpServer.Respond(response, $"{{\"nft\":{{\"image_url\":\"{reserved.Url}/image.png\"}}}}", "application/json");
                        break;
                    case "/public-nft":
                        LocalHttpServer.Respond(response, "{\"nft\":{\"image_url\":\"https://example.com/image.png\"}}", "application/json");
                        break;
                    case "/http-nft":
                        LocalHttpServer.Respond(response, $"{{\"nft\":{{\"image_url\":\"{PUBLIC_HTTP_IMAGE}\"}}}}", "application/json");
                        break;
                    case { } path when path.StartsWith("/convert-video", StringComparison.Ordinal):
                        response.ContentType = "video/mp4";
                        break;
                    default:
                        response.ContentType = "image/png";
                        if (request.Method == "HEAD") break;
                        response.ContentLength64 = image.Length;
                        response.OutputStream.Write(image, 0, image.Length);
                        break;
                }
            });

            reserved = new LocalHttpServer(static (_, response) => LocalHttpServer.Respond(response, "reserved"));
            SceneUrlPolicy.ReservePorts(reserved.Port, 1);
        }

        [TearDown]
        public void TearDown()
        {
            content.Dispose();
            reserved.Dispose();
            world.Dispose();
            mockedReportScope.Dispose();
            KtxNativeSupport.Reset();
        }

        [Test]
        public async Task LoadTextureFromLocalContent()
        {
            // Act
            StreamableLoadingResult<TextureData> result = await LoadTextureAsync($"{content.Url}/image.png", CommonArguments.SchemePolicy.HttpOrHttps);

            // Assert
            Assert.That(result.Succeeded, Is.True, result.Exception?.ToString());
            Assert.That(result.Asset!.EnsureTexture2D().width, Is.GreaterThan(0));
        }

        [Test]
        public async Task NotLoadTextureFromAddressOutsideRules()
        {
            // Arrange
            string file = $"file://{Application.dataPath}/../TestResources/Images/alphaTexture.png";

            // Act
            StreamableLoadingResult<TextureData> fromFile = await LoadTextureAsync(file, CommonArguments.SchemePolicy.HttpOrHttps);
            StreamableLoadingResult<TextureData> fromLocalServer = await LoadTextureAsync($"{content.Url}/image.png", CommonArguments.SchemePolicy.HttpsOnly);
            StreamableLoadingResult<TextureData> fromReservedPort = await LoadTextureAsync($"{reserved.Url}/image.png", CommonArguments.SchemePolicy.HttpOrHttps);
            StreamableLoadingResult<TextureData> redirected = await LoadTextureAsync($"{content.Url}/redirect", CommonArguments.SchemePolicy.HttpOrHttps);

            // Assert
            Assert.That(fromFile.Succeeded, Is.False);
            Assert.That(fromLocalServer.Succeeded, Is.False);
            Assert.That(fromReservedPort.Succeeded, Is.False);
            Assert.That(redirected.Succeeded, Is.False);
            Assert.That(content.Requests, Is.EqualTo(new[] { "GET /redirect" }));
            Assert.That(reserved.Requests, Is.Empty);
        }

        [Test]
        public async Task NotLoadAudioFromAddressOutsideRules()
        {
            // Arrange
            string file = $"file://{Application.dataPath}/../TestResources/Audio/cuckoo-test-clip.mp3";

            // Act
            StreamableLoadingResult<AudioClipData> fromFile = await LoadAudioAsync(file, CommonArguments.SchemePolicy.HttpOrHttps);
            StreamableLoadingResult<AudioClipData> fromLocalServer = await LoadAudioAsync($"{content.Url}/clip.mp3", CommonArguments.SchemePolicy.HttpsOnly);
            StreamableLoadingResult<AudioClipData> redirected = await LoadAudioAsync($"{content.Url}/redirect", CommonArguments.SchemePolicy.HttpOrHttps);

            // Assert
            Assert.That(fromFile.Succeeded, Is.False);
            Assert.That(fromLocalServer.Succeeded, Is.False);
            Assert.That(redirected.Succeeded, Is.False);
            Assert.That(content.Requests, Is.EqualTo(new[] { "GET /redirect" }));
            Assert.That(reserved.Requests, Is.Empty);
        }

        [Test]
        public async Task NotRequestNftImageFromAddressOutsideRules([Values] bool ktxEnabled)
        {
            // Arrange
            using var system = new LoadNFTTypeSystem(world, Substitute.For<IStreamableCache<NftTypeResult, GetNFTTypeIntention>>(), IWebRequestController.TEST, ktxEnabled, Substitute.For<IDecentralandUrlsSource>(),
                CommonArguments.SchemePolicy.HttpOrHttps);

            // Act
            StreamableLoadingResult<NftTypeResult> result = await LoadAsync(system, new GetNFTTypeIntention(URLAddress.FromString($"{content.Url}/nft")));

            // Assert
            Assert.That(result.Succeeded, Is.False);
            Assert.That(content.Requests, Is.EqualTo(new[] { "GET /nft" }));
            Assert.That(reserved.Requests, Is.Empty);
        }

        [TestCase(CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase(CommonArguments.SchemePolicy.HttpsOnly, false)]
        public async Task RequestNftImageFromLocalConverterUnderContentRules(CommonArguments.SchemePolicy contentPolicy, bool expected)
        {
            // Arrange
            IDecentralandUrlsSource urlsSource = Substitute.For<IDecentralandUrlsSource>();
            urlsSource.Url(DecentralandUrl.MediaConverter).Returns($"{content.Url}/convert?url={{0}}");

            using var system = new LoadNFTTypeSystem(world, Substitute.For<IStreamableCache<NftTypeResult, GetNFTTypeIntention>>(), IWebRequestController.TEST, true, urlsSource, contentPolicy);

            // Act
            StreamableLoadingResult<NftTypeResult> result = await LoadAsync(system, new GetNFTTypeIntention(URLAddress.FromString($"{content.Url}/public-nft")));

            // Assert
            Assert.That(result.Succeeded, Is.EqualTo(expected), result.Exception?.ToString());
            Assert.That(content.Requests, Has.Length.EqualTo(expected ? 2 : 1));
        }

        [TestCase("/files/image.png", false, true)]
        [TestCase("/image.png", false, false)]
        [TestCase("/image.png", true, true)]
        public async Task ApplyContentRulesOnlyToSceneFilesAndLocalConverter(string path, bool isConverterLocal, bool expected)
        {
            // Arrange
            KtxNativeSupport.probeOverride = static () => true;
            ISceneData sceneData = CreateSceneData(CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpOrHttps);

            // Act
            StreamableLoadingResult<TextureData> result = await LoadTextureAsync($"{content.Url}{path}", sceneData, isConverterLocal, IWebRequestController.TEST);

            // Assert
            Assert.That(result.Succeeded, Is.EqualTo(expected), result.Exception?.ToString());
            Assert.That(content.Requests, Has.Length.EqualTo(expected ? 1 : 0));
        }

        [Test]
        public async Task NotRequestPublicHttpImageItself([Values] bool isConverterLocal)
        {
            // Arrange
            KtxNativeSupport.probeOverride = static () => false;
            ISceneData sceneData = CreateSceneData(CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpOrHttps);

            // Act
            StreamableLoadingResult<TextureData> result = await LoadTextureAsync(PUBLIC_HTTP_IMAGE, sceneData, isConverterLocal, IWebRequestController.TEST);

            // Assert
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Exception, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public async Task LoadPublicHttpImageFromConverter()
        {
            // Arrange
            KtxNativeSupport.probeOverride = static () => true;
            IDecentralandUrlsSource urlsSource = Substitute.For<IDecentralandUrlsSource>();
            urlsSource.TransformUrl(Arg.Any<string>()).Returns(static call => call.Arg<string>());
            urlsSource.Url(DecentralandUrl.MediaConverter).Returns($"{content.Url}/convert?url={{0}}");
            var requestHub = new RequestHub(urlsSource);
            requestHub.SetKTXEnabled(true);
            var controller = new WebRequestController(IWebRequestsAnalyticsContainer.TEST, new IWeb3IdentityCache.Default(), requestHub, new WebRequestBudget(1, new ElementBinding<ulong>(1)), new RealmClock());
            ISceneData sceneData = CreateSceneData(CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpOrHttps);

            // Act
            StreamableLoadingResult<TextureData> result = await LoadTextureAsync(PUBLIC_HTTP_IMAGE, sceneData, true, controller);

            // Assert
            Assert.That(result.Succeeded, Is.True, result.Exception?.ToString());
            Assert.That(content.Requests, Has.Length.EqualTo(1));
            Assert.That(content.Requests[0], Does.StartWith("GET /convert?url=http"));
        }

        [TestCase(true, 2)]
        [TestCase(false, 1)]
        public async Task RequestNftImageWithPublicHttpAddressOnlyFromConverter(bool ktxEnabled, int expectedRequests)
        {
            // Arrange
            IDecentralandUrlsSource urlsSource = Substitute.For<IDecentralandUrlsSource>();
            urlsSource.Url(DecentralandUrl.MediaConverter).Returns($"{content.Url}/convert?url={{0}}");

            using var system = new LoadNFTTypeSystem(world, Substitute.For<IStreamableCache<NftTypeResult, GetNFTTypeIntention>>(), IWebRequestController.TEST, ktxEnabled, urlsSource,
                CommonArguments.SchemePolicy.HttpOrHttps);

            // Act
            StreamableLoadingResult<NftTypeResult> result = await LoadAsync(system, new GetNFTTypeIntention(URLAddress.FromString($"{content.Url}/http-nft")));

            // Assert
            Assert.That(result.Succeeded, Is.EqualTo(ktxEnabled), result.Exception?.ToString());
            Assert.That(content.Requests, Has.Length.EqualTo(expectedRequests));
        }

        [TestCase("/public-nft", true)]
        [TestCase("/http-nft", false)]
        public async Task AcceptNftVideoOnlyWithPublicHttpsAddress(string path, bool expected)
        {
            // Arrange
            IDecentralandUrlsSource urlsSource = Substitute.For<IDecentralandUrlsSource>();
            urlsSource.Url(DecentralandUrl.MediaConverter).Returns($"{content.Url}/convert-video?url={{0}}");

            using var system = new LoadNFTTypeSystem(world, Substitute.For<IStreamableCache<NftTypeResult, GetNFTTypeIntention>>(), IWebRequestController.TEST, true, urlsSource,
                CommonArguments.SchemePolicy.HttpOrHttps);

            // Act
            StreamableLoadingResult<NftTypeResult> result = await LoadAsync(system, new GetNFTTypeIntention(URLAddress.FromString($"{content.Url}{path}")));

            // Assert
            Assert.That(result.Succeeded, Is.EqualTo(expected), result.Exception?.ToString());
            Assert.That(content.Requests, Has.Length.EqualTo(2));

            if (expected)
                Assert.That(result.Asset.Type, Is.EqualTo(WebContentInfo.ContentType.Video));
        }

        private ISceneData CreateSceneData(CommonArguments.SchemePolicy requestPolicy, CommonArguments.SchemePolicy contentPolicy)
        {
            ISceneContent sceneContent = Substitute.For<ISceneContent>();
            sceneContent.ContentBaseUrl.Returns(URLDomain.FromString($"{content.Url}/files/"));

            ISceneData sceneData = Substitute.For<ISceneData>();
            sceneData.SceneContent.Returns(sceneContent);
            sceneData.RequestPolicy.Returns(requestPolicy);
            sceneData.ContentPolicy.Returns(contentPolicy);
            return sceneData;
        }

        private UniTask<StreamableLoadingResult<TextureData>> LoadTextureAsync(string url, CommonArguments.SchemePolicy policy) =>
            LoadTextureAsync(url, CreateSceneData(policy, policy), false, IWebRequestController.TEST);

        private async UniTask<StreamableLoadingResult<TextureData>> LoadTextureAsync(string url, ISceneData sceneData, bool isConverterLocal, IWebRequestController controller)
        {
            using var system = new LoadTextureSystem(world, Substitute.For<IStreamableCache<TextureData, GetTextureIntention>>(), controller,
                IDiskCache<TextureData>.Null.INSTANCE, Substitute.For<IProfileRepository>(), sceneData, isConverterLocal);

            return await LoadAsync(system, new GetTextureIntention(url, string.Empty, TextureWrapMode.Clamp, FilterMode.Bilinear, TextureType.Albedo, reportSource: "Test"));
        }

        private async UniTask<StreamableLoadingResult<AudioClipData>> LoadAudioAsync(string url, CommonArguments.SchemePolicy policy)
        {
            using var system = new LoadAudioClipSystem(world, Substitute.For<IStreamableCache<AudioClipData, GetAudioClipIntention>>(), IWebRequestController.TEST, policy);

            return await LoadAsync(system, new GetAudioClipIntention { CommonArguments = new CommonLoadingArguments(url), AudioType = AudioType.MPEG });
        }

        private async UniTask<StreamableLoadingResult<TAsset>> LoadAsync<TAsset, TIntention>(LoadSystemBase<TAsset, TIntention> system, TIntention intention)
            where TIntention: struct, ILoadingIntention, IEquatable<TIntention>
        {
            system.Initialize();
            intention.SetAttempts(1);

            var promise = AssetPromise<TAsset, TIntention>.Create(world, intention, PartitionComponent.TOP_PRIORITY);
            world.Get<StreamableLoadingState>(promise.Entity).SetAllowed(Substitute.For<IAcquiredBudget>());
            system.Update(0);

            return (await promise.ToUniTaskAsync(world)).Result!.Value;
        }
    }
}
