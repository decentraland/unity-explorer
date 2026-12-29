using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Utilities.Extensions;
using DCL.Utility.Types;
using DCL.WebRequests;
using ECS;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using Unity.Mathematics;
using Utility.Multithreading;

namespace Global.Dynamic
{
    /// <summary>
    ///     Resolves manifests and caches Genesis layouts across realm changes. RealmController serializes requests
    ///     with its realm change semaphore. Only parsing and comparing immutable parcel arrays run on a worker.
    /// </summary>
    public class WorldManifestProvider
    {
        /// <summary>Maximum page size supported by the Worlds server.</summary>
        private const int SCENES_PAGE_SIZE = 100;

        /// <summary>Bounds the number of requests even when the server returns short pages.</summary>
        private const int MAX_LISTING_PAGES = 100;

        /// <summary>Maximum scene count accepted before building the World listing.</summary>
        private const int MAX_LISTED_SCENES = MAX_LISTING_PAGES * SCENES_PAGE_SIZE;

        /// <summary>World deployment bound on both axes, applied before sizing the terrain occupancy texture.</summary>
        private const int MAX_PARCEL_COORDINATE = 150;

        private const string DCL_WORLD_NAME = "dcl.eth";

        private static readonly URLAddress ORG_MANIFEST_URL = URLAddress.FromString("https://places-dcf8abb.s3.amazonaws.com/WorldManifest.json");
        private static readonly URLAddress ZONE_MANIFEST_URL = URLAddress.FromString("https://places-e22845c.s3.us-east-1.amazonaws.com/WorldManifest.json");
        private static readonly string[] MAIN_REALM_NAMES = { "main", "shiva", "hela", "heimdallr", "baldr", "artemis", "loki", "dg", "hephaestus", "unicorn", "marvel", "nftworld" };

        private readonly IWebRequestController webRequestController;
        private readonly IDecentralandUrlsSource urls;
        private readonly bool discoverGenesisLayout;
        private WorldManifest? cachedMainManifest;
        private int2[]? cachedGatewayParcels;
        private string? gatewayETag;
        private string? gatewayRevision;

        public WorldManifestProvider(IWebRequestController webRequestController, IDecentralandUrlsSource urls, bool discoverGenesisLayout)
        {
            this.webRequestController = webRequestController;
            this.urls = urls;
            this.discoverGenesisLayout = discoverGenesisLayout;
        }

        public async UniTask<(WorldManifest Manifest, List<string>? SceneUrns)> FetchWorldManifestAsync(
            URLDomain realm, ServerAbout about, DecentralandEnvironment environment, bool isLocalSceneDevelopment, CancellationToken ct)
        {
            string realmName = about.configurations.realmName;

            try
            {
                if (!isLocalSceneDevelopment && urls.IsDclDevGateway && IsWorldRealm(realm))
                    return await FetchListingAsync(realm, about.spawnCoordinates, ct);

                bool gatewayCity = !isLocalSceneDevelopment && about.configurations.scenesUrn.Count == 0
                                   && about.configurations.localSceneParcels.Count == 0 && GatewayGenesis.IsGenesisRealm(urls, realm);

                if (gatewayCity && urls.IsDclDevGateway)
                    return (discoverGenesisLayout ? await FetchGatewayGenesisAsync(ct) : WorldManifest.Empty, null);

                if (MAIN_REALM_NAMES.Contains(realmName))
                    return (GenesisManifestUrl(environment) is { } genesisManifestUrl
                        ? await FetchGenesisManifestAsync(genesisManifestUrl, ct)
                        : WorldManifest.Empty, null);

                if (realmName.EndsWith(DCL_WORLD_NAME, StringComparison.Ordinal))
                {
                    var registry = URLDomain.FromString(urls.Url(DecentralandUrl.AssetBundleRegistry));
                    return (await FetchNonGenesisManifestAsync(registry, realmName, ct), null);
                }

                // Only use the gateway's own content directory. Never redirect discovery to an advertised host.
                if (discoverGenesisLayout && gatewayCity && about.content.publicUrl.TrimEnd('/') == urls.GatewayOrigin + "content")
                    return (await FetchGatewayGenesisAsync(ct), null);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                ReportHub.LogWarning(ReportCategory.REALM, $"World manifest fetch failed for '{realmName}': {e.Message}");
            }

            return (WorldManifest.Empty, null);
        }

