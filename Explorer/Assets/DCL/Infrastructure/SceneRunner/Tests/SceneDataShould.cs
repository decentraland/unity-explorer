using CommunicationData.URLHelpers;
using DCL.Ipfs;
using DCL.SceneRunner.Scene;
using DCL.WebRequests;
using NUnit.Framework;
using SceneRunner.Scene;
using System;
using System.Collections.Generic;
using UnityEngine;
using Utility;

namespace SceneRunner.Tests
{
    public class SceneDataShould
    {
        private const string CONTENT_BASE = "http://127.0.0.1:8000/content/contents/";

        [TestCase("https://example.com/video.mp4", CommonArguments.SchemePolicy.HttpsOnly, true)]
        [TestCase("https://example.com/video.mp4", CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase("http://example.com/video.mp4", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("http://localhost:3000/video.mp4", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("https://192.168.1.10/video.mp4", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("http://localhost:3000/video.mp4", CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase("http://localhost:8123/video.mp4", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("file:///unused.png", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("file:///unused.png", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("missing.png", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        public void ResolveOnlyMediaAddressesAvailableToScene(string url, CommonArguments.SchemePolicy policy, bool expected)
        {
            // Arrange
            SceneData sceneData = CreateSceneData(policy);

            // Act
            bool isResolved = sceneData.TryGetMediaUrl(url, out URLAddress result);

            // Assert
            Assert.That(isResolved, Is.EqualTo(expected));
            Assert.That(result.Value, Is.EqualTo(expected ? url : URLAddress.EMPTY.Value));
        }

        [TestCase("http://example.com/image.png", CommonArguments.SchemePolicy.HttpsOnly, true)]
        [TestCase("https://example.com/image.png", CommonArguments.SchemePolicy.HttpsOnly, true)]
        [TestCase("http://localhost:3000/image.png", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("http://localhost:3000/image.png", CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase("file:///unused.png", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("missing.png", CommonArguments.SchemePolicy.HttpsOnly, false)]
        public void ResolveImagesWithPublicHttpAddress(string url, CommonArguments.SchemePolicy policy, bool expected)
        {
            // Arrange
            SceneData sceneData = CreateSceneData(policy);

            // Act
            bool isResolved = sceneData.TryGetImageUrl(url, out URLAddress result);

            // Assert
            Assert.That(isResolved, Is.EqualTo(expected));
            Assert.That(result.Value, Is.EqualTo(expected ? url : URLAddress.EMPTY.Value));
        }

        [TestCase(CONTENT_BASE, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("https://example.com/contents/", CommonArguments.SchemePolicy.HttpsOnly)]
        public void LimitSceneFilesToTheRulesTheirAddressNeeds(string contentBase, CommonArguments.SchemePolicy expected)
        {
            // Arrange
            SceneData sceneData = CreateSceneData(CommonArguments.SchemePolicy.HttpsOnly, contentBase);

            // Act & Assert
            Assert.That(sceneData.PolicyFor($"{contentBase}hash"), Is.EqualTo(expected));
        }

        [Test]
        public void ResolveMediaFromSceneContentUnderAnyRules([Values] CommonArguments.SchemePolicy policy)
        {
            // Arrange
            SceneData sceneData = CreateSceneData(policy);

            // Act
            bool isResolved = sceneData.TryGetMediaUrl("images/icon.png", out URLAddress result);
            bool isImageResolved = sceneData.TryGetImageUrl("images/icon.png", out URLAddress image);

            // Assert
            Assert.That(isResolved, Is.True);
            Assert.That(isImageResolved, Is.True);
            Assert.That(result.Value, Is.EqualTo($"{CONTENT_BASE}hash"));
            Assert.That(image.Value, Is.EqualTo(result.Value));
        }

        [TestCase(CONTENT_BASE + "hash", CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("http://127.0.0.1:8000/other", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase("https://example.com/icon.png", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase("https://example.com/?a=" + CONTENT_BASE, CommonArguments.SchemePolicy.HttpsOnly)]
        public void ApplyContentRulesOnlyToSceneFiles(string url, CommonArguments.SchemePolicy expected)
        {
            // Arrange
            SceneData sceneData = CreateSceneData(CommonArguments.SchemePolicy.HttpsOnly);

            // Act & Assert
            Assert.That(sceneData.PolicyFor(url), Is.EqualTo(expected));
        }

        private static SceneData CreateSceneData(CommonArguments.SchemePolicy requestPolicy, string contentBase = CONTENT_BASE)
        {
            var content = new SceneHashedContent(new[] { new ContentDefinition { file = "images/icon.png", hash = "hash" } }, URLDomain.FromString(contentBase));
            var definition = new SceneEntityDefinition("test-scene", new SceneMetadata { allowedMediaHostnames = new List<string>() });

            return new SceneData(content, definition, Vector2Int.zero, default(ParcelMathHelper.SceneGeometry), Array.Empty<Vector2Int>(), StaticSceneMessages.EMPTY,
                ISSDescriptor.NONE, requestPolicy, CommonArguments.SchemePolicy.HttpOrHttps);
        }
    }
}
