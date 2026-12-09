using DCL.Landscape;
using DCL.Landscape.Settings;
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
using Unity.Collections;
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

        [Test]
        public async Task DeactivateGenesisRootWhenShowWasInterruptedBeforeVisibilityWasPublished()
        {
            // Arrange
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.World));
            realm.WorldManifest.Returns(WorldManifest.Empty);
            landscape = new Landscape(controller, genesis, worlds, TerrainMode.All);
            var data = ScriptableObject.CreateInstance<LandscapeData>();
            var generation = ScriptableObject.CreateInstance<TerrainGenerationData>();
            var root = new GameObject("Partially shown Genesis");

            try
            {
                genesis.Initialize(generation, System.Array.Empty<int>(), data);
                typeof(TerrainGenerator).GetProperty(nameof(TerrainGenerator.TerrainRoot))!.SetValue(genesis, root.transform);
                Assert.IsFalse(genesis.IsTerrainShown);
                landscape.TerrainHidden += _ => Assert.Fail("Unpublished terrain did not have active colliders");

                // Act
                await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);

                // Assert
                Assert.IsFalse(root.activeSelf);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(generation);
                Object.DestroyImmediate(data);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CheckLocalTeleportsAgainstOnlyVisibleWorldTerrain(bool shown)
        {
            // Arrange
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.World));
            landscape = new Landscape(controller, genesis, worlds, TerrainMode.WorldsOnly);
            using var parcels = new NativeHashSet<int2>(1, Allocator.Temp);
            parcels.Add(int2.zero);
            var model = new TerrainModel(16, parcels, 1);
            typeof(WorldTerrainGenerator).GetProperty(nameof(WorldTerrainGenerator.TerrainModel))!.SetValue(worlds, model);
            typeof(WorldTerrainGenerator).GetProperty(nameof(WorldTerrainGenerator.IsTerrainShown))!.SetValue(worlds, shown);

            // Act
            var result = landscape.IsParcelInsideTerrain(new Vector2Int(100, 100), true);

            // Assert
            Assert.AreEqual(!shown, result.Success);
        }

        [Test]
        public void IgnoreHeightFromAPreviousWorldWhileItsTerrainIsHidden()
        {
            // Arrange
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.World));
            landscape = new Landscape(controller, genesis, worlds, TerrainMode.WorldsOnly);
            using var heights = new NativeArray<byte>(new byte[] { 255, 255, 255, 255 }, Allocator.Temp);
            typeof(WorldTerrainGenerator).GetProperty(nameof(WorldTerrainGenerator.OccupancyMapData))!.SetValue(worlds, heights);
            typeof(WorldTerrainGenerator).GetProperty(nameof(WorldTerrainGenerator.OccupancyMapSize))!.SetValue(worlds, 2);
            typeof(WorldTerrainGenerator).GetProperty(nameof(WorldTerrainGenerator.ParcelSize))!.SetValue(worlds, 16);
            typeof(WorldTerrainGenerator).GetProperty(nameof(WorldTerrainGenerator.MaxHeight))!.SetValue(worlds, 100f);
            typeof(WorldTerrainGenerator).GetProperty(nameof(WorldTerrainGenerator.IsInitialized))!.SetValue(worlds, true);
            worlds.SwitchVisibility(true);
            Assert.Greater(landscape.GetHeight(0f, 0f), 0f);

            // Act
            worlds.Hide();

            // Assert
            Assert.AreEqual(0f, landscape.GetHeight(0f, 0f));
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
            TerrainMode expected, bool passesWorldModeGate, bool allowGenesis, bool allowFloor)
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
            Assert.AreEqual(passesWorldModeGate, result.Success, "This checks the mode gate with an uninitialized World generator.");
            Assert.AreEqual(allowGenesis, landscape.GenesisTerrainEnabled);
            Assert.AreEqual(allowFloor, landscape.SatelliteFloorEnabled);
        }
    }
}