        private async UniTask<WorldManifest> FetchGatewayGenesisAsync(CancellationToken ct)
        {
            var url = URLAddress.FromString(urls.Url(DecentralandUrl.ActiveScenes));
            WebRequestHeadersInfo? headers = gatewayETag == null ? null : new WebRequestHeadersInfo().Add("If-None-Match", gatewayETag);

            var response = await webRequestController.GetAsync<GetActiveScenesOp, (string? body, string? etag)>(
                new CommonArguments(url, RetryPolicy.NONE), new GetActiveScenesOp(), ct, ReportCategory.REALM, headers);

            if (response.body != null)
            {
                int2[]? previous = cachedGatewayParcels;
                int2[] parcels = await DCLTask.RunOnThreadPool(() => GatewayGenesis.ParseOccupiedParcels(response.body, previous, ct), cancellationToken: ct);
                ct.ThrowIfCancellationRequested();

                gatewayETag = response.etag;
                if (!ReferenceEquals(parcels, previous))
                {
                    cachedGatewayParcels = parcels;
                    gatewayRevision = gatewayETag ?? Guid.NewGuid().ToString("N");
                }
            }

            ct.ThrowIfCancellationRequested();
            if (cachedGatewayParcels == null || gatewayRevision == null)
                throw new InvalidOperationException("Gateway returned 304 without a cached Genesis layout");

            ReportHub.Log(ReportCategory.REALM, $"Genesis occupancy {(response.body == null ? "revalidated" : "loaded")} from {url.Value}: {cachedGatewayParcels.Length} parcels");

            // RealmData disposes its native set on unload. Only the managed coordinates survive a realm change.
            return WorldManifest.CreateFromActiveScenes(cachedGatewayParcels, gatewayRevision);
        }

        private bool IsWorldRealm(URLDomain realm)
        {
            string root = urls.Url(DecentralandUrl.WorldServer);
            if (!realm.Value.StartsWith(root, StringComparison.OrdinalIgnoreCase) || realm.Value.Length <= root.Length || realm.Value[root.Length] != '/')
                return false;

            ReadOnlySpan<char> name = realm.Value.AsSpan(root.Length + 1);
            if (!name.IsEmpty && name[^1] == '/') name = name[..^1];

            if (name.IsEmpty || name.SequenceEqual(".".AsSpan()) || name.SequenceEqual("..".AsSpan()))
                return false;

            foreach (char c in name)
                if (c is '/' or '?' or '#' or '%' or '\\' || char.IsWhiteSpace(c) || char.IsControl(c))
                    return false;

            return true;
        }

        private async UniTask<(WorldManifest Manifest, List<string>? SceneUrns)> FetchListingAsync(URLDomain realm, string? advertisedSpawn, CancellationToken ct)
        {
            var urns = new List<string>();
            var ids = new HashSet<string>();
            var parcels = new Dictionary<int2, ListedScene>();
            string contentUrl = urls.Url(DecentralandUrl.WorldContentServer);
            int2 fallbackSpawn = default;
            int? total = null;

            for (var pageIndex = 0; pageIndex < MAX_LISTING_PAGES; pageIndex++)
            {
                ct.ThrowIfCancellationRequested();
                URLAddress url = realm.Append(new URLPath($"/scenes?limit={SCENES_PAGE_SIZE}&offset={urns.Count}"));
                WorldScenePage? page = await webRequestController.GetAsync(new CommonArguments(url, RetryPolicy.NONE), ct, ReportCategory.REALM)
                                                                .CreateFromNewtonsoftJsonAsync<WorldScenePage>();
                ct.ThrowIfCancellationRequested();

                if (page == null || page.scenes.Length > SCENES_PAGE_SIZE || page.total > MAX_LISTED_SCENES ||
                    (total.HasValue && page.total != total) || urns.Count + page.scenes.Length > page.total)
                    throw new JsonException("Invalid World scene page");

                if (page.total == 0)
                    return (WorldManifest.Empty, null);

                if (page.scenes.Length == 0)
                    throw new JsonException("Incomplete World scene list");

                total = page.total;
                foreach (WorldScenePage.Entry entry in page.scenes)
                {
                    ListedScene scene = AddScene(entry, ids, parcels);
                    if (urns.Count == 0) fallbackSpawn = scene.BaseParcel;
                    urns.Add(IpfsHelper.CreateUrn(scene.EntityId, contentUrl));
                }

                if (urns.Count == total)
                {
                    int2 spawn = TryParseParcel(advertisedSpawn, out int2 requested) && parcels.ContainsKey(requested) ? requested : fallbackSpawn;
                    return (WorldManifest.CreateListed(parcels, spawn), urns);
                }
            }

            throw new JsonException("World scene listing exceeded the page limit");
        }

