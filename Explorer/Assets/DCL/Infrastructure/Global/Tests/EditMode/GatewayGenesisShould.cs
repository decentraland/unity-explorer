using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Browser;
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
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;

namespace Global.Tests.EditMode
{
    public class GatewayGenesisShould
    {
        private const string CITY = "https://dcl.dev";
        private const string SCENES = "[{\"id\":\"first\",\"pointers\":[\"-34,107\",\"-33,107\"]},{\"id\":\"second\",\"pointers\":[\"0,0\",\"163,59\"]}]";

        private const string RETURN_REALM = CITY + "/realm-provider-ea/main";

        [SetUp]
        public void SetUp()
        {
            FeatureFlagsConfiguration.Reset();
            FeatureFlagsConfiguration.Initialize(new FeatureFlagsConfiguration(FeatureFlagsResultDto.Empty));
        }

        [TearDown]
        public void TearDown() => FeatureFlagsConfiguration.Reset();

        [TestCase(CITY, CITY, true)]
        [TestCase(CITY, RETURN_REALM, true)]
        [TestCase(CITY, RETURN_REALM + "/", true)]
        [TestCase(CITY, RETURN_REALM + "/other", false)]
        [TestCase(CITY, RETURN_REALM + "?other", false)]
        [TestCase(null, RETURN_REALM, false)]
        [TestCase("https://DCL.DEV:443/", CITY + "/", true)]
        [TestCase(null, CITY, false)]
        [TestCase(CITY, "https://peer.decentraland.org", false)]
        [TestCase(CITY, CITY + "/worlds-content-server/world/example.dcl.eth", false)]
        [TestCase(CITY, "https://dcl.dev.example.org", false)]
        public void ScopeDiscoveryToTheGatewayAndCity(string? gateway, string realm, bool expected)
        {
            // Arrange
            var urls = Substitute.For<IDecentralandUrlsSource>();
            urls.GatewayOrigin.Returns(gateway == null ? null : new System.Uri(gateway).AbsoluteUri);
            urls.Url(DecentralandUrl.Genesis).Returns(RETURN_REALM);

            // Act
            bool matches = GatewayGenesis.IsGenesisRealm(urls, URLDomain.FromString(realm));

            // Assert
            Assert.AreEqual(expected, matches);
        }

        [TestCase("https://example.org/")]
        [TestCase("https://example.org/realm-provider-ea/main")]
        public async Task DiscoverGatewayOccupancyWithoutADeploymentSpecificRealmName(string realm)
        {
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Zone, new IRealmData.Fake(), ILaunchMode.PLAY,
                cliGatewayPrefix: "https://example.org/");
            var about = new ServerAbout();
            about.configurations.realmName = "custom-city";
            about.content.publicUrl = "https://example.org/content/";
            var web = Substitute.For<IWebRequestController>();
            string? requestedUrl = null;
            web.SendAsync<GenericGetRequest, GenericGetArguments, WorldManifestProvider.GetActiveScenesOp, (string? body, string? etag)>(
                    Arg.Do<RequestEnvelope<GenericGetRequest, GenericGetArguments>>(request => requestedUrl = request.CommonArguments.URL.Value),
                    Arg.Any<WorldManifestProvider.GetActiveScenesOp>())
               .Returns(UniTask.FromResult<(string?, string?)>((SCENES, "revision")));

            var provider = new WorldManifestProvider(web, urls, discoverGenesisLayout: true);
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(realm), about, DecentralandEnvironment.Zone, false, CancellationToken.None);
            using WorldManifest manifest = result.Manifest;

