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

        [TestCase(TerrainMode.DiscoveredLayoutsOnly, false, LandscapeError.LandscapeDisabled)]
        [TestCase(TerrainMode.DiscoveredLayoutsOnly, true, LandscapeError.TerrainDataUnavailable)]
        [TestCase(TerrainMode.All, false, LandscapeError.LandscapeDisabled)]
        [TestCase(TerrainMode.All, true, LandscapeError.TerrainDataUnavailable)]
        public async Task NeverNotifyRenderersWithoutGeneratedTerrain(TerrainMode mode, bool hasLayout, LandscapeError expected)
        {
            // Arrange
            using WorldManifest manifest = hasLayout ? WorldManifest.CreateFromActiveScenes(new[] { int2.zero }, "revision") : WorldManifest.Empty;
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.GenesisCity));
            realm.WorldManifest.Returns(manifest);
            landscape = new Landscape(controller, genesis, worlds, mode);
            landscape.TerrainLoaded += _ => Assert.Fail("Uninitialized terrain must never reach the renderer");

            // Act
            var result = await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);

            // Assert
            Assert.AreEqual(expected, result.Error?.State);
        }

        [TestCase(TerrainMode.DiscoveredLayoutsOnly, false, "a", 0, 0)]
        [TestCase(TerrainMode.DiscoveredLayoutsOnly, true, "a", 0, 1)]
        [TestCase(TerrainMode.DiscoveredLayoutsOnly, true, "b", 1, 0)]
        [TestCase(TerrainMode.All, true, "a", 0, 1)]
        [TestCase(TerrainMode.All, true, "b", 1, 0)]
        public async Task ReuseOnlyCompleteGenesisTerrainOfTheSameRevision(TerrainMode mode, bool complete, string nextRevision, int hidden, int loaded)
        {
            // Arrange. Empty input stops regeneration before it can create GPU resources.
            WorldManifest manifest = WorldManifest.CreateFromActiveScenes(System.Array.Empty<int2>(), nextRevision);
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.GenesisCity));
            realm.WorldManifest.Returns(manifest);
            landscape = new Landscape(controller, genesis, worlds, mode);
            var data = ScriptableObject.CreateInstance<LandscapeData>();
            var generation = ScriptableObject.CreateInstance<TerrainGenerationData>();
            var texture = new Texture2D(2, 2, TextureFormat.R8, false);
            var root = new GameObject("Previous Genesis");

            try
            {
                data.RenderTrees = false;
                genesis.Initialize(generation, System.Array.Empty<int>(), data);
                genesis.SetTerrainProperty(nameof(TerrainGenerator.OccupancyMap), texture);
                genesis.SetTerrainProperty(nameof(TerrainGenerator.OccupancyMapData), texture.GetRawTextureData<byte>());
                genesis.SetTerrainProperty(nameof(TerrainGenerator.OccupancyMapSize), 2);
                if (complete)
                {
                    genesis.SetTerrainProperty(nameof(TerrainGenerator.TerrainRoot), root.transform);
                    genesis.SetTerrainProperty(nameof(TerrainGenerator.IsTerrainShown), true);
                    genesis.SetTerrainProperty(nameof(TerrainGenerator.IsTerrainGenerated), true);
                    genesis.SetTerrainProperty(nameof(TerrainGenerator.GeneratedRevision), "a");
                }

                int hiddenCount = 0, loadedCount = 0;
                landscape.TerrainHidden += _ => hiddenCount++;
                landscape.TerrainLoaded += _ => loadedCount++;

                // Act
                var result = await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);

                // Assert
                Assert.AreEqual(hidden, hiddenCount);
                Assert.AreEqual(loaded, loadedCount);
                Assert.AreEqual(loaded == 1, result.Success);
                Assert.AreEqual(loaded == 1 ? "a" : null, genesis.GeneratedRevision, "A failed rebuild must not publish a revision");
                Assert.AreEqual(loaded == 1, texture != null);
                Assert.AreEqual(loaded == 1, genesis.OccupancyMapData.IsCreated);
                Assert.AreEqual(loaded == 1 ? 2 : 0, genesis.OccupancyMapSize);
            }
            finally
            {
                manifest.Dispose();
                if (texture != null) Object.DestroyImmediate(texture);
                if (root != null) Object.DestroyImmediate(root);
                Object.DestroyImmediate(generation);
                Object.DestroyImmediate(data);
            }
        }

        [TestCase(TerrainMode.DiscoveredLayoutsOnly, false, false)]
        [TestCase(TerrainMode.DiscoveredLayoutsOnly, true, true)]
        [TestCase(TerrainMode.All, false, true)]
        public void SampleGenesisHeightOnlyWhenApplicable(TerrainMode mode, bool shown, bool expectHeight)
        {
            // Arrange
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(RealmKind.GenesisCity));
            landscape = new Landscape(controller, genesis, worlds, mode);
            using var heights = new NativeArray<byte>(new byte[] { 255, 255, 255, 255 }, Allocator.Temp);
            genesis.SetTerrainProperty(nameof(TerrainGenerator.OccupancyMapData), heights);
            genesis.SetTerrainProperty(nameof(TerrainGenerator.OccupancyMapSize), 2);
            genesis.SetTerrainProperty(nameof(TerrainGenerator.ParcelSize), 16);
            genesis.SetTerrainProperty(nameof(TerrainGenerator.MaxHeight), 100f);
            genesis.SetTerrainProperty(nameof(TerrainGenerator.IsTerrainShown), shown);

            // Act
            float height = landscape.GetHeight(0f, 0f);

            // Assert
            if (expectHeight) Assert.Greater(height, 0f);
            else Assert.AreEqual(0f, height);
        }

        [TestCase(RealmKind.World, true)]
        [TestCase(RealmKind.World, false)]
        [TestCase(RealmKind.GenesisCity, true)]
        [TestCase(RealmKind.GenesisCity, false)]
        public void CheckLocalTeleportsAgainstOnlyVisibleTerrain(RealmKind kind, bool shown)
        {
            // Arrange
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(kind));
            landscape = new Landscape(controller, genesis, worlds, TerrainMode.All);
            using var parcels = new NativeHashSet<int2>(1, Allocator.Temp);
            parcels.Add(int2.zero);
            var model = new TerrainModel(16, parcels, 1);
            ITerrain terrain = landscape.CurrentTerrain;
            terrain.GetType().GetProperty(nameof(ITerrain.TerrainModel))!.SetValue(terrain, model);
            terrain.GetType().GetProperty(nameof(ITerrain.IsTerrainShown))!.SetValue(terrain, shown);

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
            landscape = new Landscape(controller, genesis, worlds, TerrainMode.DiscoveredLayoutsOnly);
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
        public async Task SkipTerrainWithoutADiscoveredLayout(RealmKind kind)
        {
            // Arrange
            realm.RealmType.Returns(new ReactiveProperty<RealmKind>(kind));
            realm.WorldManifest.Returns(WorldManifest.Empty);
            landscape = new Landscape(controller, genesis, worlds, TerrainMode.DiscoveredLayoutsOnly);
            landscape.TerrainLoaded += _ => Assert.Fail("Disabled terrain must not trigger rendering");
            landscape.TerrainHidden += _ => Assert.Fail("Terrain that was never shown must not trigger collider cleanup");

            // Act
            var result = await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);

            // Assert
            Assert.AreEqual(LandscapeError.LandscapeDisabled, result.Error?.State);
            Assert.IsFalse(genesis.IsTerrainGenerated);
            Assert.IsFalse(worlds.IsTerrainShown);
        }

        [TestCase(true, false, false, TerrainMode.All, true, SatelliteFloorPolicy.WithColliders)]
        [TestCase(false, false, false, TerrainMode.SatelliteOnly, false, SatelliteFloorPolicy.WithColliders)]
        [TestCase(true, true, false, TerrainMode.DiscoveredLayoutsOnly, true, SatelliteFloorPolicy.VisualOnly)]
        [TestCase(false, true, false, TerrainMode.Disabled, false, SatelliteFloorPolicy.Off)]
        [TestCase(true, true, true, TerrainMode.Disabled, false, SatelliteFloorPolicy.Off)]
        [TestCase(true, false, true, TerrainMode.Disabled, false, SatelliteFloorPolicy.Off)]
        [TestCase(false, true, true, TerrainMode.Disabled, false, SatelliteFloorPolicy.Off)]
        [TestCase(false, false, true, TerrainMode.Disabled, false, SatelliteFloorPolicy.Off)]
        public async Task ApplyTerrainModeToListedWorldsAndSatelliteFloor(bool enableLandscape, bool isDclDevGateway, bool optedOut,
            TerrainMode expected, bool passesWorldModeGate, SatelliteFloorPolicy expectedFloor)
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
            Assert.AreEqual(passesWorldModeGate, landscape.TerrainEnabled);
            Assert.AreEqual(expectedFloor, landscape.FloorPolicy);
        }
    }
}
