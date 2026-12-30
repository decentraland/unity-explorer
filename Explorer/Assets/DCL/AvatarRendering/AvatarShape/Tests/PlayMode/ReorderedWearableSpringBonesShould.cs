using DCL.AvatarRendering.AvatarShape.ComputeShader;
using DCL.AvatarRendering.Loading.Assets;
using ECS.StreamableLoading;
using NSubstitute;
using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.AvatarRendering.AvatarShape.Tests
{
    public class ReorderedWearableSpringBonesShould
    {
        private const int HIPS_INDEX = 0;
        private const int NECK_INDEX = 60;
        private const int HEAD_INDEX = 61;

        private GameObject original = null!;
        private GameObject avatar = null!;

        [SetUp]
        public void SetUp()
        {
            original = new GameObject("Wearable");
            avatar = new GameObject("Avatar");
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(original);
            Object.DestroyImmediate(avatar);
        }

        [Test]
        public void HangFromTheSkeletonBoneTheyAreParentedTo()
        {
            // Arrange
            Transform hips = CreateBone("Avatar_Hips", original.transform);
            Transform neck = CreateBone("Avatar_Neck", hips);
            Transform head = CreateBone("Avatar_Head", neck);
            Transform hairRoot = CreateBone("Hair_1", head);
            Transform hairTip = CreateBone("Hair_2", hairRoot);

            var mesh = new GameObject("Mesh");
            mesh.transform.SetParent(original.transform);
            mesh.AddComponent<SkinnedMeshRenderer>().bones = new[] { hips, head, hairRoot, hairTip, neck };

            var asset = new AttachmentRegularAsset(original, new List<AttachmentRegularAsset.RendererInfo>(), IStreamableRefCountData.Null.INSTANCE);

            // Act
            CachedAttachment wearable = Substitute.For<IAttachmentsAssetsCache>().InstantiateWearable(asset, avatar.transform, false);

            // Assert
            Assert.AreEqual(2, wearable.SpringBones.Length);

            Assert.AreEqual("Hair_1", wearable.SpringBones[0].ManagedTransform.name);
            Assert.IsTrue(wearable.SpringBones[0].IsRoot);
            Assert.AreEqual(HEAD_INDEX, wearable.SpringBones[0].AvatarSkeletonParentBoneIndex);

            Assert.AreEqual("Hair_2", wearable.SpringBones[1].ManagedTransform.name);
            Assert.IsFalse(wearable.SpringBones[1].IsRoot);

            CollectionAssert.AreEqual(
                new[] { HIPS_INDEX, HEAD_INDEX, ComputeShaderConstants.BASE_BONE_COUNT, ComputeShaderConstants.BASE_BONE_COUNT + 1, NECK_INDEX },
                asset.GetJointSlots(0));
        }

        private static Transform CreateBone(string name, Transform parent)
        {
            Transform bone = new GameObject(name).transform;
            bone.SetParent(parent);
            return bone;
        }
    }
}