            Assert.AreEqual("https://example.org/content/entities/active/scenes", requestedUrl);
            Assert.AreEqual("revision", manifest.ActiveScenesRevision);
            Assert.AreEqual(4, manifest.GetOccupiedParcels().Count);
            Assert.IsNull(result.SceneUrns);
        }

        [Test]
        public async Task IgnoreAnIncompleteGatewayLayout()
        {
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Zone, new IRealmData.Fake(), ILaunchMode.PLAY,
                cliGatewayPrefix: "https://example.org/");
            var about = new ServerAbout();
            about.configurations.realmName = "custom-city";
            about.content.publicUrl = "https://example.org/content";
            var web = Substitute.For<IWebRequestController>();
            web.SendAsync<GenericGetRequest, GenericGetArguments, WorldManifestProvider.GetActiveScenesOp, (string? body, string? etag)>(
                    Arg.Any<RequestEnvelope<GenericGetRequest, GenericGetArguments>>(), Arg.Any<WorldManifestProvider.GetActiveScenesOp>())
               .Returns(UniTask.FromResult<(string?, string?)>(("[]", "empty")));
            var provider = new WorldManifestProvider(web, urls, discoverGenesisLayout: true);

            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString("https://example.org"), about, DecentralandEnvironment.Zone, false, CancellationToken.None);

            Assert.IsTrue(result.Manifest.IsEmpty);
            Assert.IsNull(result.SceneUrns);
            CollectionAssert.IsNotEmpty(web.ReceivedCalls());
        }

        [TestCase("https://other.example.org/content", true, false, false, false)]
        [TestCase("https://example.org/content", false, false, false, false)]
        [TestCase("https://example.org/content", true, true, false, false)]
        [TestCase("https://example.org/content", true, false, true, false)]
        [TestCase("https://example.org/content", true, false, false, true)]
        public async Task SkipGatewayDiscoveryWithoutAnEligibleCity(string content, bool enabled, bool local, bool fixedScene, bool localParcels)
        {
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Zone, new IRealmData.Fake(), ILaunchMode.PLAY,
                cliGatewayPrefix: "https://example.org/");
            var about = new ServerAbout();
            about.configurations.realmName = "custom-city";
            about.content.publicUrl = content;
            if (fixedScene) about.configurations.scenesUrn.Add("fixed");
            if (localParcels) about.configurations.localSceneParcels.Add("1,2");
            var web = Substitute.For<IWebRequestController>();
            var provider = new WorldManifestProvider(web, urls, enabled);

            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString("https://example.org"), about, DecentralandEnvironment.Zone, local, CancellationToken.None);

            Assert.IsTrue(result.Manifest.IsEmpty);
            CollectionAssert.IsEmpty(web.ReceivedCalls());
        }

        [TestCase(HttpStatusCode.OK, SCENES, SCENES, "v1")]
        [TestCase(HttpStatusCode.OK, null, "", "v1")]
        [TestCase(HttpStatusCode.NotModified, "", null, null)]
        public void ReserveCacheReuseForNotModified(HttpStatusCode status, string? body, string? expectedBody, string? expectedETag)
        {
            // Act
            var response = WorldManifestProvider.GetActiveScenesOp.ReadResponse(status, body, "v1");

            // Assert
            Assert.AreEqual(expectedBody, response.body);
            Assert.AreEqual(expectedETag, response.etag);
        }

        [TestCase(HttpStatusCode.PartialContent)]
        [TestCase(HttpStatusCode.ServiceUnavailable)]
        public void RejectResponsesThatCannotDescribeTheWholeCity(HttpStatusCode status)
        {
            // Act & Assert
            Assert.Throws<System.InvalidOperationException>(() => WorldManifestProvider.GetActiveScenesOp.ReadResponse(status, SCENES, "v1"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task RevalidateOccupancyAfterReturningFromAWorld(bool hasETag)
        {
            // Arrange
            var urls = Substitute.For<IDecentralandUrlsSource>();
            urls.IsDclDevGateway.Returns(true);
            urls.GatewayOrigin.Returns(CITY + "/");
            urls.Url(DecentralandUrl.Genesis).Returns(RETURN_REALM);
            urls.Url(DecentralandUrl.WorldServer).Returns(CITY + "/worlds-content-server/world");
            urls.Url(DecentralandUrl.ActiveScenes).Returns(CITY + "/content/entities/active/scenes");
            var web = Substitute.For<IWebRequestController>();
            var validators = new List<string?>();
            web.SendAsync<GenericGetRequest, GenericGetArguments, WorldManifestProvider.GetActiveScenesOp, (string? body, string? etag)>(
                    Arg.Do<RequestEnvelope<GenericGetRequest, GenericGetArguments>>(request =>
                    {
                        using (request.Headers(out Dictionary<string, string> headers))
                            validators.Add(headers.TryGetValue("If-None-Match", out string? etag) ? etag : null);
                    }), Arg.Any<WorldManifestProvider.GetActiveScenesOp>())
               .Returns(UniTask.FromResult<(string?, string?)>((SCENES, hasETag ? "v1" : null)),
                    UniTask.FromResult<(string?, string?)>((hasETag ? null : SCENES.Replace("0,0\",\"163,59", "163,59\",\"0,0"), null)),
                    UniTask.FromResult<(string?, string?)>((SCENES.Replace("163,59", "163,58"), hasETag ? "v2" : null)));

            var provider = new WorldManifestProvider(web, urls, discoverGenesisLayout: true);
            var about = new ServerAbout();
            about.configurations.realmName = "dcl-one-poc";

            async Task<WorldManifest> Fetch(string url) =>
                (await provider.FetchWorldManifestAsync(URLDomain.FromString(url), about, DecentralandEnvironment.Custom, false, CancellationToken.None)).Manifest;

            // Act. Each realm releases its native manifest before the next request.
            string? firstRevision;
            using (WorldManifest first = await Fetch(CITY))
                firstRevision = first.ActiveScenesRevision;

            string? secondRevision;
            bool stillOccupied;
            using (WorldManifest second = await Fetch(RETURN_REALM))
            {
                secondRevision = second.ActiveScenesRevision;
                stillOccupied = second.GetOccupiedParcels().Contains(new int2(163, 59));
            }

            using WorldManifest changed = await Fetch(RETURN_REALM);

            // Assert
            string? expectedValidator = hasETag ? "v1" : null;
            CollectionAssert.AreEqual(new[] { null, expectedValidator, expectedValidator }, validators);
            Assert.IsNotNull(firstRevision);
            if (hasETag) Assert.AreEqual("v1", firstRevision);
            Assert.AreEqual(firstRevision, secondRevision);
            Assert.IsTrue(stillOccupied);
            Assert.IsNotNull(changed.ActiveScenesRevision);
            Assert.AreNotEqual(firstRevision, changed.ActiveScenesRevision);
            if (hasETag) Assert.AreEqual("v2", changed.ActiveScenesRevision);
            Assert.IsFalse(changed.GetOccupiedParcels().Contains(new int2(163, 59)));
            Assert.IsTrue(changed.GetOccupiedParcels().Contains(new int2(163, 58)));
        }

        [TestCase(false, false)]
        [TestCase(true, true)]
        public async Task SkipDiscoveryWhenDisabledOrDevelopingLocally(bool enabled, bool local)
        {
            // Arrange
            var urls = Substitute.For<IDecentralandUrlsSource>();
            urls.IsDclDevGateway.Returns(true);
            urls.GatewayOrigin.Returns(CITY + "/");
            urls.Url(DecentralandUrl.WorldServer).Returns(CITY + "/worlds-content-server/world");
            var web = Substitute.For<IWebRequestController>();
            var provider = new WorldManifestProvider(web, urls, enabled);

            // Act
            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(CITY), new ServerAbout(), DecentralandEnvironment.Custom, local, CancellationToken.None);

            // Assert
            Assert.IsTrue(result.Manifest.IsEmpty);
            CollectionAssert.IsEmpty(web.ReceivedCalls());
        }

        [Test]
        public void UseAllPointersIncludingParcelsMissingFromTheProductionManifest()
        {
            // Act
            int2[] parcels = GatewayGenesis.ParseOccupiedParcels(SCENES, null, CancellationToken.None);

            // Assert
            CollectionAssert.AreEquivalent(new[] { new int2(-34, 107), new int2(-33, 107), int2.zero, new int2(163, 59) }, parcels);
        }

        [Test]
        public void DeduplicateEquivalentParcelCoordinates()
        {
            // Act
            int2[] parcels = GatewayGenesis.ParseOccupiedParcels("[{\"pointers\":[\"12,-7\",\"12, -7\"]}]", null, CancellationToken.None);

            // Assert
            CollectionAssert.AreEqual(new[] { new int2(12, -7) }, parcels);
        }

        [TestCase("[]")]
        [TestCase("null")]
        [TestCase("[null]")]
        [TestCase("[{\"pointers\":[]}]")]
        [TestCase("[{\"pointers\":[null]}]")]
        [TestCase("[{\"pointers\":[\"0,0\",\"bad\"]}]")]
        [TestCase("[{\"pointers\":[\"0,0\",\"999999,0\"]}]")]
        [TestCase("[{\"pointers\":[\"0,0\"]},{}]")]
        public void RejectAnIncompleteLayout(string json) =>
            Assert.Catch<JsonException>(() => GatewayGenesis.ParseOccupiedParcels(json, null, CancellationToken.None));

        [Test]
        public void StopOnCancellation() =>
            Assert.Catch<System.OperationCanceledException>(() => GatewayGenesis.ParseOccupiedParcels(SCENES, null, new CancellationToken(true)));
    }
}
