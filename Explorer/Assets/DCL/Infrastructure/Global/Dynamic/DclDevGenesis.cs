using CommunicationData.URLHelpers;
using DCL.Multiplayer.Connections.DecentralandUrls;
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
        // Launch defaults use the gateway root. Returning from a World uses the routed Genesis URL.
        internal static bool IsGenesisRealm(IDecentralandUrlsSource urls, URLDomain realm) =>
            urls.IsDclDevGateway && (DclDevGateway.IsOrigin(realm.Value)
                                      || string.Equals(realm.Value.TrimEnd('/'), urls.Url(DecentralandUrl.Genesis).TrimEnd('/'), StringComparison.Ordinal));

        internal static int2[] ParseOccupiedParcels(string json, int2[]? previous, CancellationToken ct)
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

            // Preserve layout identity even if the server reorders the scenes or omits its ETag.
            if (previous != null && previous.Length == occupied.Count && occupied.SetEquals(previous))
                return previous;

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
