using CommunicationData.URLHelpers;
using DCL.Multiplayer.Connections.DecentralandUrls;
using Global.AppArgs;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Mathematics;
using Utility;

// ReSharper disable InconsistentNaming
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

                if (scene?.pointers == null || scene.pointers.Length == 0)
                    throw new JsonException("Missing Genesis scene pointers");

                foreach (string? pointer in scene.pointers)
                {
                    if (!WorldManifestProvider.TryParseParcel(pointer, out int2 parcel) || !GenesisCityData.IsInsideBounds(parcel.x, parcel.y))
                        throw new JsonException("Invalid Genesis parcel");

                    occupied.Add(parcel);
                }
            }

            // Preserve layout identity even if the server reorders the scenes or omits its ETag.
            if (previous != null && previous.Length == occupied.Count && occupied.SetEquals(previous))
                return previous;

            var parcels = new int2[occupied.Count];
            occupied.CopyTo(parcels);
            return parcels;
        }

        // Server schema: https://github.com/decentraland/dcl-one/blob/2a57c8614130b86f77803ad71838c8e160db7b36/services/catalyst/content/src/active_entities.rs#L141-L155
        [Serializable]
        private sealed class ActiveScene
        {
            public string?[]? pointers;
        }
    }
}
