using CommunicationData.URLHelpers;
using Global.AppArgs;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Mathematics;
using Utility;

namespace Global.Dynamic
{
    internal static class DclDevGenesis
    {
        internal static bool Matches(string? gateway, URLDomain realm) =>
            DclDevGateway.IsOrigin(gateway) && DclDevGateway.IsOrigin(realm.Value);

        internal static int2[] Parse(string json, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            ActiveScene?[]? scenes = JsonConvert.DeserializeObject<ActiveScene?[]>(json);

            if (scenes == null || scenes.Length == 0)
                throw new JsonException("Missing Genesis scene list");

            // A partial map would classify deployed scenes as empty and suppress their pointer requests.
            var occupied = new HashSet<int2>();

            foreach (ActiveScene? scene in scenes)
            {
                ct.ThrowIfCancellationRequested();

                if (scene?.Pointers == null || scene.Pointers.Length == 0)
                    throw new JsonException("Missing Genesis scene pointers");

                foreach (string? pointer in scene.Pointers)
                {
                    int comma = pointer?.IndexOf(',') ?? -1;

                    if (comma <= 0 || !int.TryParse(pointer.AsSpan(0, comma), out int x)
                                   || !int.TryParse(pointer.AsSpan(comma + 1), out int y)
                                   || !GenesisCityData.IsInsideBounds(x, y))
                        throw new JsonException("Invalid Genesis parcel");

                    occupied.Add(new int2(x, y));
                }
            }

            var parcels = new int2[occupied.Count];
            occupied.CopyTo(parcels);
            return parcels;
        }

        [Serializable]
        private sealed class ActiveScene
        {
            [JsonProperty("pointers")]
            public string?[]? Pointers { get; set; }
        }
    }
}
