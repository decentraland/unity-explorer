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
using UnityEngine;

namespace Global.Tests.EditMode
{
    public class LandscapeShould
    {
        private IRealmData realm = null!;
        private IGlobalRealmController controller = null!;
        private TerrainGenerator genesis = null!;
        private WorldTerrainGenerator worlds = null!;
        private Landscape landscape = null!;

        [SetUp]
        public void SetUp()
        {
            realm = Substitute.For<IRealmData>();
            controller = Substitute.For<IGlobalRealmController>();
            controller.RealmData.Returns(realm);
            genesis = new TerrainGenerator(Substitute.For<IMemoryProfiler>());
            worlds = new WorldTerrainGenerator();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(landscape.Root.gameObject);
            genesis.Dispose();
            worlds.Dispose();
        }

        [TestCase(RealmKind.GenesisCity)]
        [TestCase(RealmKind.LocalScene)]
        [TestCase(RealmKind.World)]
        public async Task SkipTerrainWithoutADiscoveredWorld(RealmKind kind)
        {
            // Arrange
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(kind));
            realm.WorldManifest.Returns(WorldManifest.Empty);
            landscape = new Landscape(controller, genesis, worlds, TerrainMode.WorldsOnly);
            landscape.TerrainLoaded += _ => Assert.Fail("Disabled terrain must not trigger rendering");
            landscape.TerrainHidden += _ => Assert.Fail("Terrain that was never shown must not trigger collider cleanup");

            // Act
            var result = await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);

            // Assert
            Assert.AreEqual(LandscapeError.LandscapeDisabled, result.Error?.State);
            Assert.IsFalse(genesis.IsTerrainGenerated);
            Assert.IsFalse(worlds.IsTerrainShown);
        }

        [TestCase(true, false, false, TerrainMode.All, true, true, true)]
        [TestCase(false, false, false, TerrainMode.SatelliteOnly, false, false, true)]
        [TestCase(true, true, false, TerrainMode.WorldsOnly, true, false, false)]
        [TestCase(false, true, false, TerrainMode.Disabled, false, false, false)]
        [TestCase(true, true, true, TerrainMode.Disabled, false, false, false)]
        [TestCase(true, false, true, TerrainMode.Disabled, false, false, false)]
        public async Task ApplyTerrainModeToListedWorldsGenesisAndSatelliteFloor(bool enableLandscape, bool isDclDevGateway, bool optedOut,
            TerrainMode expected, bool allowWorld, bool allowGenesis, bool allowFloor)
        {
            // Arrange
            TerrainMode mode = TerrainContainer.ResolveMode(enableLandscape, isDclDevGateway, optedOut);
            var scenes = new Dictionary<int2, ListedScene> { [int2.zero] = new ListedScene("bafyworld", int2.zero) };
            using var manifest = WorldManifest.CreateListed(scenes, int2.zero);
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.World));
            realm.WorldManifest.Returns(manifest);
            landscape = new Landscape(controller, genesis, worlds, mode);

            // Act
            var result = await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);

            // Assert
            Assert.AreEqual(expected, mode);
            Assert.AreEqual(allowWorld, result.Success);
            Assert.AreEqual(allowGenesis, landscape.GenesisTerrainEnabled);
            Assert.AreEqual(allowFloor, landscape.SatelliteFloorEnabled);
        }
    }
}
