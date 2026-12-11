#if UNITY_EDITOR
using CrdtEcsBridge.Physics;
using DCL.Diagnostics;
using DCL.Diagnostics.Tests;
using DCL.Landscape;
using DCL.Landscape.Settings;
using DCL.MapRenderer.ComponentsFactory;
using DCL.Utilities;
using ECS;
using NSubstitute;
using NUnit.Framework;
using System.Collections;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Global.Tests.PlayMode
{
    public class SatelliteFloorShould
    {
        private IRealmData realm = null!;
        private ReactiveProperty<RealmKind> kind = null!;
        private WorldManifest manifest;
        private MapRendererTextureContainer textures = null!;
        private LandscapeData data = null!;
        private SatelliteFloor? floor;

        [SetUp]
        public void SetUp()
        {
            data = AssetDatabase.LoadAssetAtPath<LandscapeData>("Assets/DCL/Landscape/Data/LandscapeData.asset");
            kind = new ReactiveProperty<RealmKind>(RealmKind.GenesisCity);
            manifest = WorldManifest.CreateFromActiveScenes(new[] { int2.zero }, "revision");
            realm = Substitute.For<IRealmData>();
            realm.RealmType.Returns(kind);
            realm.WorldManifest.Returns(manifest);
            textures = new MapRendererTextureContainer();

            for (int x = 0; x < 8; x++)
            for (int y = 0; y < 8; y++)
            {
                if (x == 7 && y == 7) continue;

                Texture2D texture = (x, y) switch
                {
                    (0, 7) => Texture2D.whiteTexture,
                    (1, 7) => Texture2D.grayTexture,
                    _ => Texture2D.blackTexture,
                };

                textures.AddChunk(new Vector2Int(x, y), texture);
            }
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            floor?.Dispose();
            manifest.Dispose();
            yield return null;
        }

        [Test]
        public void NotifyOnceWhenTheLastDistinctChunkArrives()
        {
            int completions = 0;
            textures.Completed += () => completions++;
            textures.AddChunk(Vector2Int.zero, Texture2D.whiteTexture);
            Assert.AreEqual(0, completions);

            CompleteAtlas();
            Assert.AreEqual(1, completions);
            CompleteAtlas();
            Assert.AreEqual(1, completions);
        }

        [Test]
        public void IgnoreLateTexturesAfterDisposal()
        {
            floor = new SatelliteFloor(realm, data, textures, SatelliteFloorPolicy.VisualOnly);
            floor.Dispose();
            CompleteAtlas();
            AssertFloorCount(0);
        }

        [Test]
        public void WaitForAllTexturesAndMatchTheProductionGrid()
        {
            floor = new SatelliteFloor(realm, data, textures, SatelliteFloorPolicy.VisualOnly);
            AssertFloorCount(0);

            CompleteAtlas();

            Transform root = GameObject.Find("Satellite View").transform;
            Assert.AreEqual(64, root.childCount);
            AssertTile(root, "SatelliteView 0,0", new Vector3(-2112, -0.205f, -2351.7f), Texture2D.whiteTexture);
            AssertTile(root, "SatelliteView 1,0", new Vector3(-1472, -0.205f, -2351.7f), Texture2D.grayTexture);
            AssertTile(root, "SatelliteView 7,7", new Vector3(2368, -0.205f, 2128.3f), Texture2D.blackTexture);
        }

        [Test]
        public void RequireAnActiveLayoutOnEachGenesisVisit()
        {
            kind.Value = RealmKind.World;
            floor = new SatelliteFloor(realm, data, textures, SatelliteFloorPolicy.VisualOnly);
            CompleteAtlas();
            AssertFloorCount(0);

            kind.Value = RealmKind.GenesisCity;
            GameObject root = GameObject.Find("Satellite View");
            Assert.IsNotNull(root);
            kind.Value = RealmKind.Uninitialized;
            realm.WorldManifest.Returns(WorldManifest.Empty);
            kind.Value = RealmKind.GenesisCity;
            Assert.IsFalse(root.activeSelf);

            kind.Value = RealmKind.Uninitialized;
            realm.WorldManifest.Returns(manifest);
            kind.Value = RealmKind.GenesisCity;
            Assert.IsTrue(root.activeSelf);

            foreach (RealmKind other in new[] { RealmKind.World, RealmKind.World, RealmKind.LocalScene, RealmKind.Uninitialized })
            {
                kind.Value = other;
                Assert.IsFalse(root.activeSelf);
                kind.Value = RealmKind.GenesisCity;
                AssertFloorCount(1);
                Assert.AreSame(root, GameObject.Find("Satellite View"));
                Assert.AreEqual(64, root.transform.childCount);
            }

            floor.SwitchVisibilitySetting(false);
            Assert.IsFalse(root.activeSelf);
            floor.SwitchVisibilitySetting(true);
            Assert.IsTrue(root.activeSelf);
        }

        [Test]
        public void LeaveGapsAndRaisedFloorsUnchangedForCharacterProbes()
        {
            var platform = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                platform.transform.position = new Vector3(8, 20, 8);
                Physics.SyncTransforms();
                AssertLanding();
                CompleteAtlas();
                floor = new SatelliteFloor(realm, data, textures, SatelliteFloorPolicy.VisualOnly);
                Physics.SyncTransforms();

                MeshCollider[] colliders = GameObject.Find("Satellite View").GetComponentsInChildren<MeshCollider>();
                Assert.AreEqual(64, colliders.Length);
                foreach (MeshCollider collider in colliders)
                    Assert.IsFalse(collider.enabled);

                AssertLanding();
                kind.Value = RealmKind.World;
                Physics.SyncTransforms();
                AssertLanding();
            }
            finally { Object.DestroyImmediate(platform); }
        }

        [UnityTest]
        public IEnumerator ContainTileFailureAndRetryOnTheNextRealmChange()
        {
            floor = new SatelliteFloor(realm, data, textures, SatelliteFloorPolicy.WithColliders);

            // Complete the count with an out-of-grid key so tile creation fails partway through.
            using (var reports = new MockedReportScope())
            {
                textures.AddChunk(new Vector2Int(8, 8), Texture2D.blackTexture);
                reports.Mock.Received(1).LogException(Arg.Is<System.Exception>(e => e is KeyNotFoundException), ReportCategory.LANDSCAPE, null);
            }

            Assert.IsTrue(textures.IsComplete());
            yield return null;
            AssertFloorCount(0);

            CompleteAtlas();
            kind.Value = RealmKind.Uninitialized;
            kind.Value = RealmKind.GenesisCity;
            GameObject root = GameObject.Find("Satellite View");
            Assert.AreEqual(64, root.transform.childCount);
            Assert.IsFalse(root.GetComponentInChildren<Renderer>().forceRenderingOff);
        }

        [Test]
        public void KeepProductionCollidersAcrossTravelAndTheDebugToggle()
        {
            realm.WorldManifest.Returns(WorldManifest.Empty);
            floor = new SatelliteFloor(realm, data, textures, SatelliteFloorPolicy.WithColliders);
            AssertFloorCount(0);

            CompleteAtlas();
            AssertFloorCount(1);
            GameObject root = GameObject.Find("Satellite View");
            Renderer renderer = root.GetComponentInChildren<Renderer>();
            MeshCollider collider = root.GetComponentInChildren<MeshCollider>();

            kind.Value = RealmKind.Uninitialized;
            kind.Value = RealmKind.World;
            Assert.IsTrue(renderer.forceRenderingOff);
            Assert.IsTrue(root.activeSelf);
            Assert.IsTrue(collider.enabled);

            kind.Value = RealmKind.Uninitialized;
            kind.Value = RealmKind.GenesisCity;
            Assert.IsFalse(renderer.forceRenderingOff);

            floor.SwitchVisibilitySetting(false);
            Assert.IsTrue(renderer.forceRenderingOff);
            Assert.IsTrue(root.activeSelf);
            Assert.IsTrue(collider.enabled);

            floor.SwitchVisibilitySetting(true);
            Assert.IsFalse(renderer.forceRenderingOff);
            Assert.IsTrue(collider.enabled);
        }

        [UnityTest]
        public IEnumerator ReleaseTheRootOnDisposal()
        {
            realm.WorldManifest.Returns(WorldManifest.Empty);
            CompleteAtlas();
            floor = new SatelliteFloor(realm, data, textures, SatelliteFloorPolicy.WithColliders);
            GameObject root = GameObject.Find("Satellite View");

            floor.Dispose();
            Assert.IsFalse(root.activeSelf);
            yield return null;
            Assert.IsTrue(root == null);
            kind.Value = RealmKind.World;
            kind.Value = RealmKind.GenesisCity;
            AssertFloorCount(0);
        }

        private void CompleteAtlas() =>
            textures.AddChunk(new Vector2Int(7, 7), Texture2D.blackTexture);

        private static void AssertFloorCount(int expected)
        {
            int count = 0;

            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                if (root.name == "Satellite View")
                    count++;

            Assert.AreEqual(expected, count);
        }

        private static void AssertTile(Transform root, string name, Vector3 position, Texture2D texture)
        {
            Transform tile = root.Find(name);
            Assert.Less(Vector3.Distance(position, tile.position), 0.001f);
            var block = new MaterialPropertyBlock();
            Renderer renderer = tile.GetComponent<Renderer>();
            Assert.IsFalse(renderer.forceRenderingOff);
            renderer.GetPropertyBlock(block);
            Assert.AreSame(texture, block.GetTexture("_BaseMap"));
        }

        private static void AssertLanding()
        {
            int mask = PhysicsLayers.CHARACTER_ONLY_MASK;
            Assert.IsFalse(Physics.Raycast(new Vector3(24, 30, 8), Vector3.down, 50, mask, QueryTriggerInteraction.Ignore));
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(8, 30, 8), Vector3.down, 50, mask, QueryTriggerInteraction.Ignore);
            Assert.AreEqual(1, hits.Length);
            Assert.AreEqual(20.5f, hits[0].point.y, 0.01f);
        }
    }
}
#endif
