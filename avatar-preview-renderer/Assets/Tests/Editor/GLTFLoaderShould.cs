using System.Text.RegularExpressions;
using GLTFast;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Loading.Tests
{
    public class GLTFLoaderShould
    {
        private const string PROP_NODE = "Armature_Prop";
        private const float TOLERANCE = 0.0001f;

        private GameObject _root;
        private AnimationClip _propClip;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("emote");
            _propClip = new AnimationClip { legacy = true };
            _propClip.SetCurve(PROP_NODE, typeof(Transform), "localPosition.x", AnimationCurve.Linear(0f, 0f, 1f, 1f));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_propClip);
        }

        [TestCase("Scene")]
        [TestCase("Collection")]
        [TestCase(null)]
        public void LetThePropClipMoveThePropWhateverTheSceneIsCalled(string sceneName)
        {
            // Arrange
            var scene = BeginScene(sceneName, 0, 1);
            AddNode("Armature", scene);
            var prop = AddNode(PROP_NODE, scene);

            // Destroy only works in play mode; here it logs this instead.
            LogAssert.Expect(LogType.Error, new Regex("Destroy may not be called from edit mode"));

            // Act
            GLTFLoader.Sanitize(_root.transform, scene);
            _propClip.SampleAnimation(_root, 0.5f);

            // Assert
            Assert.AreEqual(0, scene.childCount);
            Assert.AreEqual(0.5f, prop.localPosition.x, TOLERANCE);
        }

        [Test]
        public void KeepASingleRootNodeInPlace()
        {
            // Arrange
            var scene = BeginScene("Collection", 0);
            var prop = AddNode(PROP_NODE, scene);

            // Act
            GLTFLoader.Sanitize(_root.transform, scene);
            _propClip.SampleAnimation(_root, 0.5f);

            // Assert
            Assert.AreEqual(_root.transform, prop.parent);
            Assert.AreEqual(0.5f, prop.localPosition.x, TOLERANCE);
        }

        [Test]
        public void IgnoreAModelWithoutAMainScene()
        {
            // Act & Assert
            Assert.DoesNotThrow(() => GLTFLoader.Sanitize(_root.transform, null));
        }

        private Transform BeginScene(string sceneName, params uint[] rootNodes)
        {
            var instantiator = new GameObjectInstantiator(null, _root.transform);
            instantiator.BeginScene(sceneName, rootNodes);
            return instantiator.SceneTransform;
        }

        private static Transform AddNode(string name, Transform parent)
        {
            var node = new GameObject(name).transform;
            node.SetParent(parent, false);
            return node;
        }
    }
}
