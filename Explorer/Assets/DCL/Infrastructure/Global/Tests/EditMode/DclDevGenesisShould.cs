using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Ipfs;
using DCL.Landscape;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Profiling;
using DCL.RealmNavigation;
using DCL.Utilities;
using DCL.WebRequests;
using ECS;
using ECS.SceneLifeCycle.Realm;
using Global.Dynamic;
using Global.Dynamic.Landscapes;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;

namespace Global.Tests.EditMode
{
    public class DclDevGenesisShould
    {
        private const string CITY = "https://dcl.dev";
        private const string SCENES = "[{\"id\":\"first\",\"pointers\":[\"-34,107\",\"-33,107\"]},{\"id\":\"second\",\"pointers\":[\"0,0\",\"163,59\"]}]";

        private const string RETURN_REALM = CITY + "/realm-provider-ea/main";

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
            var urls = Substitute.For<IDecentralandUrlsSource>();
            urls.IsDclDevGateway.Returns(AppArgs.DclDevGateway.IsOrigin(gateway));
            urls.Url(DecentralandUrl.Genesis).Returns(RETURN_REALM);
            Assert.AreEqual(expected, DclDevGenesis.IsGenesisRealm(urls, URLDomain.FromString(realm)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task RevalidateOccupancyAfterReturningFromAWorld(bool hasETag)
        {
            var urls = Substitute.For<IDecentralandUrlsSource>();
            urls.IsDclDevGateway.Returns(true);
            urls.Url(DecentralandUrl.Genesis).Returns(RETURN_REALM);
            urls.Url(DecentralandUrl.WorldServer).Returns(CITY + "/worlds-content-server/world");
            urls.Url(DecentralandUrl.ActiveScenes).Returns(CITY + "/content/entities/active/scenes");
            var web = Substitute.For<IWebRequestController>();
            web.SendAsync<GenericGetRequest, GenericGetArguments, WorldManifestProvider.ActiveScenesOp, (string? body, string? etag)>(
                    Arg.Any<RequestEnvelope<GenericGetRequest, GenericGetArguments>>(), Arg.Any<WorldManifestProvider.ActiveScenesOp>())
               .Returns(UniTask.FromResult<(string?, string?)>((SCENES, hasETag ? "v1" : null)),
                    UniTask.FromResult<(string?, string?)>((hasETag ? null : SCENES.Replace("0,0\",\"163,59", "163,59\",\"0,0"), null)),
                    UniTask.FromResult<(string?, string?)>((SCENES.Replace("163,59", "163,58"), hasETag ? "v2" : null)));

            var provider = new WorldManifestProvider(web, urls, enableGenesisTerrain: true);
            var about = new ServerAbout();
            about.configurations.realmName = "dcl-one-poc";

            async Task<WorldManifest> Fetch(string url) =>
                (await provider.FetchWorldManifestAsync(URLDomain.FromString(url), about, DecentralandEnvironment.Custom, false, CancellationToken.None)).Manifest;

            string? firstRevision;
            using (WorldManifest first = await Fetch(CITY))
                firstRevision = first.ActiveScenesRevision;

            Assert.IsNotNull(firstRevision);
            if (hasETag) Assert.AreEqual("v1", firstRevision);

            using (WorldManifest second = await Fetch(RETURN_REALM))
            {
                Assert.AreEqual(firstRevision, second.ActiveScenesRevision);
                Assert.IsTrue(second.GetOccupiedParcels().Contains(new int2(163, 59)));
            }

            using WorldManifest changed = await Fetch(RETURN_REALM);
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
            var urls = Substitute.For<IDecentralandUrlsSource>();
            urls.IsDclDevGateway.Returns(true);
            urls.Url(DecentralandUrl.WorldServer).Returns(CITY + "/worlds-content-server/world");
            var web = Substitute.For<IWebRequestController>();
            var provider = new WorldManifestProvider(web, urls, enabled);

            var result = await provider.FetchWorldManifestAsync(URLDomain.FromString(CITY), new ServerAbout(), DecentralandEnvironment.Custom, local, CancellationToken.None);
            Assert.IsTrue(result.Manifest.IsEmpty);
            CollectionAssert.IsEmpty(web.ReceivedCalls());
        }

        [Test]
        public void UseAllPointersIncludingParcelsMissingFromTheProductionManifest()
        {
            int2[] parcels = DclDevGenesis.ParseOccupiedParcels(SCENES, null, CancellationToken.None);
            CollectionAssert.AreEquivalent(new[] { new int2(-34, 107), new int2(-33, 107), int2.zero, new int2(163, 59) }, parcels);
        }

        [Test]
        public void DeduplicateEquivalentParcelCoordinates()
        {
            int2[] parcels = DclDevGenesis.ParseOccupiedParcels("[{\"pointers\":[\"12,-7\",\"12, -7\"]}]", null, CancellationToken.None);
            CollectionAssert.AreEqual(new[] { new int2(12, -7) }, parcels);
        }

        [TestCase(false, LandscapeError.LandscapeDisabled)]
        [TestCase(true, LandscapeError.TerrainDataUnavailable)]
        public async Task NeverNotifyRenderersWithoutGeneratedTerrain(bool hasLayout, LandscapeError expected)
        {
            WorldManifest manifest = hasLayout ? WorldManifest.CreateFromActiveScenes(new[] { int2.zero }, "revision") : WorldManifest.Empty;

            var realm = Substitute.For<IRealmData>();
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.GenesisCity));
            realm.WorldManifest.Returns(manifest);
            var controller = Substitute.For<IGlobalRealmController>();
            controller.RealmData.Returns(realm);
            using var genesis = new TerrainGenerator(Substitute.For<IMemoryProfiler>());
            using var worlds = new WorldTerrainGenerator();
            var landscape = new Landscape(controller, genesis, worlds, TerrainMode.DclDev);
            landscape.TerrainLoaded += _ => Assert.Fail("Uninitialized terrain must never reach the renderer");

            try
            {
                var result = await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);
                Assert.AreEqual(expected, result.Error?.State);
            }
            finally
            {
                manifest.Dispose();
                UnityEngine.Object.DestroyImmediate(landscape.Root.gameObject);
            }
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
            Assert.Catch<JsonException>(() => DclDevGenesis.ParseOccupiedParcels(json, null, CancellationToken.None));

        [Test]
        public void StopOnCancellation() =>
            Assert.Catch<System.OperationCanceledException>(() => DclDevGenesis.ParseOccupiedParcels(SCENES, null, new CancellationToken(true)));
    }
}