        private static ListedScene AddScene(WorldScenePage.Entry entry, HashSet<string> ids, Dictionary<int2, ListedScene> parcels)
        {
            if (string.IsNullOrEmpty(entry.entityId) || !ids.Add(entry.entityId) || entry.parcels.Length == 0)
                throw new JsonException("Invalid or repeated World scene");

            foreach (char c in entry.entityId)
                if (c is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'))
                    throw new JsonException("Invalid World scene ID");

            int2 sceneBase = TryParseParcel(entry.entity?.metadata?.scene?.@base, out int2 declaredBase)
                ? declaredBase
                : ParseParcel(entry.parcels[0]);
            var scene = new ListedScene(entry.entityId, sceneBase);

            foreach (string parcel in entry.parcels)
                if (!parcels.TryAdd(ParseParcel(parcel), scene))
                    throw new JsonException("Overlapping World scenes");

            if (!parcels.TryGetValue(sceneBase, out ListedScene owner) || owner.EntityId != scene.EntityId)
                throw new JsonException("World scene base is outside its footprint");

            return scene;
        }

        private static int2 ParseParcel(string value) =>
            TryParseParcel(value, out int2 parcel)
            && parcel.x is >= -MAX_PARCEL_COORDINATE and <= MAX_PARCEL_COORDINATE
            && parcel.y is >= -MAX_PARCEL_COORDINATE and <= MAX_PARCEL_COORDINATE
                ? parcel
                : throw new JsonException("Invalid World parcel");

        internal static bool TryParseParcel(string? value, out int2 parcel)
        {
            parcel = default;
            if (value == null) return false;
            int comma = value.IndexOf(',');
            return comma > 0 && int.TryParse(value.AsSpan(0, comma), out parcel.x) && int.TryParse(value.AsSpan(comma + 1), out parcel.y);
        }

        /// <summary>
        ///     A world the registry has not indexed answers 404, and that is an ordinary outcome: the caller treats an
        ///     absent manifest as <see cref="WorldManifest.Empty" /> and resolves the world's scenes from its
        ///     <c>scenesUrn</c> instead. Retrying cannot turn that 404 into a manifest, so the request takes neither
        ///     the default three attempts — which delay every such realm change by the full backoff — nor the error
        ///     report they raise on the way.
        /// </summary>
        private async UniTask<WorldManifest> FetchNonGenesisManifestAsync(URLDomain assetBundleRegistry, string realmName, CancellationToken ct)
        {
            Result<string> result = await webRequestController
                                         .GetAsync(new CommonArguments(assetBundleRegistry.Append(URLPath.FromString($"worlds/{realmName}/manifest")), RetryPolicy.NONE), ct,
                                              ReportCategory.REALM)
                                         .StoreTextAsync()
                                         .SuppressToResultAsync();

            if (!result.Success)
                return WorldManifest.Empty;

            try
            {
                WorldManifestDto? dto = JsonConvert.DeserializeObject<WorldManifestDto>(result.Value);
                return dto == null ? WorldManifest.Empty : WorldManifest.Create(dto);
            }
            catch (Exception e)
            {
                ReportHub.LogWarning(ReportCategory.REALM, $"World manifest for '{realmName}' could not be parsed: {e.Message}");
                return WorldManifest.Empty;
            }
        }

        /// <summary>
        ///     Where the Genesis City manifest lives, or null for an environment that has none. It is a static S3
        ///     artifact describing decentraland's own Genesis City, so a <c>--base-domain</c> deployment's realms are
        ///     not that city even when they reuse its realm names — it has no genesis manifest rather than a
        ///     differently-hosted one, and applying decentraland's would describe the wrong world.
        /// </summary>
        private static URLAddress? GenesisManifestUrl(DecentralandEnvironment environment) =>
            environment switch
            {
                DecentralandEnvironment.Org => ORG_MANIFEST_URL,
                DecentralandEnvironment.Zone => ZONE_MANIFEST_URL,
                DecentralandEnvironment.Custom => null,
                _ => throw new ArgumentOutOfRangeException(nameof(environment), environment, null),
            };

        private async UniTask<WorldManifest> FetchGenesisManifestAsync(URLAddress manifestUrl, CancellationToken ct)
        {
            try
            {
                if (cachedMainManifest.HasValue)
                    return cachedMainManifest.Value;

                string? result = await webRequestController
                                      .GetAsync(new CommonArguments(manifestUrl), ct,
                                           ReportCategory.REALM)
                                      .StoreTextAsync();

                if (string.IsNullOrEmpty(result))
                    return WorldManifest.Empty;

                var settings = new JsonSerializerSettings();
                WorldManifestDto? dto = JsonConvert.DeserializeObject<WorldManifestDto>(result, settings);
                if (dto == null) return WorldManifest.Empty;
                cachedMainManifest = WorldManifest.Create(dto, true);
                return cachedMainManifest.Value;

            }
            catch (OperationCanceledException)
            {
                return WorldManifest.Empty;
            }
            catch (Exception e)
            {
                ReportHub.LogWarning(ReportCategory.REALM, $"World manifest fetch failed for genesis: {e.Message}");
                return WorldManifest.Empty;
            }
        }

        internal readonly struct GetActiveScenesOp : IWebRequestOp<GenericGetRequest, (string? body, string? etag)>
        {
            public UniTask<(string? body, string? etag)> ExecuteAsync(GenericGetRequest request, CancellationToken ct)
            {
                var response = request.UnityWebRequest;
                var status = (HttpStatusCode)response.responseCode;
                return UniTask.FromResult(ReadResponse(status, status == HttpStatusCode.OK ? response.downloadHandler.text : null, response.GetResponseHeader("ETag")));
            }

            internal static (string? body, string? etag) ReadResponse(HttpStatusCode status, string? body, string? etag) =>
                status switch
                {
                    HttpStatusCode.NotModified => (null, null),
                    HttpStatusCode.OK => (body ?? string.Empty, etag),
                    _ => throw new InvalidOperationException($"Unexpected active scene response {(int)status}"),
                };
        }
    }

}
