using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Browser;
using DCL.Browser.DecentralandUrls;
using DCL.FeatureFlags;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Utility;
using DCL.WebRequests;
using ECS;
using Global.Dynamic;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;

namespace Global.Tests.EditMode
{
    public class WorldSceneListingShould
    {
        private const string WORLD = "https://dcl.dev/worlds-content-server/world/pixelpixie.dcl.eth";
        private const string FIRST = "{\"total\":2,\"scenes\":[{\"entityId\":\"bafyfirst\",\"parcels\":[\"1,2\",\"1,3\"],\"entity\":{\"metadata\":{\"scene\":{\"base\":\"1,3\"}}}}]}";
        private const string SECOND = "{\"total\":2,\"scenes\":[{\"entityId\":\"bafysecond\",\"parcels\":[\"-10,-8\"]}]}";
        private readonly Queue<string> pages = new ();
        private readonly List<string> requests = new ();
        private IWebRequestController web = null!;
        private WorldManifestProvider provider = null!;
        private ServerAbout about = null!;

        [SetUp]
        public void SetUp()
        {
            FeatureFlagsConfiguration.Reset();
            FeatureFlagsConfiguration.Initialize(new FeatureFlagsConfiguration(new FeatureFlagsResultDto
            {
                flags = new Dictionary<string, bool>(),
                variants = new Dictionary<string, FeatureFlagVariantDto>(),
            }));

            pages.Clear();
            requests.Clear();
            about = new ServerAbout { spawnCoordinates = "-10,-8" };
            about.configurations.realmName = "pixelpixie";
            web = Substitute.For<IWebRequestController>();
            web.SendAsync<GenericGetRequest, GenericGetArguments, GenericDownloadHandlerUtils.CreateFromJsonOp<WorldScenePage, GenericGetRequest>, WorldScenePage>(
                    Arg.Any<RequestEnvelope<GenericGetRequest, GenericGetArguments>>(),
                    Arg.Any<GenericDownloadHandlerUtils.CreateFromJsonOp<WorldScenePage, GenericGetRequest>>())
               .Returns(call =>
                {
                    requests.Add(call.Arg<RequestEnvelope<GenericGetRequest, GenericGetArguments>>().CommonArguments.URL.Value);
                    if (pages.Count == 0)
                        return UniTask.FromException<WorldScenePage?>(new IOException("World listing unavailable"));

                    return UniTask.FromResult(JsonConvert.DeserializeObject<WorldScenePage>(pages.Dequeue()));
                });

            var urls = new GatewayUrlsSource(DecentralandEnvironment.Custom, new IRealmData.Fake(), ILaunchMode.PLAY,
                customBaseDomain: "dcl.dev", cliGatewayPrefix: "https://dcl.dev/");
            provider = new WorldManifestProvider(web, urls, discoverGenesisLayout: true);
        }

        [TearDown]
        public void TearDown() => FeatureFlagsConfiguration.Reset();

        [TestCase(WORLD)]
        [TestCase(WORLD + "/")]
        public async Task ReturnCompletePointersAndOccupancyWithoutMutatingAbout(string realm)
        {
            // Arrange
            about.configurations.scenesUrn.Add("original");
            pages.Enqueue(FIRST);
            pages.Enqueue(SECOND);

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(realm), about, DecentralandEnvironment.Custom, false, CancellationToken.None);
            using WorldManifest manifest = result.Manifest;

            // Assert
            CollectionAssert.AreEqual(new[] { WORLD + "/scenes?limit=100&offset=0", WORLD + "/scenes?limit=100&offset=1" }, requests);
            CollectionAssert.AreEqual(new[] { "original" }, about.configurations.scenesUrn);
            Assert.AreEqual(3, manifest.GetOccupiedParcels().Count);
            Assert.AreEqual(-10, manifest.spawn_coordinate.x);
            Assert.AreEqual(-8, manifest.spawn_coordinate.y);
            Assert.IsTrue(manifest.TryGetScene(new int2(1, 2), out ListedScene scene));
            Assert.AreEqual("bafyfirst", scene.EntityId);
            Assert.AreEqual(new int2(1, 3), scene.BaseParcel);
            Assert.AreEqual(2, result.SceneUrns!.Count);
            IpfsPath path = IpfsHelper.ParseUrn(result.SceneUrns[1]);
            Assert.AreEqual("bafysecond", path.EntityId);
            Assert.AreEqual("https://dcl.dev/worlds-content-server/contents/", path.BaseUrl.Value);
        }

