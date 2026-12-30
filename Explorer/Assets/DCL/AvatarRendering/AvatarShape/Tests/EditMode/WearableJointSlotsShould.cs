using DCL.AvatarRendering.AvatarShape.ComputeShader;
using DCL.AvatarRendering.AvatarShape.UnityInterface;
using DCL.AvatarRendering.Loading.Assets;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DCL.AvatarRendering.AvatarShape.Tests
{
    public class WearableJointSlotsShould
    {
        private const string AVATAR_BASE_PATH = "Assets/DCL/AvatarRendering/AvatarShape/Assets/AvatarBase.prefab";
        private const int BASE_BONE_COUNT = ComputeShaderConstants.BASE_BONE_COUNT;
        private const string HEAD = "Avatar_Head";
        private const string HIPS = "Avatar_Hips";

        private readonly List<Object> createdObjects = new ();

        [TearDown]
        public void TearDown()
        {
            foreach (Object createdObject in createdObjects)
                Object.DestroyImmediate(createdObject);

            createdObjects.Clear();
        }

        [Test]
        public void ListTheSkeletonInTheOrderOfTheAvatarPrefab()
        {
            // Arrange
            AvatarBase avatarBase = AssetDatabase.LoadAssetAtPath<GameObject>(AVATAR_BASE_PATH).GetComponent<AvatarBase>();

            // Act
            string[] prefabBones = avatarBase.AvatarSkinnedMeshRenderer.bones.Select(b => b.name).ToArray();

            // Assert
            Assert.AreEqual(BASE_BONE_COUNT, WearableJointSlots.SKELETON_BONE_NAMES.Length);
            CollectionAssert.AreEqual(prefabBones, WearableJointSlots.SKELETON_BONE_NAMES);
        }

        [Test]
        public void KeepTheJointIndicesWhenTheSkeletonIsInOrder()
        {
            // Arrange
            string[] skeleton = WearableJointSlots.SKELETON_BONE_NAMES;
            string[] withExtraBones = skeleton.Append("Hair_1").Append("Hair_2").ToArray();
            string[] withRepeatedName = skeleton.Append(HEAD).ToArray();
            string[] withUnknownNames = skeleton.Select((name, i) => i % 2 == 0 ? $"Custom_{i}" : name).ToArray();

            // Act & Assert
            Assert.IsNull(WearableJointSlots.Resolve(CreateRenderer(skeleton)));
            Assert.IsNull(WearableJointSlots.Resolve(CreateRenderer(withExtraBones)));
            Assert.IsNull(WearableJointSlots.Resolve(CreateRenderer(withRepeatedName)));
            Assert.IsNull(WearableJointSlots.Resolve(CreateRenderer(withUnknownNames)));
        }

        [Test]
        public void KeepTheJointIndicesWhenAJointIsMissing()
        {
            // Arrange
            SkinnedMeshRenderer renderer = CreateRenderer(ReorderedSkeleton());
            Transform?[] bones = renderer.bones;
            bones[3] = null;
            renderer.bones = bones;

            // Act & Assert
            Assert.IsNull(WearableJointSlots.Resolve(renderer));
        }

        [Test]
        public void MatchReorderedJointsByName()
        {
            // Arrange
            string[] joints = ReorderedSkeleton();

            // Act
            int[]? slots = WearableJointSlots.Resolve(CreateRenderer(joints));

            // Assert
            Assert.IsNotNull(slots);

            for (var i = 0; i < joints.Length; i++)
                Assert.AreEqual(joints[i], WearableJointSlots.SKELETON_BONE_NAMES[slots![i]]);
        }

        [Test]
        public void PlaceExtraBonesAfterTheSkeletonInJointOrder()
        {
            // Arrange
            string[] joints = { HEAD, "Hair_1", "Hair_2", HIPS, "Tail_1", "Orphan" };

            var parents = new Dictionary<string, string> { ["Hair_1"] = HEAD, ["Hair_2"] = "Hair_1", ["Tail_1"] = HIPS };

            // Act
            int[]? slots = WearableJointSlots.Resolve(CreateRenderer(joints, parents));

            // Assert
            CollectionAssert.AreEqual(new[] { 61, BASE_BONE_COUNT, BASE_BONE_COUNT + 1, 0, BASE_BONE_COUNT + 2, WearableJointSlots.UNRESOLVED }, slots);
        }

        [Test]
        public void MoveBindPosesAndWeightsToTheirSlots()
        {
            // Arrange
            const int SPRING_BONE_OFFSET = 3;
            const int BONE_COUNT = BASE_BONE_COUNT + SPRING_BONE_OFFSET + 1;

            Mesh mesh = CreateMesh(4, new BoneWeight { boneIndex0 = 0, boneIndex1 = 1, boneIndex2 = 2, boneIndex3 = 3, weight0 = 1f });
            var buffers = new BuffersInMemory(1, BONE_COUNT);
            buffers.StartWriting();

            // Act
            buffers.CopyAllBuffers(mesh, 1, 0, 0, BONE_COUNT, SPRING_BONE_OFFSET, new[] { 61, BASE_BONE_COUNT, WearableJointSlots.UNRESOLVED, 0 });

            // Assert
            BoneWeight weight = buffers.Weights[0];
            Assert.AreEqual(61, weight.boneIndex0);
            Assert.AreEqual(BASE_BONE_COUNT + SPRING_BONE_OFFSET, weight.boneIndex1);
            Assert.AreEqual(0, weight.boneIndex2);
            Assert.AreEqual(0, weight.boneIndex3);

            Assert.AreEqual(BindPose(0), buffers.BindPoses[61]);
            Assert.AreEqual(BindPose(1), buffers.BindPoses[BASE_BONE_COUNT + SPRING_BONE_OFFSET]);
            Assert.AreEqual(BindPose(3), buffers.BindPoses[0]);
            Assert.AreEqual(Matrix4x4.identity, buffers.BindPoses[1]);
        }

        [Test]
        public void CopyBindPosesAndWeightsAsTheyAreWithoutSlots()
        {
            // Arrange
            const int BONE_COUNT = BASE_BONE_COUNT + 1;

            Mesh mesh = CreateMesh(BONE_COUNT, new BoneWeight { boneIndex0 = 5, boneIndex1 = BASE_BONE_COUNT, weight0 = 0.5f, weight1 = 0.5f });
            var buffers = new BuffersInMemory(1, BONE_COUNT);
            buffers.StartWriting();

            // Act
            buffers.CopyAllBuffers(mesh, 1, 0, 0, BONE_COUNT);

            // Assert
            Assert.AreEqual(5, buffers.Weights[0].boneIndex0);
            Assert.AreEqual(BASE_BONE_COUNT, buffers.Weights[0].boneIndex1);

            for (var i = 0; i < BONE_COUNT; i++)
                Assert.AreEqual(BindPose(i), buffers.BindPoses[i]);
        }

        private static string[] ReorderedSkeleton() =>
            WearableJointSlots.SKELETON_BONE_NAMES.OrderBy(name => name, StringComparer.Ordinal).ToArray();

        private static Matrix4x4 BindPose(int joint) =>
            Matrix4x4.Translate(new Vector3(joint + 1, 0f, 0f));

        private Mesh CreateMesh(int jointCount, BoneWeight weight)
        {
            var mesh = new Mesh
            {
                vertices = new[] { Vector3.zero },
                normals = new[] { Vector3.up },
                tangents = new[] { Vector4.one },
                boneWeights = new[] { weight },
                bindposes = Enumerable.Range(0, jointCount).Select(BindPose).ToArray(),
            };

            createdObjects.Add(mesh);
            return mesh;
        }

        private SkinnedMeshRenderer CreateRenderer(IReadOnlyList<string> joints, IReadOnlyDictionary<string, string>? parents = null)
        {
            var root = new GameObject("Wearable");
            createdObjects.Add(root);

            var bones = new Transform[joints.Count];

            for (var i = 0; i < joints.Count; i++)
            {
                bones[i] = new GameObject(joints[i]).transform;
                bones[i].SetParent(root.transform);
            }

            if (parents != null)
                foreach (Transform bone in bones)
                    if (parents.TryGetValue(bone.name, out string parentName))
                        bone.SetParent(bones.First(b => b.name == parentName));

            var meshObject = new GameObject("Mesh");
            meshObject.transform.SetParent(root.transform);

            SkinnedMeshRenderer renderer = meshObject.AddComponent<SkinnedMeshRenderer>();
            renderer.bones = bones;
            return renderer;
        }

        /// <summary>
        ///     Exposes what is written to the skinning buffers without uploading it.
        /// </summary>
        private class BuffersInMemory : ComputeSkinningBufferContainer
        {
            public NativeArray<BoneWeight> Weights => totalSkinIn;
            public NativeArray<Matrix4x4> BindPoses => bindPosesMatrix;

            public BuffersInMemory(int vertCount, int boneCount) : base(vertCount, boneCount) { }

            public override void StartWriting()
            {
                totalVertsIn = new NativeArray<Vector3>(vertCount, Allocator.Temp);
                totalNormalsIn = new NativeArray<Vector3>(vertCount, Allocator.Temp);
                totalTangentsIn = new NativeArray<Vector4>(vertCount, Allocator.Temp);
                totalSkinIn = new NativeArray<BoneWeight>(vertCount, Allocator.Temp);
                bindPosesIndexList = new NativeArray<int>(vertCount, Allocator.Temp);
                bindPosesMatrix = new NativeArray<Matrix4x4>(skinnedMeshRendererBoneCount, Allocator.Temp);
            }

            public override void EndWriting() { }
        }
    }
}
