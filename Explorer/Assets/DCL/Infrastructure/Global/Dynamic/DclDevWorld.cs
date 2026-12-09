using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Ipfs;
using ECS;
using Global.AppArgs;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Mathematics;

namespace Global.Dynamic
{
    internal static class DclDevWorld
    {
        private const string WORLD_ROOT = DclDevGateway.ORIGIN + "/worlds-content-server/world/";

        internal static bool Matches(string? gateway, URLDomain realm)
        {
            if (!DclDevGateway.IsOrigin(gateway) || !realm.Value.StartsWith(WORLD_ROOT, StringComparison.OrdinalIgnoreCase))
                return false;

            string name = realm.Value[WORLD_ROOT.Length..].TrimEnd('/');
            return name.Length > 0 && name.IndexOfAny(new[] { '/', '?', '#' }) < 0;
        }

        // /about advertises only the latest deployment. Publish a new list only after every page is complete.
        internal static async UniTask<WorldManifest> DiscoverAsync(ServerAbout about, Func<int, UniTask<string>> fetchPage, CancellationToken ct)
        {
            var urns = new List<string>();
            var ids = new HashSet<string>();
            var parcels = new Dictionary<int2, (string EntityId, int2 BaseParcel)>();
            int? total = null;
            int2 fallbackSpawn = default;

            do
            {
                ct.ThrowIfCancellationRequested();
                string json = await fetchPage(urns.Count);
                ct.ThrowIfCancellationRequested();
                Page? page = JsonConvert.DeserializeObject<Page>(json);

                if (page?.scenes == null || page.scenes.Length == 0 || page.total < 1 || (total.HasValue && page.total != total) ||
                    urns.Count + page.scenes.Length > page.total)
                    throw new JsonException("Incomplete World scene list");

                total = page.total;

                foreach (Deployment scene in page.scenes)
                {
                    if (string.IsNullOrEmpty(scene.entityId) || !ids.Add(scene.entityId) || scene.parcels == null || scene.parcels.Length == 0)
                        throw new JsonException("Invalid or repeated World scene");

                    foreach (char c in scene.entityId)
                        if (!char.IsLetterOrDigit(c))
                            throw new JsonException("Invalid World scene ID");

                    int2 sceneBase = ParseParcel(scene.entity?.metadata?.scene?.@base ?? scene.parcels[0]);
                    if (urns.Count == 0) fallbackSpawn = sceneBase;

                    foreach (string parcel in scene.parcels)
                        parcels[ParseParcel(parcel)] = (scene.entityId, sceneBase);

                    urns.Add($"urn:decentraland:entity:{scene.entityId}?=&baseUrl={DclDevGateway.ORIGIN}/worlds-content-server/contents/");
                }
            } while (urns.Count < total);

            int2 spawn = TryParseParcel(about.spawnCoordinates, out int2 requested) && parcels.ContainsKey(requested) ? requested : fallbackSpawn;
            var occupied = new int2[parcels.Count];
            parcels.Keys.CopyTo(occupied, 0);
            WorldManifest manifest = WorldManifest.Create(occupied);
            manifest.spawn_coordinate = new SpawnCoordinateData(spawn.x, spawn.y);
            manifest.ScenesByParcel = parcels;
            about.configurations.scenesUrn = urns;
            return manifest;
        }

        private static int2 ParseParcel(string value) =>
            TryParseParcel(value, out int2 parcel) ? parcel : throw new JsonException("Invalid World parcel");

        private static bool TryParseParcel(string? value, out int2 parcel)
        {
            parcel = default;
            if (value == null) return false;
            int comma = value.IndexOf(',');
            return comma > 0 && int.TryParse(value.AsSpan(0, comma), out parcel.x) && int.TryParse(value.AsSpan(comma + 1), out parcel.y);
        }

        // ReSharper disable InconsistentNaming -- field names match the Worlds JSON response.
        [Serializable]
        private class Page
        {
            public int total;
            public Deployment[]? scenes;
        }

        [Serializable]
        private class Deployment
        {
            public string entityId = string.Empty;
            public string[]? parcels;
            public Entity? entity;
        }

        [Serializable]
        private class Entity
        {
            public Metadata? metadata;
        }

        [Serializable]
        private class Metadata
        {
            public Scene? scene;
        }

        [Serializable]
        private class Scene
        {
            public string? @base;
        }
    }
}
