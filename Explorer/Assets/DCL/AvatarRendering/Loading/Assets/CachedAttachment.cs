using DCL.Profiling;
using System;
using System.Collections.Generic;
using UnityEngine;
using Utility;

namespace DCL.AvatarRendering.Loading.Assets
{
    public readonly struct CachedAttachment : IDisposable
    {
        public readonly AttachmentRegularAsset OriginalAsset;
        public readonly GameObject Instance;
        public readonly List<Renderer> Renderers;
        public readonly bool OutlineCompatible;
        public readonly SpringBoneData[] SpringBones;
        public readonly bool UseVertexColor;

        public CachedAttachment(AttachmentRegularAsset originalAsset, GameObject instance, bool outlineCompatible, SpringBoneData[] springBones, bool useVertexColor = false)
            : this(originalAsset, instance, new List<Renderer>(), outlineCompatible, springBones, useVertexColor)
        {
            ProfilingCounters.CachedWearablesAmount.Value++;
        }

        private CachedAttachment(AttachmentRegularAsset originalAsset, GameObject instance, List<Renderer> renderers, bool outlineCompatible, SpringBoneData[] springBones, bool useVertexColor)
        {
            OriginalAsset = originalAsset;
            Instance = instance;
            Renderers = renderers;
            OutlineCompatible = outlineCompatible;
            SpringBones = springBones;
            UseVertexColor = useVertexColor;
        }

        // Instances are cached by asset, and two wearables with different flags can share one model file.
        public CachedAttachment WithUseVertexColor(bool useVertexColor) =>
            new (OriginalAsset, Instance, Renderers, OutlineCompatible, SpringBones, useVertexColor);

        public void Dispose()
        {
            OriginalAsset.Dereference();
            UnityObjectUtils.SafeDestroy(Instance);

            ProfilingCounters.CachedWearablesAmount.Value--;
        }

        public static implicit operator GameObject(CachedAttachment cachedAttachment) =>
            cachedAttachment.Instance;
    }
}
