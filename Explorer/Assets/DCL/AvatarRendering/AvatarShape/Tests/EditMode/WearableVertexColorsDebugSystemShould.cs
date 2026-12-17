using DCL.AvatarRendering.AvatarShape.Components;
using DCL.AvatarRendering.AvatarShape.ComputeShader;
using DCL.AvatarRendering.AvatarShape.Rendering.TextureArray;
using DCL.AvatarRendering.Loading.Assets;
using DCL.DebugUtilities.UIBindings;
using ECS.TestSuite;
using NUnit.Framework;
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DCL.AvatarRendering.AvatarShape.Tests
{
    public class WearableVertexColorsDebugSystemShould : UnitySystemTestBase<WearableVertexColorsDebugSystem>
    {
        private ElementBinding<bool> forceVertexColors = null!;
        private GameObject wearable = null!;
        private Material material = null!;
        private Mesh mesh = null!;

        [SetUp]
        public void SetUp()
        {
            forceVertexColors = new ElementBinding<bool>(false);
            system = new WearableVertexColorsDebugSystem(world, forceVertexColors, new ComputeShaderSkinning());

            mesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.up, Vector3.right },
                triangles = new[] { 0, 1, 2 },
            };

            material = new Material(Shader.Find(TextureArrayConstants.TOON_SHADER));

            wearable = new GameObject("Wearable");
            wearable.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = wearable.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;

            var attachment = new CachedAttachment(null!, wearable, true, Array.Empty<SpringBoneData>());
            attachment.Renderers.Add(renderer);

            var avatarShape = new AvatarShapeComponent("name", "id");
            avatarShape.InstantiatedWearables.Add(attachment);
            world.Create(avatarShape);
        }

        protected override void OnTearDown()
        {
            Object.DestroyImmediate(wearable);
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(mesh);
        }

        [Test]
        public void DrawTheVertexColorsOfAnInstantiatedWearableWhenForced()
        {
            // Arrange
            mesh.colors = new[] { Color.black, Color.black, Color.black };

            // Act
            forceVertexColors.Value = true;
            system.Update(0);

            // Assert
            Assert.AreEqual(1f, material.GetFloat(ComputeShaderConstants.USE_VERTEX_COLOR_SHADER_ID));
        }

        [Test]
        public void RestoreTheWearableFlagWhenNoLongerForced()
        {
            // Arrange
            mesh.colors = new[] { Color.black, Color.black, Color.black };
            forceVertexColors.Value = true;
            system.Update(0);

            // Act
            forceVertexColors.Value = false;
            system.Update(0);

            // Assert
            Assert.AreEqual(0f, material.GetFloat(ComputeShaderConstants.USE_VERTEX_COLOR_SHADER_ID));
        }

        [Test]
        public void LeaveAMeshWithoutVertexColorsAlone()
        {
            // Act
            forceVertexColors.Value = true;
            system.Update(0);

            // Assert
            Assert.AreEqual(0f, material.GetFloat(ComputeShaderConstants.USE_VERTEX_COLOR_SHADER_ID));
        }
    }
}
