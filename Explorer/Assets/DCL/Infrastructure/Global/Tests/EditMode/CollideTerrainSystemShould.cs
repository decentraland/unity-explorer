using DCL.Character.Components;
using DCL.Landscape;
using DCL.Landscape.Config;
using DCL.Landscape.Settings;
using DCL.Landscape.Systems;
using DCL.Profiling;
using DCL.RealmNavigation;
using DCL.Utilities;
using ECS;
using ECS.TestSuite;
using Global.Dynamic.Landscapes;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Global.Tests.EditMode
{
    public class CollideTerrainSystemShould : UnitySystemTestBase<CollideTerrainSystem>
    {
        private LandscapeData data = null!;
        private Landscape landscape = null!;
        private TerrainGenerator genesis = null!;
        private FlatWorldTerrain worlds = null!;
        private ReactiveProperty<RealmKind> realmKind = null!;

        [SetUp]
        public void SetUp()
        {
            data = ScriptableObject.CreateInstance<LandscapeData>();
            data.terrainData = ScriptableObject.CreateInstance<TerrainGenerationData>();
            data.terrainData.treeAssets = Array.Empty<LandscapeAsset>();
            genesis = new TerrainGenerator(Substitute.For<IMemoryProfiler>());
            worlds = new FlatWorldTerrain(data.terrainData);
            realmKind = new ReactiveProperty<RealmKind>(RealmKind.World);
        }

        protected override void OnTearDown()
        {
            foreach (MeshCollider collider in landscape.Root.GetComponentsInChildren<MeshCollider>())
                Object.DestroyImmediate(collider.sharedMesh);

            Object.DestroyImmediate(landscape.Root.gameObject);
            Object.DestroyImmediate(data.terrainData);
            Object.DestroyImmediate(data);
            genesis.Dispose();
            worlds.Dispose();
        }

        [TestCase(TerrainMode.DiscoveredLayoutsOnly)]
        [TestCase(TerrainMode.All)]
        public async Task DisableParcelCollidersAsSoonAsTerrainIsHidden(TerrainMode mode)
        {
            // Arrange
            MeshCollider collider = CreateParcelCollider(mode);

            // Act
            await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);

            // Assert
            Assert.IsFalse(collider.enabled);
        }

        [Test]
        public async Task StopHandlingTerrainChangesAfterDisposal()
        {
            // Arrange
            MeshCollider collider = CreateParcelCollider(TerrainMode.All);
            system.Dispose();

            // Act
            await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);
            realmKind.Value = RealmKind.GenesisCity;
            await landscape.LoadTerrainAsync(AsyncLoadProcessReport.Create(CancellationToken.None), CancellationToken.None);

            // Assert
            Assert.IsTrue(collider.enabled);
        }

        private MeshCollider CreateParcelCollider(TerrainMode mode)
        {
            var realm = Substitute.For<IRealmData>();
            realm.RealmType.Returns(realmKind);
            realm.WorldManifest.Returns(WorldManifest.Empty);
            var controller = Substitute.For<IGlobalRealmController>();
            controller.RealmData.Returns(realm);
            landscape = new Landscape(controller, genesis, worlds, mode);
            system = new CollideTerrainSystem(world, landscape, data);
            Transform player = new GameObject("Player").transform;
            player.SetParent(landscape.Root);
            player.position = new Vector3(8, 0, 8);
            world.Create(new PlayerComponent(player), new CharacterTransform(player));
            system.Update(0f);

            MeshCollider collider = landscape.Root.GetComponentInChildren<MeshCollider>();
            Assert.IsTrue(collider.enabled);
            Assert.IsNotNull(collider.sharedMesh);
            return collider;
        }

        private sealed class FlatWorldTerrain : WorldTerrainGenerator, ITerrain
        {
            private readonly TreeData trees;
            private NativeArray<byte> occupancyMap = new (1, Allocator.Persistent);

            TreeData ITerrain.Trees => trees;
            NativeArray<byte> ITerrain.OccupancyMapData => occupancyMap;
            int ITerrain.OccupancyMapSize => 1;

            public FlatWorldTerrain(TerrainGenerationData data)
            {
                typeof(WorldTerrainGenerator).GetProperty(nameof(IsTerrainShown))!.SetValue(this, true);
                trees = new TreeData(Array.Empty<int>(), data);
            }

            public new void Dispose()
            {
                occupancyMap.Dispose();
                trees.Dispose();
                base.Dispose();
            }
        }
    }
}
