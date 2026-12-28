using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.AvatarRendering.Loading.Assets
{
    /// <summary>
    ///     glTF lets every file list its joints in any order, while the skinning buffers are laid out in the order of the
    ///     avatar skeleton followed by the extra (spring) bones. This maps the first onto the second by bone name.
    /// </summary>
    public static class WearableJointSlots
    {
        /// <summary>
        ///     Marks an extra bone that hangs from nothing the avatar drives.
        /// </summary>
        public const int UNRESOLVED = -1;

        /// <summary>
        ///     Bones of the avatar skeleton, in the order of the AvatarBase prefab.
        /// </summary>
        internal static readonly string[] SKELETON_BONE_NAMES =
        {
            "Avatar_Hips", "Avatar_LeftUpLeg", "Avatar_LeftLeg", "Avatar_LeftFoot",
            "Avatar_LeftToeBase", "Avatar_RightUpLeg", "Avatar_RightLeg", "Avatar_RightFoot",
            "Avatar_RightToeBase", "Avatar_Spine", "Avatar_Spine1", "Avatar_Spine2",
            "Avatar_LeftShoulder", "Avatar_LeftArm", "Avatar_LeftForeArm", "Avatar_LeftHand",
            "Avatar_LeftHandThumb1", "Avatar_LeftHandThumb2", "Avatar_LeftHandThumb3", "Avatar_LeftHandThumb4",
            "Avatar_LeftHandIndex1", "Avatar_LeftHandIndex2", "Avatar_LeftHandIndex3", "Avatar_LeftHandIndex4",
            "Avatar_LeftHandMiddle1", "Avatar_LeftHandMiddle2", "Avatar_LeftHandMiddle3", "Avatar_LeftHandMiddle4",
            "Avatar_LeftHandRing1", "Avatar_LeftHandRing2", "Avatar_LeftHandRing3", "Avatar_LeftHandRing4",
            "Avatar_LeftHandPinky1", "Avatar_LeftHandPinky2", "Avatar_LeftHandPinky3", "Avatar_LeftHandPinky4",
            "Avatar_RightShoulder", "Avatar_RightArm", "Avatar_RightForeArm", "Avatar_RightHand",
            "Avatar_RightHandThumb1", "Avatar_RightHandThumb2", "Avatar_RightHandThumb3", "Avatar_RightHandThumb4",
            "Avatar_RightHandIndex1", "Avatar_RightHandIndex2", "Avatar_RightHandIndex3", "Avatar_RightHandIndex4",
            "Avatar_RightHandMiddle1", "Avatar_RightHandMiddle2", "Avatar_RightHandMiddle3", "Avatar_RightHandMiddle4",
            "Avatar_RightHandRing1", "Avatar_RightHandRing2", "Avatar_RightHandRing3", "Avatar_RightHandRing4",
            "Avatar_RightHandPinky1", "Avatar_RightHandPinky2", "Avatar_RightHandPinky3", "Avatar_RightHandPinky4",
            "Avatar_Neck", "Avatar_Head",
        };

        private static readonly Dictionary<string, int> SKELETON_INDEX_BY_NAME = BuildSkeletonIndexByName();

        /// <summary>
        ///     Returns the slot of every joint of the renderer: the index in the avatar skeleton for a skeleton bone,
        ///     the skeleton length onwards, in joint order, for an extra bone, or <see cref="UNRESOLVED" />.
        ///     Returns null when no skeleton bone is out of place, so the joint indices can be used as they are.
        /// </summary>
        public static int[]? Resolve(SkinnedMeshRenderer renderer)
        {
            Transform?[] joints = renderer.bones;
            var slots = new int[joints.Length];
            var inSkeletonOrder = true;

            Span<bool> assigned = stackalloc bool[SKELETON_BONE_NAMES.Length];

            for (var i = 0; i < joints.Length; i++)
            {
                Transform? joint = joints[i];

                // Without every name there is nothing reliable to match by.
                if (joint == null) return null;

                // A repeated name is an extra bone: only the first one stands for the skeleton bone.
                if (SKELETON_INDEX_BY_NAME.TryGetValue(joint.name, out int skeletonIndex) && !assigned[skeletonIndex])
                {
                    assigned[skeletonIndex] = true;
                    slots[i] = skeletonIndex;
                    inSkeletonOrder &= skeletonIndex == i;
                }
                else
                    slots[i] = UNRESOLVED;
            }

            if (inSkeletonOrder) return null;

            AssignExtraBones(joints, slots);
            return slots;
        }

        private static void AssignExtraBones(Transform?[] joints, int[] slots)
        {
            int nextSlot = SKELETON_BONE_NAMES.Length;

            for (var i = 0; i < joints.Length; i++)
            {
                if (slots[i] != UNRESOLVED) continue;

                int parentJoint = Array.IndexOf(joints, joints[i]!.parent);

                if (parentJoint >= 0 && slots[parentJoint] != UNRESOLVED)
                    slots[i] = nextSlot++;
            }
        }

        private static Dictionary<string, int> BuildSkeletonIndexByName()
        {
            var indexByName = new Dictionary<string, int>(SKELETON_BONE_NAMES.Length);

            for (var i = 0; i < SKELETON_BONE_NAMES.Length; i++)
                indexByName.Add(SKELETON_BONE_NAMES[i], i);

            return indexByName;
        }
    }
}
