using DCL.AvatarRendering.AvatarShape.Components;
using DCL.AvatarRendering.AvatarShape.ComputeShader;
using DCL.AvatarRendering.AvatarShape.Rendering.TextureArray;
using DCL.AvatarRendering.Wearables.Helpers;
using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.AvatarRendering.AvatarShape.Tests
{
    public class AvatarMaterialConfigurationShould
    {
        private static readonly int[] RESOLUTIONS = { 256, 512 };

        private AvatarMaterialPoolHandler poolHandler = null!;
        private Material toonMaterial = null!;
        private Material originalMaterial = null!;
        private GameObject rendererGameObject = null!;
        private Renderer renderer = null!;

        [SetUp]
        public void SetUp()
        {
            var defaultTextures = new Dictionary<TextureArrayKey, Texture>();

            foreach (int resolution in RESOLUTIONS)
            {
                Texture bc7 = new Texture2D(resolution, resolution, TextureArrayConstants.DEFAULT_BASEMAP_TEXTURE_FORMAT, false, false);
                Texture bc5 = new Texture2D(resolution, resolution, TextureArrayConstants.DEFAULT_NORMALMAP_TEXTURE_FORMAT, false, false);

                defaultTextures[new TextureArrayKey(TextureArrayConstants.MAINTEX_ARR_TEX_SHADER, resolution)] = bc7;
                defaultTextures[new TextureArrayKey(TextureArrayConstants.BASE_MAP_TEX_ARR, resolution)] = bc7;
                defaultTextures[new TextureArrayKey(TextureArrayConstants.NORMAL_MAP_TEX_ARR, resolution)] = bc5;
                defaultTextures[new TextureArrayKey(TextureArrayConstants.EMISSIVE_MAP_TEX_ARR, resolution)] = bc7;
            }

            toonMaterial = new Material(Shader.Find(TextureArrayConstants.TOON_SHADER));
            poolHandler = new AvatarMaterialPoolHandler(new List<Material> { toonMaterial }, 1, new TextureArrayContainerFactory(defaultTextures));

            originalMaterial = new Material(Shader.Find("DCL/Universal Render Pipeline/Lit"));
            rendererGameObject = new GameObject("Wearable");
            renderer = rendererGameObject.AddComponent<MeshRenderer>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(rendererGameObject);
            Object.DestroyImmediate(originalMaterial);
            Object.DestroyImmediate(toonMaterial);
        }

        [TestCase(true, 1f)]
        [TestCase(false, 0f)]
        public void SetTheVertexColorFlagOnTheMaterial(bool useVertexColor, float expected)
        {
            // Act
            AvatarCustomSkinningComponent.MaterialSetup setup = SetupMaterial(useVertexColor);

            // Assert
            Assert.AreEqual(expected, setup.usedMaterial.GetFloat(ComputeShaderConstants.USE_VERTEX_COLOR_SHADER_ID));
        }

        [Test]
        public void ClearTheVertexColorFlagWhenThePooledMaterialIsReused()
        {
            // Arrange
            AvatarCustomSkinningComponent.MaterialSetup first = SetupMaterial(true);
            poolHandler.Release(first);

            // Act
            AvatarCustomSkinningComponent.MaterialSetup second = SetupMaterial(false);

            // Assert
            Assert.AreSame(first.usedMaterial, second.usedMaterial);
            Assert.AreEqual(0f, second.usedMaterial.GetFloat(ComputeShaderConstants.USE_VERTEX_COLOR_SHADER_ID));
        }

        private AvatarCustomSkinningComponent.MaterialSetup SetupMaterial(bool useVertexColor) =>
            AvatarMaterialConfiguration.SetupMaterial(renderer, originalMaterial, 0, poolHandler, new AvatarShapeComponent("name", "id"),
                new FacialFeaturesTextures(new Dictionary<string, Dictionary<int, Texture>>()), useVertexColor);
    }
}
