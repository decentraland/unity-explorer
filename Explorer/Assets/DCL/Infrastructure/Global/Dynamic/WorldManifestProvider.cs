using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Utilities.Extensions;
using DCL.Utility.Types;
using DCL.WebRequests;
using ECS;
using Global.AppArgs;
using Newtonsoft.Json;
using System;
using System.Linq;
using System.Threading;
using Unity.Mathematics;
using Utility.Multithreading;

namespace Global.Dynamic
{
    public class WorldManifestProvider
    {
        private readonly IWebRequestController webRequestController;

        private static readonly URLAddress ORG_MANIFEST_URL = URLAddress.FromString("https://places-dcf8abb.s3.amazonaws.com/WorldManifest.json");
        private static readonly URLAddress ZONE_MANIFEST_URL = URLAddress.FromString("https://places-e22845c.s3.us-east-1.amazonaws.com/WorldManifest.json");
        private static readonly string[] MAIN_REALM_NAMES = { "main", "shiva", "hela", "heimdallr", "baldr", "artemis", "loki", "dg", "hephaestus", "unicorn", "marvel", "nftworld" };
        private const string DCL_WORLD_NAME = "dcl.eth";

        private WorldManifest? cachedMainManifest;
        private int2[]? cachedDevParcels;
        private string? devETag;
        private string? devRevision;

        public WorldManifestProvider(IWebRequestController webRequestController)
        {
            this.webRequestController = webRequestController;
        }

        internal async UniTask<WorldManifest> FetchDclDevGenesisAsync(CancellationToken ct)
        {
            var url = URLAddress.FromString(DclDevGateway.ORIGIN + "/content/entities/active/scenes");
            WebRequestHeadersInfo? headers = devETag == null ? null : new WebRequestHeadersInfo().Add("If-None-Match", devETag);

            try
            {
                var response = await webRequestController.GetAsync<ActiveScenesOp, (string? body, string? etag)>(
                    new CommonArguments(url, RetryPolicy.NONE), new ActiveScenesOp(), ct, ReportCategory.REALM, headers);

                if (response.body != null)
                {
                    int2[] parcels = await DCLTask.RunOnThreadPool(() => DclDevGenesis.Parse(response.body, ct), cancellationToken: ct);
                    ct.ThrowIfCancellationRequested();
                    cachedDevParcels = parcels;
                    devETag = response.etag;
                    devRevision = devETag ?? Guid.NewGuid().ToString("N");
                }

                ct.ThrowIfCancellationRequested();
                if (cachedDevParcels == null)
                    throw new JsonException("No cached Genesis layout to revalidate");

                // RealmData disposes its native set on unload. Only the managed coordinates survive a realm change.
                WorldManifest manifest = WorldManifest.Create(cachedDevParcels);
                manifest.ActiveScenesRevision = devRevision;
                return manifest;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                ReportHub.LogWarning(ReportCategory.REALM, $"Genesis occupancy unavailable, continuing with nearby scene requests: {e.Message}");
                return WorldManifest.Empty;
            }
        }

        private readonly struct ActiveScenesOp : IWebRequestOp<GenericGetRequest, (string? body, string? etag)>
        {
            public UniTask<(string? body, string? etag)> ExecuteAsync(GenericGetRequest request, CancellationToken ct)
            {
                var response = request.UnityWebRequest;
                return response.responseCode switch
                {
                    304 => UniTask.FromResult<(string?, string?)>((null, null)),
                    200 => UniTask.FromResult<(string?, string?)>((response.downloadHandler.text ?? string.Empty, response.GetResponseHeader("ETag"))),
                    _ => throw new InvalidOperationException($"Unexpected active scene response {response.responseCode}"),
                };
            }
        }

        public async UniTask<WorldManifest> FetchWorldManifestAsync(URLDomain assetBundleRegistry, string realmName, DecentralandEnvironment environment, CancellationToken ct)
        {
            try
            {
                if (MAIN_REALM_NAMES.Contains(realmName))
                    return GenesisManifestUrl(environment) is { } genesisManifestUrl
                        ? await FetchGenesisManifestAsync(genesisManifestUrl, ct)
                        : WorldManifest.Empty;

                if(realmName.EndsWith(DCL_WORLD_NAME))
                    return await FetchNonGenesisManifestAsync(assetBundleRegistry, realmName, ct);

                //If its not Genesis or world, nothing we can do
                return WorldManifest.Empty;
            }
            catch (OperationCanceledException)
            {
                return WorldManifest.Empty;
            }
            catch (Exception e)
            {
                ReportHub.LogWarning(ReportCategory.REALM, $"World manifest fetch failed for '{realmName}': {e.Message}");
                return WorldManifest.Empty;;
            }
        }

        /// <summary>
        ///     A world the registry has not indexed answers 404, and that is an ordinary outcome: the caller treats an
        ///     absent manifest as <see cref="WorldManifest.Empty" /> and resolves the world's scenes from its
        ///     <c>scenesUrn</c> instead. Retrying cannot turn that 404 into a manifest, so the request takes neither
        ///     the default three attempts — which delay every such realm change by the full backoff — nor the error
        ///     report they raise on the way.
        /// </summary>
        private async UniTask<WorldManifest> FetchNonGenesisManifestAsync(URLDomain assetBundleRegistry, string worldURL, CancellationToken ct)
        {
            Result<string> result = await webRequestController
                                         .GetAsync(new CommonArguments(assetBundleRegistry.Append(URLPath.FromString($"worlds/{worldURL}/manifest")), RetryPolicy.NONE), ct,
                                              ReportCategory.REALM)
                                         .StoreTextAsync()
                                         .SuppressToResultAsync();

            if (!result.Success)
                return WorldManifest.Empty;

            try
            {
                WorldManifestDto dto = JsonConvert.DeserializeObject<WorldManifestDto>(result.Value);
                return WorldManifest.Create(dto);
            }
            catch (Exception e)
            {
                ReportHub.LogWarning(ReportCategory.REALM, $"World manifest for '{worldURL}' could not be parsed: {e.Message}");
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
                WorldManifestDto dto = JsonConvert.DeserializeObject<WorldManifestDto>(result, settings);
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
    }

}
