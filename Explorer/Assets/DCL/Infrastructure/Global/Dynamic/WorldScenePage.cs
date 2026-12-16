using Newtonsoft.Json;
using System;

// ReSharper disable InconsistentNaming
namespace Global.Dynamic
{
    // Server schema: decentraland/dcl-one services/catalyst/worlds/src/scenes.rs (SceneListResponse and WorldSceneEntry).
    [Serializable]
    internal sealed class WorldScenePage
    {
        [JsonRequired] public int total;
        [JsonRequired] public Entry[] scenes = null!;

        [Serializable]
        internal sealed class Entry
        {
            [JsonRequired] public string entityId = null!;
            [JsonRequired] public string[] parcels = null!;
            public Entity? entity;
        }

        [Serializable]
        internal sealed class Entity
        {
            public Metadata? metadata;
        }

        [Serializable]
        internal sealed class Metadata
        {
            public SceneInfo? scene;
        }

        [Serializable]
        internal sealed class SceneInfo
        {
            public string? @base;
        }
    }
}
