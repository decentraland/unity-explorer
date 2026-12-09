using CommunicationData.URLHelpers;
using DCL.Landscape;
using DCL.Profiling;
using DCL.RealmNavigation;
using DCL.Utilities;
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

        [TestCase(CITY, CITY, true)]
        [TestCase("https://DCL.DEV:443/", CITY + "/", true)]
        [TestCase(null, CITY, false)]
        [TestCase(CITY, "https://peer.decentraland.org", false)]
        [TestCase(CITY, CITY + "/worlds-content-server/world/example.dcl.eth", false)]
        [TestCase(CITY, "https://dcl.dev.example.org", false)]
        public void ScopeDiscoveryToTheGatewayAndCity(string gateway, string realm, bool expected) =>
            Assert.AreEqual(expected, DclDevGenesis.Matches(gateway, URLDomain.FromString(realm)));

        [Test]
        public void UseAllPointersIncludingParcelsMissingFromTheProductionManifest()
        {
            int2[] parcels = DclDevGenesis.Parse(SCENES, CancellationToken.None);
            CollectionAssert.AreEquivalent(new[] { new int2(-34, 107), new int2(-33, 107), int2.zero, new int2(163, 59) }, parcels);
        }

        [Test]
        public void DeduplicateEquivalentParcelCoordinates()
        {
            int2[] parcels = DclDevGenesis.Parse("[{\"pointers\":[\"12,-7\",\"12, -7\"]}]", CancellationToken.None);
            CollectionAssert.AreEqual(new[] { new int2(12, -7) }, parcels);
        }

        [TestCase(false, LandscapeError.LandscapeDisabled)]
        [TestCase(true, LandscapeError.TerrainDataUnavailable)]
        public async Task NeverNotifyRenderersWithoutGeneratedTerrain(bool hasLayout, LandscapeError expected)
        {
            WorldManifest manifest = hasLayout ? WorldManifest.Create(new[] { int2.zero }) : WorldManifest.Empty;
            if (hasLayout) manifest.ActiveScenesRevision = "revision";

            var realm = Substitute.For<IRealmData>();
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.GenesisCity));
            realm.WorldManifest.Returns(manifest);
            var controller = Substitute.For<IGlobalRealmController>();
            controller.RealmData.Returns(realm);
            using var genesis = new TerrainGenerator(Substitute.For<IMemoryProfiler>());
            using var worlds = new WorldTerrainGenerator();
            var landscape = new Landscape(controller, genesis, worlds, true, isDclDevGateway: true);
            landscape.TerrainLoaded += _ => Assert.Fail("Uninitialized terrain must never reach the renderer");

            try
            {
                var result = await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);
                Assert.AreEqual(expected, result.Error!.Value.State);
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
            Assert.Catch<JsonException>(() => DclDevGenesis.Parse(json, CancellationToken.None));

        [Test]
        public void StopOnCancellation() =>
            Assert.Catch<System.OperationCanceledException>(() => DclDevGenesis.Parse(SCENES, new CancellationToken(true)));
    }
}
