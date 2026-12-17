using Arch.Core;
using Arch.System;
using Arch.SystemGroups;
using DCL.AvatarRendering.AvatarShape.Components;
using DCL.AvatarRendering.AvatarShape.ComputeShader;
using DCL.AvatarRendering.Loading.Assets;
using DCL.DebugUtilities.UIBindings;
using DCL.Diagnostics;
using ECS.Abstract;
using ECS.LifeCycle.Components;
using UnityEngine;

namespace DCL.AvatarRendering.AvatarShape
{
    /// <summary>
    ///     Applies the debug toggle that draws every wearable as if its metadata set <c>data.useVertexColor</c>.
    /// </summary>
    [UpdateInGroup(typeof(AvatarGroup))]
    [UpdateAfter(typeof(AvatarInstantiatorSystem))]
    [LogCategory(ReportCategory.AVATAR)]
    public partial class WearableVertexColorsDebugSystem : BaseUnityLoopSystem
    {
        private readonly ElementBinding<bool> forceVertexColors;
        private readonly ComputeShaderSkinning skinning;

        internal WearableVertexColorsDebugSystem(World world, ElementBinding<bool> forceVertexColors, ComputeShaderSkinning skinning) : base(world)
        {
            this.forceVertexColors = forceVertexColors;
            this.skinning = skinning;
        }

        protected override void Update(float t)
        {
            if (skinning.ForceVertexColors == forceVertexColors.Value) return;

            skinning.ForceVertexColors = forceVertexColors.Value;
            RefreshInstantiatedWearablesQuery(World);
        }

        // Avatars instantiated before the toggle keep their materials, so the property is set on them in place.
        [Query]
        [None(typeof(DeleteEntityIntention))]
        private void RefreshInstantiatedWearables(in AvatarShapeComponent avatarShape)
        {
            foreach (CachedAttachment wearable in avatarShape.InstantiatedWearables)
            {
                foreach (Renderer renderer in wearable.Renderers)
                {
                    if (!renderer.TryGetComponent(out MeshFilter meshFilter)) continue;

                    Material material = renderer.sharedMaterial;

                    if (!material.HasFloat(ComputeShaderConstants.USE_VERTEX_COLOR_SHADER_ID)) continue;

                    material.SetFloat(ComputeShaderConstants.USE_VERTEX_COLOR_SHADER_ID,
                        skinning.DrawsVertexColors(wearable.UseVertexColor, meshFilter.sharedMesh) ? 1f : 0f);
                }
            }
        }
    }
}
