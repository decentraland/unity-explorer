using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Ipfs;
using DCL.Landscape;
using DCL.Profiling;
using DCL.RealmNavigation;
using DCL.Utilities;
using ECS;
using ECS.SceneLifeCycle.Realm;
using Global.Dynamic;
using Global.Dynamic.Landscapes;
using NSubstitute;
using NUnit.Framework;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;

namespace Global.Tests.EditMode
{
    public class DclDevWorldShould
    {
        private const string WORLD = "https://dcl.dev/worlds-content-server/world/pixelpixie.dcl.eth";
        private const string FIRST = "{\"total\":2,\"scenes\":[{\"entityId\":\"bafyfirst\",\"parcels\":[\"1,2\",\"1,3\"],\"entity\":{\"metadata\":{\"scene\":{\"base\":\"1,3\"}}}}]}";
        private const string SECOND = "{\"total\":2,\"scenes\":[{\"entityId\":\"bafysecond\",\"parcels\":[\"-10,-8\"]}]}";

        [TestCase(RealmKind.GenesisCity)]
        [TestCase(RealmKind.LocalScene)]
        [TestCase(RealmKind.World)]
        public async Task SkipTerrainWithoutADiscoveredWorld(RealmKind kind)
        {
            var realm = Substitute.For<IRealmData>();
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(kind));
            realm.WorldManifest.Returns(WorldManifest.Empty);
            var controller = Substitute.For<IGlobalRealmController>();
            controller.RealmData.Returns(realm);
            using var genesis = new TerrainGenerator(Substitute.For<IMemoryProfiler>());
            using var worlds = new WorldTerrainGenerator();
            var landscape = new Landscape(controller, genesis, worlds, true, isDclDevGateway: true);
            landscape.TerrainLoaded += _ => Assert.Fail("Disabled terrain must not trigger rendering");

            try
            {
                var result = await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);
                Assert.AreEqual(LandscapeError.LandscapeDisabled, result.Error!.Value.State);
                Assert.IsFalse(genesis.IsTerrainGenerated);
                Assert.IsFalse(worlds.IsTerrainShown);
            }
            finally { UnityEngine.Object.DestroyImmediate(landscape.Root.gameObject); }
        }

        [TestCase("https://dcl.dev", WORLD, true)]
        [TestCase("https://dcl.dev", WORLD + "/", true)]
        [TestCase("https://dcl.dev", "https://dcl.dev", false)]
        [TestCase("https://dcl.dev", "https://other.example/worlds-content-server/world/test.eth", false)]
        [TestCase(null, WORLD, false)]
        public void ScopeDiscoveryToGatewayWorlds(string gateway, string realm, bool expected) =>
            Assert.AreEqual(expected, DclDevWorld.Matches(gateway, URLDomain.FromString(realm)));

        [Test]
        public async Task UseAllPagesForTerrainScenePointersAndSpawn()
        {
            var about = new ServerAbout { spawnCoordinates = "-10,-8" };
            about.configurations.scenesUrn.Add("stale");
            var offsets = new List<int>();
            using var manifest = await DclDevWorld.DiscoverAsync(about, offset =>
            {
                offsets.Add(offset);
                return UniTask.FromResult(offset == 0 ? FIRST : SECOND);
            }, CancellationToken.None);

            CollectionAssert.AreEqual(new[] { 0, 1 }, offsets);
            Assert.AreEqual(3, manifest.GetOccupiedParcels().Count);
            Assert.AreEqual(-10, manifest.spawn_coordinate.x);
            Assert.AreEqual(-8, manifest.spawn_coordinate.y);
            Assert.AreEqual(("bafyfirst", new int2(1, 3)), manifest.ScenesByParcel![new int2(1, 2)]);
            Assert.AreEqual("bafysecond", manifest.ScenesByParcel[new int2(-10, -8)].EntityId);
            Assert.AreEqual(2, about.configurations.scenesUrn.Count);
            Assert.AreEqual("bafysecond", IpfsHelper.ParseUrn(about.configurations.scenesUrn[1]).EntityId);
            about.Clear();
            Assert.IsEmpty(about.spawnCoordinates);
        }

        [TestCase("{\"total\":2,\"scenes\":[]}")]
        [TestCase(FIRST)]
        public void RejectIncompletePagesWithoutReplacingAbout(string page)
        {
            var about = new ServerAbout();
            about.configurations.scenesUrn.Add("original");
            Assert.CatchAsync(async () =>
            {
                using var manifest = await DclDevWorld.DiscoverAsync(about, offset => UniTask.FromResult(offset == 0 ? FIRST : page), CancellationToken.None);
            });
            CollectionAssert.AreEqual(new[] { "original" }, about.configurations.scenesUrn);
        }

        [Test]
        public void PropagateCancellationBeforeLoadingAnotherPage()
        {
            using var cts = new CancellationTokenSource();
            var about = new ServerAbout();
            Assert.CatchAsync<System.OperationCanceledException>(async () =>
            {
                using var manifest = await DclDevWorld.DiscoverAsync(about, offset =>
                {
                    Assert.AreEqual(0, offset);
                    cts.Cancel();
                    return UniTask.FromResult(FIRST);
                }, cts.Token);
            });
            Assert.IsEmpty(about.configurations.scenesUrn);
        }
    }
}