        [TestCase("{}")]
        [TestCase("{\"base\":\"bad\"}")]
        [TestCase("{\"base\":\"1,2\",\"parcels\":[\"bad\"]}")]
        public async Task UseTheFirstListedParcelWhenSceneMetadataIsIncomplete(string metadataScene)
        {
            // Arrange
            pages.Enqueue(FIRST.Replace("{\"base\":\"1,3\"}", metadataScene));
            pages.Enqueue(SECOND);

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, CancellationToken.None);
            using WorldManifest manifest = result.Manifest;

            // Assert
            Assert.IsTrue(manifest.TryGetScene(new int2(1, 3), out ListedScene scene));
            Assert.AreEqual(new int2(1, 2), scene.BaseParcel);
            Assert.AreEqual(2, result.SceneUrns!.Count);
        }

        [TestCase("-150,150", "bafyworld", true)]
        [TestCase("150,-150", "QmABC123", true)]
        [TestCase("-151,0", "bafyworld", false)]
        [TestCase("0,151", "bafyworld", false)]
        [TestCase("2147483647,0", "bafyworld", false)]
        [TestCase("0,-2147483648", "bafyworld", false)]
        [TestCase("0,0", "bafy\u00e9", false)]
        [TestCase("0,0", "bafy\uff11", false)]
        public async Task ValidateWorldBoundsAndEntityAlphabet(string parcel, string entityId, bool valid)
        {
            // Arrange
            pages.Enqueue(JsonConvert.SerializeObject(new { total = 1, scenes = new[] { new { entityId, parcels = new[] { parcel } } } }));

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, CancellationToken.None);
            using WorldManifest manifest = result.Manifest;

            // Assert
            Assert.AreEqual(valid, manifest.HasSceneListing);
            Assert.AreEqual(valid, result.SceneUrns != null);
        }

        [TestCase("https://dcl.dev/other")]
        [TestCase("https://other.example/worlds-content-server/world/test.eth")]
        [TestCase(WORLD + "/child")]
        [TestCase(WORLD + "?query")]
        [TestCase(WORLD + " bad")]
        [TestCase(WORLD + "#fragment")]
        [TestCase("https://dcl.dev/worlds-content-server/world/bad%2fsegment.eth")]
        [TestCase("https://dcl.dev/worlds-content-server/world/bad%2e%2e.eth")]
        [TestCase(WORLD + "\\child")]
        [TestCase("https://dcl.dev/worlds-content-server/world/..")]
        public async Task IgnoreUnrelatedOrInvalidRealms(string realm)
        {
            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(realm), about, DecentralandEnvironment.Custom, false, CancellationToken.None);

            // Assert
            Assert.IsEmpty(requests);
            Assert.IsNull(result.SceneUrns);
            Assert.IsTrue(result.Manifest.IsEmpty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task SkipListingForLocalDevelopmentOrWithoutTheGateway(bool local)
        {
            // Arrange
            if (!local)
                provider = new WorldManifestProvider(web, DecentralandUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY), discoverGenesisLayout: true);

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, local, CancellationToken.None);

            // Assert
            Assert.IsNull(result.SceneUrns);
            Assert.IsEmpty(requests);
        }

        [Test]
        public async Task FallBackToTheFirstSceneBaseWhenTheAdvertisedSpawnIsOutsideTheListing()
        {
            // Arrange
            about.spawnCoordinates = "50,50";
            pages.Enqueue(FIRST);
            pages.Enqueue(SECOND);

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, CancellationToken.None);
            using WorldManifest manifest = result.Manifest;

            // Assert
            Assert.AreEqual(1, manifest.spawn_coordinate.x);
            Assert.AreEqual(3, manifest.spawn_coordinate.y);
            about.Clear();
            Assert.IsNull(about.spawnCoordinates);
        }

        [TestCase("{\"total\":2,\"scenes\":[]}")]
        [TestCase(FIRST)]
        [TestCase("{\"total\":2,\"scenes\":[{\"entityId\":\"valid\",\"parcels\":[\"0,0\"],\"entity\":{\"metadata\":{\"scene\":{\"base\":\"9,9\"}}}}]}")]
        [TestCase("{\"total\":2,\"scenes\":[{\"entityId\":\"bad?&baseUrl=x\",\"parcels\":[\"0,0\"]}]}")]
        [TestCase("{\"total\":2,\"scenes\":[{\"entityId\":\"valid\",\"parcels\":[\"1,2\"]}]}")]
        [TestCase("{\"total\":3,\"scenes\":[{\"entityId\":\"valid\",\"parcels\":[\"0,0\"]}]}")]
        public async Task DiscardPartialResultsAndKeepOriginalPointers(string lastPage)
        {
            // Arrange
            about.configurations.scenesUrn.Add("original");
            pages.Enqueue(FIRST);
            pages.Enqueue(lastPage);

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, CancellationToken.None);

            // Assert
            Assert.AreEqual(2, requests.Count);
            Assert.IsTrue(result.Manifest.IsEmpty);
            Assert.IsNull(result.SceneUrns);
            CollectionAssert.AreEqual(new[] { "original" }, about.configurations.scenesUrn);
        }

        [TestCase("{\"total\":0,\"scenes\":[]}")]
        [TestCase("{\"total\":2147483647,\"scenes\":[{\"entityId\":\"valid\",\"parcels\":[\"0,0\"]}]}")]
        [TestCase("{\"total\":1,\"scenes\":[{\"entityId\":\"valid\",\"parcels\":null}]}")]
        [TestCase("bad json")]
        [TestCase("null")]
        public async Task ReturnAnEmptyManifestEvenWithoutAboutPointers(string page)
        {
            // Arrange
            pages.Enqueue(page);

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, CancellationToken.None);

            // Assert
            Assert.AreEqual(1, requests.Count);
            Assert.IsTrue(result.Manifest.IsEmpty);
            Assert.IsNull(result.SceneUrns);
            Assert.IsEmpty(about.configurations.scenesUrn);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task PreserveAboutOnTransportFailure(bool hasOriginal)
        {
            // Arrange
            if (hasOriginal) about.configurations.scenesUrn.Add("original");

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, CancellationToken.None);

            // Assert
            Assert.AreEqual(1, requests.Count);
            Assert.IsTrue(result.Manifest.IsEmpty);
            Assert.IsNull(result.SceneUrns);
            Assert.AreEqual(hasOriginal ? 1 : 0, about.configurations.scenesUrn.Count);
        }

        [Test]
        public async Task RejectAnOversizedPageBeforeFollowingItsOffset()
        {
            // Arrange
            var entries = new List<object>();
            for (var i = 0; i < 101; i++)
                entries.Add(new { entityId = $"bafy{i}", parcels = new[] { $"{i},0" } });
            pages.Enqueue(JsonConvert.SerializeObject(new { total = 102, scenes = entries }));

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, CancellationToken.None);

            // Assert
            Assert.AreEqual(1, requests.Count);
            Assert.IsTrue(result.Manifest.IsEmpty);
            Assert.IsNull(result.SceneUrns);
        }

        [Test]
        public async Task StopFollowingShortPagesAtThePageLimit()
        {
            // Arrange
            for (var i = 0; i < 101; i++)
                pages.Enqueue(JsonConvert.SerializeObject(new { total = 10000, scenes = new[] { new { entityId = $"bafy{i}", parcels = new[] { $"{i},0" } } } }));

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, CancellationToken.None);

            // Assert
            Assert.AreEqual(100, requests.Count);
            Assert.IsTrue(result.Manifest.IsEmpty);
            Assert.IsNull(result.SceneUrns);
        }

        [Test]
        public void PropagateCancellationBeforeFetching()
        {
            // Arrange
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            // Act / Assert
            Assert.CatchAsync<OperationCanceledException>(async () =>
            {
                await provider.FetchWorldManifestAsync(URLDomain.FromString(WORLD), about, DecentralandEnvironment.Custom, false, cts.Token);
            });
            Assert.IsEmpty(requests);
        }
    }
}
