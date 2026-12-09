using DCL.Landscape;
using DCL.Landscape.Settings;
using DCL.Landscape.Systems;
using DCL.Profiling;
using ECS.TestSuite;
using NSubstitute;
using NUnit.Framework;
using System.Reflection;
using Unity.Jobs;
using UnityEngine;

namespace Global.Tests.EditMode
{
    public class LandscapeMiscCullingSystemShould : UnitySystemTestBase<LandscapeMiscCullingSystem>
    {
        [Test]
        public void CullOnlyTheReplacementCliffsAndWaterAfterRegeneration()
        {
            // Arrange
            using var generator = new TerrainGenerator(Substitute.For<IMemoryProfiler>());
            var data = ScriptableObject.CreateInstance<LandscapeData>();
            var first = new GameObject("First terrain");
            var second = new GameObject("Replacement terrain");

            try
            {
                system = new LandscapeMiscCullingSystem(world, data, generator);
                system.Initialize();
                SetTerrain(first, 1);
                system.Update(0f);

                // Act. Replace the root while the first pair of jobs can still be in flight.
                Object.DestroyImmediate(first);
                SetTerrain(second, 2);
                system.Update(0f);
                CompleteJob("cliffsJobHandle");
                CompleteJob("waterJobHandle");
                system.Update(0f);

                // Assert. All three renderers are beyond the detail distance.
                MeshRenderer[] renderers = second.GetComponentsInChildren<MeshRenderer>();
                Assert.AreEqual(3, renderers.Length);
                foreach (MeshRenderer renderer in renderers)
                    Assert.IsTrue(renderer.forceRenderingOff, renderer.name);
            }
            finally
            {
                if (first != null) Object.DestroyImmediate(first);
                Object.DestroyImmediate(second);
                Object.DestroyImmediate(data);
            }

            void SetTerrain(GameObject root, int cliffCount)
            {
                var cliffs = new Transform[cliffCount];
                for (int i = 0; i < cliffCount; i++)
                    cliffs[i] = CreateChunk(root.transform, $"Cliff {i}");

                generator.SetTerrainProperty(nameof(TerrainGenerator.TerrainRoot), root.transform);
                generator.SetTerrainProperty(nameof(TerrainGenerator.Cliffs), cliffs);
                generator.SetTerrainProperty(nameof(TerrainGenerator.Ocean), CreateChunk(root.transform, "Water"));
                generator.SetTerrainProperty(nameof(TerrainGenerator.IsTerrainShown), true);
            }
        }

        private static Transform CreateChunk(Transform parent, string name)
        {
            var chunk = new GameObject(name);
            chunk.transform.SetParent(parent);
            chunk.AddComponent<MeshRenderer>().bounds = new Bounds(Vector3.right * 1000f, Vector3.one);
            return chunk.transform;
        }

        private void CompleteJob(string name)
        {
            var field = typeof(LandscapeMiscCullingSystem).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new System.MissingFieldException(nameof(LandscapeMiscCullingSystem), name);
            var job = (JobHandle)field.GetValue(system);
            job.Complete();
        }
    }
}
