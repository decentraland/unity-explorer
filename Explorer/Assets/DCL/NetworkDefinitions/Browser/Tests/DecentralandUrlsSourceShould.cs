using CommunicationData.URLHelpers;
using DCL.FeatureFlags;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Utilities;
using DCL.Utility;
using ECS;
using Global.AppArgs;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Collections.Generic;

// ReSharper disable once CheckNamespace
namespace DCL.Browser.DecentralandUrls.Tests
{
    public class DecentralandUrlsSourceShould
    {
        private const string CUSTOM_DOMAIN = "interconnected.online";

        // The feature-flag singleton takes one Initialize per Reset; clear it around every test
        [SetUp]
        public void SetUp() => FeatureFlagsConfiguration.Reset();

        [TearDown]
        public void TearDown() => FeatureFlagsConfiguration.Reset();

        private static void InitializeFeatureFlags(bool optimizedAssets, string? customBaseUrl = null, bool useGateway = false, bool assetBundleFallback = false)
        {
            var dto = new FeatureFlagsResultDto
            {
                flags = new Dictionary<string, bool>
                {
                    [FeatureFlagsStrings.OPTIMIZED_ASSETS] = optimizedAssets,
                    [FeatureFlagsStrings.USE_GATEWAY] = useGateway,
                    [FeatureFlagsStrings.ASSET_BUNDLE_FALLBACK] = assetBundleFallback,
                },
                variants = new Dictionary<string, FeatureFlagVariantDto>(),
            };

            if (customBaseUrl != null)
                dto.variants[FeatureFlagsStrings.OPTIMIZED_ASSETS] = new FeatureFlagVariantDto
                {
                    name = FeatureFlagsStrings.OPTIMIZED_ASSETS_BASE_URL_VARIANT,
                    enabled = true,
                    payload = new FeatureFlagPayload { type = "string", value = customBaseUrl },
                };

            FeatureFlagsConfiguration.Reset();
            FeatureFlagsConfiguration.Initialize(new FeatureFlagsConfiguration(dto));
        }

        [TestCase(DecentralandEnvironment.Org, "https://abgen-cdn.decentraland.org", "https://abgen-cdn.decentraland.org/LOD", "https://asset-bundle-registry-abgen.decentraland.org")]
        [TestCase(DecentralandEnvironment.Zone, "https://abgen-cdn.decentraland.zone", "https://abgen-cdn.decentraland.zone/LOD", "https://asset-bundle-registry-abgen.decentraland.zone")]
        public void UseDedicatedHostsWhenOptimizedAssetsDisabled(DecentralandEnvironment environment, string expectedAssetBundles, string expectedLods, string expectedRegistry)
        {
            InitializeFeatureFlags(optimizedAssets: false);
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(environment, ILaunchMode.PLAY);

            Assert.AreEqual(expectedAssetBundles, urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual(expectedLods, urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual(expectedRegistry, urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual($"{expectedRegistry}/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
        }

        [TestCase(DecentralandEnvironment.Org, "https://abcdn.decentraland.org")]
        [TestCase(DecentralandEnvironment.Zone, "https://abcdn.decentraland.zone")]
        public void UseSingleDomainWhenOptimizedAssetsEnabled(DecentralandEnvironment environment, string expectedBaseUrl)
        {
            InitializeFeatureFlags(optimizedAssets: true);
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(environment, ILaunchMode.PLAY);

            Assert.AreEqual(expectedBaseUrl, urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual(expectedBaseUrl, urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual(expectedBaseUrl, urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual($"{expectedBaseUrl}/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
        }

        [Test]
        public void ApplyOptimizedAssetsInLocalSceneDevelopmentMode()
        {
            InitializeFeatureFlags(optimizedAssets: true);
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.LOCAL_SCENE_DEVELOPMENT);

            Assert.AreEqual("https://abcdn.decentraland.org", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://abcdn.decentraland.org", urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual("https://abcdn.decentraland.org", urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
        }

        [Test]
        public void ApplyLocalAbOverrideForLocalPreviewSidecar()
        {
            // The flag variant is fleet-scoped, so a per-machine preview sidecar needs the local-sidecar override (forces on + overrides verbatim)
            InitializeFeatureFlags(optimizedAssets: false);
            var urlsSource = new DecentralandUrlsSource(DecentralandEnvironment.Org, new IRealmData.Fake(), ILaunchMode.LOCAL_SCENE_DEVELOPMENT, localAbBaseUrl: "http://127.0.0.1:5147");

            Assert.AreEqual("http://127.0.0.1:5147", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("http://127.0.0.1:5147", urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual("http://127.0.0.1:5147", urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual("http://127.0.0.1:5147/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
        }

        [Test]
        public void ComposeRegistryEndpointsForWearablesAndWorldsOffTheUnifiedBase()
        {
            InitializeFeatureFlags(optimizedAssets: true, assetBundleFallback: true);
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://abcdn.decentraland.org/entities/active", urlsSource.Url(DecentralandUrl.EntitiesActiveElements));

            // Realm-dependent, so Url() gates them on a configured realm; probe to resolve without one
            Assert.AreEqual("https://abcdn.decentraland.org/entities/active", urlsSource.Probe(DecentralandUrl.EntitiesActive));
            Assert.AreEqual("https://abcdn.decentraland.org/entities/active?world_name={0}", urlsSource.Probe(DecentralandUrl.WorldEntitiesActive));
        }

        [Test]
        public void PinProfilesToTheRegularRegistryRegardlessOfAssetFlags()
        {
            InitializeFeatureFlags(optimizedAssets: true, assetBundleFallback: true);
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://asset-bundle-registry.decentraland.org/profiles", urlsSource.Url(DecentralandUrl.Profiles));
            Assert.AreEqual("https://asset-bundle-registry.decentraland.org/profiles/metadata", urlsSource.Url(DecentralandUrl.ProfilesMetadata));
        }

        [Test]
        public void UseCustomBaseUrlFromVariantPayload()
        {
            InitializeFeatureFlags(optimizedAssets: true, customBaseUrl: "https://assets.example.com");
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://assets.example.com", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://assets.example.com", urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual("https://assets.example.com", urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
        }

        [Test]
        public void UseArbitrarySchemeAndHostFromVariantPayload()
        {
            InitializeFeatureFlags(optimizedAssets: true, customBaseUrl: "http://ab.internal:5147");
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("http://ab.internal:5147", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("http://ab.internal:5147", urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual("http://ab.internal:5147/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
        }

        [Test]
        public void TrimTrailingSlashFromPayloadOverride()
        {
            InitializeFeatureFlags(optimizedAssets: true, customBaseUrl: "https://assets.example.com/");
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://assets.example.com", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://assets.example.com/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
        }

        [TestCase(DecentralandEnvironment.Org, "https://abcdn.decentraland.org")]
        [TestCase(DecentralandEnvironment.Zone, "https://abcdn.decentraland.zone")]
        public void ApplyFlagArrivingAfterConstructionTimeProbing(DecentralandEnvironment environment, string expectedBaseUrl)
        {
            // LogEnvironment probes every url at construction, before a realm is entered, so realm-dependent urls resolve
            // to their <NOT_CONFIGURED> sentinel - an unconfigured realm models that
            FeatureFlagsConfiguration.Initialize(new FeatureFlagsConfiguration(FeatureFlagsResultDto.Empty));
            var urlsSource = new DecentralandUrlsSource(environment, Substitute.For<IRealmData>(), ILaunchMode.PLAY);

            foreach (DecentralandUrl url in Enum.GetValues(typeof(DecentralandUrl)))
                urlsSource.Probe(url);

            InitializeFeatureFlags(optimizedAssets: true);

            Assert.AreEqual(expectedBaseUrl, urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual(expectedBaseUrl, urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual(expectedBaseUrl, urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual($"{expectedBaseUrl}/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
        }

        [Test]
        public void ApplyFlagArrivingAfterEarlyResolutionOfRegistryComposedUrls()
        {
            // An early consumer resolving registry-composed urls through Url() before the flag arrives must not pin the pre-flag base
            FeatureFlagsConfiguration.Initialize(new FeatureFlagsConfiguration(FeatureFlagsResultDto.Empty));
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://asset-bundle-registry-abgen.decentraland.org/entities/active", urlsSource.Url(DecentralandUrl.EntitiesActiveElements));

            InitializeFeatureFlags(optimizedAssets: true);

            Assert.AreEqual("https://abcdn.decentraland.org/entities/active", urlsSource.Url(DecentralandUrl.EntitiesActiveElements));
        }

        [TestCase(DecentralandEnvironment.Org)]
        [TestCase(DecentralandEnvironment.Zone)]
        public void ResolveAssetBundlesAndTheirRegistryOnTheAbgenHosts(DecentralandEnvironment environment)
        {
            InitializeFeatureFlags(optimizedAssets: false);
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(environment, ILaunchMode.PLAY);
            string env = environment.ToString().ToLower();

            Assert.AreEqual($"https://abgen-cdn.decentraland.{env}", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual($"https://asset-bundle-registry-abgen.decentraland.{env}", urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual($"https://asset-bundle-registry-abgen.decentraland.{env}/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
        }

        [TestCase(DecentralandEnvironment.Org)]
        [TestCase(DecentralandEnvironment.Zone)]
        public void ResolveLodBundlesAndDescriptorsOnAbgenCdn(DecentralandEnvironment environment)
        {
            InitializeFeatureFlags(optimizedAssets: false);
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(environment, ILaunchMode.PLAY);
            string env = environment.ToString().ToLower();

            Assert.AreEqual($"https://abgen-cdn.decentraland.{env}", urlsSource.Url(DecentralandUrl.LodAssetBundlesCDN));

            // The descriptors sit under the same "LOD/" prefix the bundles' manifest version supplies
            Assert.AreEqual($"https://abgen-cdn.decentraland.{env}/LOD", urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual($"abgen-lods-https---abgen-cdn-decentraland-{env}", urlsSource.AbgenLodsCacheKey);
        }

        [Test]
        public void KeepTheLocalSidecarAboveTheAbgenLodHosts()
        {
            InitializeFeatureFlags(optimizedAssets: false);

            var urlsSource = new DecentralandUrlsSource(DecentralandEnvironment.Org, new IRealmData.Fake(), ILaunchMode.LOCAL_SCENE_DEVELOPMENT, localAbBaseUrl: "http://127.0.0.1:5147");

            Assert.AreEqual("http://127.0.0.1:5147", urlsSource.Url(DecentralandUrl.LodAssetBundlesCDN));
            Assert.AreEqual("http://127.0.0.1:5147", urlsSource.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.IsNull(urlsSource.AbgenLodsCacheKey);
        }

        // The abgen hosts are subdomains of this deployment like the regular ones, so the gateway fronts them too.
        [Test]
        public void RouteAbgenHostsThroughTheGatewayAlongsideLodsAndProfiles()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            GatewayUrlsSource urlsSource = GatewayUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://gateway.decentraland.org/abgen-cdn", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://gateway.decentraland.org/asset-bundle-registry-abgen", urlsSource.Url(DecentralandUrl.AssetBundleRegistry));

            // Composed off the gatewayed registry base, and routed once - not re-prefixed with the gateway subdomain
            Assert.AreEqual("https://gateway.decentraland.org/asset-bundle-registry-abgen/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
            Assert.AreEqual("https://gateway.decentraland.org/asset-bundle-registry-abgen/entities/active", urlsSource.Url(DecentralandUrl.EntitiesActiveElements));

            Assert.AreEqual("https://gateway.decentraland.org/abgen-cdn", urlsSource.Url(DecentralandUrl.LodAssetBundlesCDN));
            Assert.AreEqual("https://gateway.decentraland.org/asset-bundle-registry/profiles", urlsSource.Url(DecentralandUrl.Profiles));
        }

        [Test]
        public void KeepOptimizedAssetsOutOfTheGateway()
        {
            InitializeFeatureFlags(optimizedAssets: true, useGateway: true);
            GatewayUrlsSource urlsSource = GatewayUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://abcdn.decentraland.org", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://abcdn.decentraland.org", urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual("https://abcdn.decentraland.org/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
            Assert.AreEqual("https://gateway.decentraland.org/auth-api", urlsSource.Url(DecentralandUrl.ApiAuth));
        }

        [Test]
        public void ResolveDclDevLoginAndAssetsThroughTheDeployment()
        {
            InitializeFeatureFlags(optimizedAssets: true);
            var args = new ApplicationParametersParser(false, "--gateway", "https://dcl.dev");
            IRealmData realm = RealmOfKind(RealmKind.GenesisCity);
            realm.Ipfs.LambdasBaseUrl.Returns(URLDomain.FromString("https://dcl.dev/lambdas"));
            realm.Ipfs.EntitiesActiveEndpoint.Returns(URLDomain.FromString("https://dcl.dev/content/entities/active"));
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Custom, realm, ILaunchMode.PLAY,
                customBaseDomain: args.Args()[AppArgsFlags.BASE_DOMAIN], cliGatewayPrefix: "https://dcl.dev/",
                useRealmScenePointers: args.ResolveFeatureFlagArg(AppArgsFlags.REALM_SCENE_POINTERS, fallback: false, requireDebug: false));

            Assert.AreEqual("https://dcl.dev/auth-api", urls.Url(DecentralandUrl.ApiAuth));
            Assert.AreEqual("https://dcl.dev/auth/requests", urls.Url(DecentralandUrl.AuthSignatureWebApp));
            Assert.AreEqual("https://dcl.dev/feature-flags", urls.Url(DecentralandUrl.FeatureFlags));
            Assert.AreEqual("wss://dcl.dev/social-rpc", urls.Url(DecentralandUrl.ApiFriends));
            Assert.AreEqual("https://dcl.dev/about", urls.Url(DecentralandUrl.PeerAbout));
            Assert.AreEqual("https://dcl.dev/content/entities/active/scenes", urls.Url(DecentralandUrl.ActiveScenes));
            Assert.AreEqual("https://dcl.dev/marketplace-api", urls.Url(DecentralandUrl.MarketplaceServer));
            Assert.AreEqual("https://dcl.dev/marketplace", urls.Url(DecentralandUrl.Market));
            Assert.AreEqual("https://dcl.dev/reels", urls.Url(DecentralandUrl.CameraReelLink));
            Assert.AreEqual("https://dcl.dev/docs/player/faqs/decentraland-101/", urls.Url(DecentralandUrl.Faqs));
            Assert.AreEqual("https://dcl.dev/docs/player/faqs/decentraland-101/#what-hardware-do-i-need-to-run-decentraland", urls.Url(DecentralandUrl.MinimumSpecs));
            Assert.AreEqual("https://dcl.dev/asset-bundle-registry/profiles", urls.Url(DecentralandUrl.Profiles));
            Assert.AreEqual("https://dcl.dev/asset-bundle-registry/profiles/metadata", urls.Url(DecentralandUrl.ProfilesMetadata));
            Assert.AreEqual("https://dcl.dev/worlds-content-server/world/{0}/permissions", urls.Url(DecentralandUrl.WorldPermissions));
            Assert.AreEqual("https://dcl.dev/worlds-content-server/worlds/{0}/comms", urls.Url(DecentralandUrl.WorldComms));
            Assert.AreEqual("https://dcl.dev/shop-api", urls.Url(DecentralandUrl.ShopServer));
            Assert.AreEqual("https://dcl.dev/builder-api/v1/collections/[COL-ID]/items", urls.Url(DecentralandUrl.BuilderApiDtos));
            Assert.AreEqual("https://dcl.dev/builder-api/v1/storage/contents/", urls.Url(DecentralandUrl.BuilderApiContent));
            Assert.AreEqual("https://dcl.dev/builder-api/v1/newsletter", urls.Url(DecentralandUrl.BuilderApiNewsletter));
            Assert.AreEqual("https://dcl.dev/cast-presenter-service", urls.Url(DecentralandUrl.CastPresenterService));
            Assert.AreEqual("wss://rpc.decentraland.org", urls.Url(DecentralandUrl.ApiRpc));
            Assert.AreEqual("https://rpc.decentraland.org", urls.Url(DecentralandUrl.ChainRpc));
            Assert.AreEqual("https://transactions-api.decentraland.org/v1/transactions", urls.Url(DecentralandUrl.MetaTransactionServer));
            Assert.AreEqual("https://dcl.dev/lambdas", urls.Url(DecentralandUrl.Lambdas));
            Assert.AreEqual("https://dcl.dev/content/entities/active", urls.Url(DecentralandUrl.EntitiesActive));
            Assert.AreEqual("https://asset-bundle-registry-abgen.decentraland.org/entities/active", urls.Url(DecentralandUrl.EntitiesActiveElements));
            Assert.AreEqual("https://abgen-cdn.decentraland.org/dcl-dev", urls.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://abgen-cdn.decentraland.org/dcl-dev", urls.Url(DecentralandUrl.LodAssetBundlesCDN));
            Assert.AreEqual("https://abgen-cdn.decentraland.org/dcl-dev/LOD", urls.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual("https://abgen-cdn.decentraland.org/dcl-dev/SatelliteMaps", urls.Url(DecentralandUrl.SatelliteMapTiles));
            Assert.AreEqual("abgen-lods-https---abgen-cdn-decentraland-org-dcl-dev", urls.AbgenLodsCacheKey);
            Assert.AreEqual("https://dcl.dev/notifications/notifications", urls.GetOriginalUrl("https://dcl.dev/notifications/notifications"));
        }

        [TestCase("https://cdn.example.org", "https://cdn.example.org")]
        [TestCase(" https://EXAMPLE.org/registry/ ", "https://example.org/registry")]
        [TestCase("http://127.0.0.1:8080/", "http://127.0.0.1:8080")]
        public void NormalizeAssetBaseUrls(string url, string expected)
        {
            Assert.IsTrue(GatewayUrlsSource.TryNormalizeAssetBaseUrl(url, out string result));
            Assert.AreEqual(expected, result);
        }

        [TestCase("")]
        [TestCase("example.org")]
        [TestCase("ftp://example.org")]
        [TestCase("https://user:pass@example.org")]
        [TestCase("https://example.org?x=1")]
        [TestCase("https://example.org#fragment")]
        public void RejectInvalidAssetBaseUrls(string url)
        {
            Assert.IsFalse(GatewayUrlsSource.TryNormalizeAssetBaseUrl(url, out _));
        }

        [TestCase(DecentralandEnvironment.Zone, null, false)]
        [TestCase(DecentralandEnvironment.Org, null, true)]
        [TestCase(DecentralandEnvironment.Custom, "dcl2.dev", false)]
        public void UseExplicitAssetUrlsRegardlessOfEnvironmentOrFlags(DecentralandEnvironment environment, string? domain, bool optimizedAssets)
        {
            InitializeFeatureFlags(optimizedAssets, customBaseUrl: "https://other.example.org", assetBundleFallback: true);
            var args = new ApplicationParametersParser(false, "--asset-cdn-url", "https://abgen-cdn.dcl2.dev/",
                "--asset-registry-url", "https://dcl2.dev/asset-bundle-registry/");
            var urls = new GatewayUrlsSource(environment, RealmOfKind(RealmKind.GenesisCity), ILaunchMode.PLAY,
                customBaseDomain: domain, cliGatewayPrefix: "https://dcl2.dev/",
                cliAssetCdnUrl: args.Args()[AppArgsFlags.ASSET_CDN_URL], cliAssetRegistryUrl: args.Args()[AppArgsFlags.ASSET_REGISTRY_URL]);

            Assert.AreEqual("https://abgen-cdn.dcl2.dev", urls.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://abgen-cdn.dcl2.dev", urls.Url(DecentralandUrl.LodAssetBundlesCDN));
            Assert.AreEqual("https://abgen-cdn.dcl2.dev/LOD", urls.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual("https://abgen-cdn.dcl2.dev/SatelliteMaps", urls.Url(DecentralandUrl.SatelliteMapTiles));
            Assert.AreEqual("abgen-lods-https---abgen-cdn-dcl2-dev", urls.AbgenLodsCacheKey);
            Assert.AreEqual("https://dcl2.dev/asset-bundle-registry", urls.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual("https://dcl2.dev/asset-bundle-registry/entities/versions", urls.Url(DecentralandUrl.AssetBundleRegistryVersion));
            Assert.AreEqual("https://dcl2.dev/asset-bundle-registry/entities/active", urls.Url(DecentralandUrl.EntitiesActive));
            Assert.AreEqual("https://dcl2.dev/asset-bundle-registry/entities/active", urls.Url(DecentralandUrl.EntitiesActiveElements));
            Assert.AreEqual("https://dcl2.dev/asset-bundle-registry/profiles", urls.Url(DecentralandUrl.Profiles));
        }

        [Test]
        public void KeepTheDefaultCdnWhenOnlyTheRegistryIsOverridden()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true, assetBundleFallback: true);
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Zone, RealmOfKind(RealmKind.GenesisCity), ILaunchMode.PLAY,
                cliAssetRegistryUrl: "https://registry.decentraland.zone/custom");

            Assert.AreEqual("https://registry.decentraland.zone/custom/entities/versions", urls.Url(DecentralandUrl.AssetBundleRegistryVersion));
            Assert.AreEqual("https://registry.decentraland.zone/custom/entities/active", urls.Url(DecentralandUrl.EntitiesActive));
            Assert.AreEqual("https://registry.decentraland.zone/custom/entities/active?world_name={0}", urls.Url(DecentralandUrl.WorldEntitiesActive));
            Assert.AreEqual("https://gateway.decentraland.zone/abgen-cdn", urls.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://gateway.decentraland.zone/asset-bundle-registry/profiles", urls.Url(DecentralandUrl.Profiles));
        }

        [Test]
        public void KeepTheFlagDrivenRegistryWhenOnlyTheCdnIsOverridden()
        {
            InitializeFeatureFlags(optimizedAssets: true, customBaseUrl: "https://optimized.example.org");
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Org, new IRealmData.Fake(), ILaunchMode.PLAY,
                cliAssetCdnUrl: "https://cdn.example.org/build/");

            Assert.AreEqual("https://cdn.example.org/build", urls.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://cdn.example.org/build/LOD", urls.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.AreEqual("https://cdn.example.org/build/SatelliteMaps", urls.Url(DecentralandUrl.SatelliteMapTiles));
            Assert.AreEqual("https://optimized.example.org/entities/active", urls.Url(DecentralandUrl.EntitiesActiveElements));
        }

        [TestCase("https://dcl2.dev/")]
        [TestCase("https://edge.example.org/other/")]
        public void KeepOrdinaryAssetRoutesWithoutOverrides(string gatewayPrefix)
        {
            InitializeFeatureFlags(optimizedAssets: false);
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Zone, new IRealmData.Fake(), ILaunchMode.PLAY, cliGatewayPrefix: gatewayPrefix);

            Assert.AreEqual($"{gatewayPrefix}abgen-cdn", urls.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual($"{gatewayPrefix}asset-bundle-registry-abgen", urls.Url(DecentralandUrl.AssetBundleRegistry));
        }

        [TestCase("https://dcl.dev/")]
        [TestCase("https://dcl2.dev/")]
        public void PreferLocalPreviewOverAssetOverrides(string gatewayPrefix)
        {
            InitializeFeatureFlags(optimizedAssets: false);
            var local = new GatewayUrlsSource(DecentralandEnvironment.Custom, new IRealmData.Fake(), ILaunchMode.PLAY,
                customBaseDomain: new Uri(gatewayPrefix).Host, cliGatewayPrefix: gatewayPrefix, localAbBaseUrl: "http://127.0.0.1:5147",
                cliAssetCdnUrl: "https://cdn.example.org", cliAssetRegistryUrl: "https://registry.example.org");
            Assert.AreEqual("https://cdn.example.org/SatelliteMaps", local.Url(DecentralandUrl.SatelliteMapTiles));
            Assert.AreEqual("http://127.0.0.1:5147", local.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("http://127.0.0.1:5147", local.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual("http://127.0.0.1:5147", local.Url(DecentralandUrl.LodAssetBundlesCDN));
            Assert.AreEqual("http://127.0.0.1:5147", local.Url(DecentralandUrl.LodGeneratorCDN));
            Assert.IsNull(local.AbgenLodsCacheKey);
        }

        // Naming a gateway forces routing on, so the flag has no say either way.
        [TestCase(true, "https://gateway.localhost/", "https://gateway.localhost/places/api/places")]
        [TestCase(false, "https://gateway.localhost/", "https://gateway.localhost/places/api/places")]
        [TestCase(false, "https://edge.localhost/gw/", "https://edge.localhost/gw/places/api/places")]
        public void RouteThroughTheGatewayOriginTheArgNames(bool useGateway, string gatewayPrefix, string expected)
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: useGateway);
            var urlsSource = new GatewayUrlsSource(DecentralandEnvironment.Org, new IRealmData.Fake(), ILaunchMode.PLAY, cliGatewayPrefix: gatewayPrefix);

            Assert.AreEqual(expected, urlsSource.Url(DecentralandUrl.ApiPlaces));
        }

        [TestCase(DecentralandEnvironment.Org, true, "https://decentraland.org/reels")]
        [TestCase(DecentralandEnvironment.Org, false, "https://decentraland.org/reels")]
        [TestCase(DecentralandEnvironment.Zone, true, "https://decentraland.zone/reels")]
        [TestCase(DecentralandEnvironment.Zone, false, "https://decentraland.zone/reels")]
        public void ResolveThePublicReelViewer(DecentralandEnvironment environment, bool useGateway, string expected)
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: useGateway);
            GatewayUrlsSource urls = GatewayUrlsSource.CreateForTest(environment, ILaunchMode.PLAY);

            Assert.AreEqual(expected, urls.Url(DecentralandUrl.CameraReelLink));
        }

        [Test]
        public void RoutePlacesPoisAndEventsThroughTheGateway()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            GatewayUrlsSource urlsSource = GatewayUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://gateway.decentraland.org/places/api/places", urlsSource.Url(DecentralandUrl.ApiPlaces));
            Assert.AreEqual("https://gateway.decentraland.org/dcl-lists/pois", urlsSource.Url(DecentralandUrl.POI));
            Assert.AreEqual("https://gateway.decentraland.org/events/api/events", urlsSource.Url(DecentralandUrl.ApiEvents));
        }

        [TestCase("https://gateway.localhost", "https://gateway.localhost/")]
        [TestCase("https://gateway.localhost/", "https://gateway.localhost/")]
        [TestCase("  https://gateway.localhost  ", "https://gateway.localhost/")]
        [TestCase("http://127.0.0.1:8080", "http://127.0.0.1:8080/")]
        [TestCase("https://edge.localhost/gw", "https://edge.localhost/gw/")]
        public void NormalizeAGatewayOrigin(string gatewayUrl, string expected)
        {
            Assert.IsTrue(GatewayUrlsSource.TryNormalizeGatewayPrefix(gatewayUrl, out string prefix), gatewayUrl);
            Assert.AreEqual(expected, prefix);
        }

        // A mistyped gateway would send every supported service somewhere unintended, so MainSceneLoader reports and
        // ends the launch instead of coercing it into something plausible.
        [TestCase("not-a-url")]
        [TestCase("gateway.localhost")]
        [TestCase("ftp://gateway.localhost")]
        [TestCase("https://gateway.localhost?x=1")]
        [TestCase("https://gateway.localhost#fragment")]
        public void RejectAGatewayUrlThatIsNotAnOrigin(string gatewayUrl)
        {
            Assert.IsFalse(GatewayUrlsSource.TryNormalizeGatewayPrefix(gatewayUrl, out _), gatewayUrl);
        }

        // Signed fetch signs the un-gatewayed url, so the custom base has to reverse as cleanly as the default one.
        [Test]
        public void ReverseTheGatewayBaseForSignedFetch()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: false);
            var urlsSource = new GatewayUrlsSource(DecentralandEnvironment.Org, new IRealmData.Fake(), ILaunchMode.PLAY, cliGatewayPrefix: "https://gateway.localhost/");

            Assert.AreEqual("https://places.decentraland.org/api/places", urlsSource.GetOriginalUrl(urlsSource.Url(DecentralandUrl.ApiPlaces)));
        }

        // A realm is requested through the gateway but named by its own url, so every realm base the gateway
        // rewrites has to reverse to the host the realm is known by.
        [TestCase(DecentralandUrl.Genesis, "https://gateway.decentraland.org/realm-provider-ea/main", "https://realm-provider-ea.decentraland.org/main")]
        [TestCase(DecentralandUrl.WorldServer, "https://gateway.decentraland.org/worlds-content-server/world", "https://worlds-content-server.decentraland.org/world")]
        public void ReverseAGatewayedRealmToItsOwnUrl(DecentralandUrl realm, string expectedGatewayed, string expectedOwn)
        {
            // Arrange
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            GatewayUrlsSource urlsSource = GatewayUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            // Act
            string gatewayed = urlsSource.Url(realm);

            // Assert
            Assert.AreEqual(expectedGatewayed, gatewayed);
            Assert.AreEqual(expectedOwn, urlsSource.GetOriginalUrl(gatewayed));
        }

        // A world's scene room is reached through the worlds content server, so it has to be gatewayed like the
        // rest of that host. Left out, a gatewayed session opens its comms handshake against the public deployment.
        [Test]
        public void RouteTheWorldSceneCommsAdapterThroughTheGateway()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            GatewayUrlsSource urlsSource = GatewayUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://gateway.decentraland.org/worlds-content-server/worlds/{0}/scenes/{1}/comms",
                urlsSource.Url(DecentralandUrl.WorldCommsAdapter));
        }

        [Test]
        public void KeepGatewayRoutingWhenOptimizedAssetsDisabled()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            GatewayUrlsSource urlsSource = GatewayUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);

            Assert.AreEqual("https://gateway.decentraland.org/abgen-cdn", urlsSource.Url(DecentralandUrl.AssetBundlesCDN));
            Assert.AreEqual("https://gateway.decentraland.org/asset-bundle-registry-abgen", urlsSource.Url(DecentralandUrl.AssetBundleRegistry));
            Assert.AreEqual("https://gateway.decentraland.org/asset-bundle-registry-abgen/entities/versions", urlsSource.Url(DecentralandUrl.AssetBundleRegistryVersion));
        }

        [Test]
        public void KeepNonDecentralandHostsOffTheGateway()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            var urlsSource = new GatewayUrlsSource(DecentralandEnvironment.Org, new IRealmData.Fake(), ILaunchMode.PLAY, cliGatekeeperUrl: "https://gatekeeper.example.com");

            Assert.AreEqual("https://gatekeeper.example.com/get-scene-adapter", urlsSource.Url(DecentralandUrl.GateKeeperSceneAdapter));

            GatewayUrlsSource defaultSource = GatewayUrlsSource.CreateForTest(DecentralandEnvironment.Org, ILaunchMode.PLAY);
            Assert.AreEqual("https://gateway.decentraland.org/comms-gatekeeper/get-scene-adapter", defaultSource.Url(DecentralandUrl.GateKeeperSceneAdapter));
        }

        [TestCase("https://gk.decentraland.org:8443")]
        [TestCase("https://sub.decentraland.org@evil.example.com")]
        [TestCase("https://x.decentraland.evil.example.com")]
        [TestCase("https://gk.decentraland.org.")]
        public void KeepHostsOutsideTheBaseDomainShapeOffTheGateway(string customHost)
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            var urlsSource = new GatewayUrlsSource(DecentralandEnvironment.Org, new IRealmData.Fake(), ILaunchMode.PLAY, cliGatekeeperUrl: customHost);

            Assert.AreEqual($"{customHost}/get-scene-adapter", urlsSource.Url(DecentralandUrl.GateKeeperSceneAdapter));
        }

        [TestCase(DecentralandEnvironment.Org, IDecentralandUrlsSource.ORG_DOMAIN)]
        [TestCase(DecentralandEnvironment.Zone, IDecentralandUrlsSource.ZONE_DOMAIN)]
        public void SelectTheEnvironmentsOwnDomain(DecentralandEnvironment environment, string expectedBaseDomain)
        {
            Assert.AreEqual(expectedBaseDomain, DecentralandUrlsSource.ResolveBaseDomain(environment, null));
        }

        [TestCase(DecentralandEnvironment.Org, IDecentralandUrlsSource.ORG_DOMAIN)]
        [TestCase(DecentralandEnvironment.Zone, IDecentralandUrlsSource.ZONE_DOMAIN)]
        public void ReportTheDomainUrlsResolveAgainst(DecentralandEnvironment environment, string expectedBaseDomain)
        {
            InitializeFeatureFlags(optimizedAssets: false);
            Assert.AreEqual(expectedBaseDomain, DecentralandUrlsSource.CreateForTest(environment, ILaunchMode.PLAY).BaseDomain);
        }

        [TestCase("worlds-content-server." + CUSTOM_DOMAIN, true)]
        [TestCase("a.b." + CUSTOM_DOMAIN, true)]                  // nested subdomains are still below it
        [TestCase(CUSTOM_DOMAIN, false)]                          // the domain itself is not a subdomain of itself
        [TestCase(CUSTOM_DOMAIN + ".attacker.com", false)]        // suffix-spoof
        [TestCase("evil-" + CUSTOM_DOMAIN, false)]                // no '.' boundary
        [TestCase("online", false)]                               // shorter than the domain
        public void MatchOnlySubdomainsOfADomain(string host, bool expected)
        {
            Assert.AreEqual(expected, IDecentralandUrlsSource.IsSubdomainOf(host, CUSTOM_DOMAIN), host);
        }

        [TestCase("worlds-content-server." + CUSTOM_DOMAIN, true)]
        [TestCase(CUSTOM_DOMAIN, true)]                           // the domain is a host in its own right here
        [TestCase("WORLDS-CONTENT-SERVER.INTERCONNECTED.ONLINE", true)]
        [TestCase(CUSTOM_DOMAIN + ".attacker.com", false)]
        [TestCase("evil-" + CUSTOM_DOMAIN, false)]
        public void MatchAnyHostWithinADomain(string host, bool expected)
        {
            Assert.AreEqual(expected, IDecentralandUrlsSource.IsHostWithinDomain(host, CUSTOM_DOMAIN), host);
        }

        [TestCase(CUSTOM_DOMAIN, CUSTOM_DOMAIN)]
        [TestCase("  " + CUSTOM_DOMAIN + "  ", CUSTOM_DOMAIN)] // padded by a shell or launcher
        [TestCase("." + CUSTOM_DOMAIN, CUSTOM_DOMAIN)]         // written as a suffix
        public void TakeBaseDomainFromTheCustomEnvironment(string customBaseDomain, string expectedBaseDomain)
        {
            InitializeFeatureFlags(optimizedAssets: false);
            Assert.AreEqual(expectedBaseDomain, DecentralandUrlsSource.CreateForTest(customBaseDomain, ILaunchMode.PLAY).BaseDomain);
        }

        [TestCase(DecentralandEnvironment.Custom, null)]                            // Custom has no domain of its own
        [TestCase(DecentralandEnvironment.Custom, "   ")]
        [TestCase(DecentralandEnvironment.Custom, "https://" + CUSTOM_DOMAIN)]      // a url, not a domain
        [TestCase(DecentralandEnvironment.Custom, CUSTOM_DOMAIN + "/path")]
        [TestCase(DecentralandEnvironment.Custom, CUSTOM_DOMAIN + ":8443")]
        [TestCase(DecentralandEnvironment.Custom, "evil.example@" + CUSTOM_DOMAIN)] // userinfo smuggled into the domain
        [TestCase(DecentralandEnvironment.Org, CUSTOM_DOMAIN)]                      // a base domain the environment would ignore
        [TestCase(DecentralandEnvironment.Zone, CUSTOM_DOMAIN)]
        public void RejectAMisconfiguredBaseDomain(DecentralandEnvironment environment, string? customBaseDomain)
        {
            Assert.Throws<ArgumentException>(() => DecentralandUrlsSource.ResolveBaseDomain(environment, customBaseDomain));
        }

        [TestCase(DecentralandUrl.Host, "https://" + CUSTOM_DOMAIN)]
        [TestCase(DecentralandUrl.PeerAbout, "https://peer." + CUSTOM_DOMAIN + "/about")]
        [TestCase(DecentralandUrl.PeerContent, "https://peer." + CUSTOM_DOMAIN + "/content/contents")]
        [TestCase(DecentralandUrl.Servers, "https://peer." + CUSTOM_DOMAIN + "/lambdas/contracts/servers")]
        [TestCase(DecentralandUrl.FeatureFlags, "https://feature-flags." + CUSTOM_DOMAIN)]
        [TestCase(DecentralandUrl.CameraReelLink, "https://reels." + CUSTOM_DOMAIN)]
        [TestCase(DecentralandUrl.Gatekeeper, "https://comms-gatekeeper." + CUSTOM_DOMAIN)]
        [TestCase(DecentralandUrl.GateKeeperSceneAdapter, "https://comms-gatekeeper." + CUSTOM_DOMAIN + "/get-scene-adapter")]
        [TestCase(DecentralandUrl.LocalGateKeeperSceneAdapter, "https://comms-gatekeeper-local." + CUSTOM_DOMAIN + "/get-scene-adapter")]
        [TestCase(DecentralandUrl.Genesis, "https://realm-provider-ea." + CUSTOM_DOMAIN + "/main")]
        [TestCase(DecentralandUrl.WorldServer, "https://worlds-content-server." + CUSTOM_DOMAIN + "/world")]
        [TestCase(DecentralandUrl.Pulse, "pulse-server." + CUSTOM_DOMAIN)]
        [TestCase(DecentralandUrl.ApiRpc, "wss://rpc." + CUSTOM_DOMAIN)]
        [TestCase(DecentralandUrl.ChainRpc, "https://rpc." + CUSTOM_DOMAIN)]
        [TestCase(DecentralandUrl.CastPresenterService, "https://cast-presenter-service." + CUSTOM_DOMAIN)]
        public void MoveEveryHostOntoTheCustomBaseDomain(DecentralandUrl url, string expected)
        {
            InitializeFeatureFlags(optimizedAssets: false);
            DecentralandUrlsSource urlsSource = DecentralandUrlsSource.CreateForTest(CUSTOM_DOMAIN, ILaunchMode.PLAY);

            Assert.AreEqual(expected, urlsSource.Url(url));
        }

        /// <summary>
        ///     The whole point of the base-domain seam: nothing may still resolve to a decentraland host, and no
        ///     template may leak its unsubstituted token. A new url added with a hand-written domain fails here.
        /// </summary>
        [Test]
        public void LeaveNoDecentralandHostBehindOnACustomBaseDomain()
        {
            InitializeFeatureFlags(optimizedAssets: false);
            var urlsSource = new DecentralandUrlsSource(DecentralandEnvironment.Custom, Substitute.For<IRealmData>(), ILaunchMode.PLAY, customBaseDomain: CUSTOM_DOMAIN);

            foreach (DecentralandUrl url in Enum.GetValues(typeof(DecentralandUrl)))
            {
                string resolved = urlsSource.Probe(url);

                // Off-platform links that are decentraland's own marketing surface, not a backend host a custom
                // deployment could serve.
                if (url == DecentralandUrl.DecentralandWorlds)
                    continue;

                foreach (string domain in IDecentralandUrlsSource.ALL_DOMAINS)
                    Assert.IsTrue(resolved.IndexOf(domain, StringComparison.OrdinalIgnoreCase) < 0, $"{url} still resolves to {domain}: {resolved}");
            }
        }

        [TestCase(DecentralandEnvironment.Org, null, "https://feature-flags." + IDecentralandUrlsSource.ORG_DOMAIN)]
        [TestCase(DecentralandEnvironment.Zone, null, "https://feature-flags." + IDecentralandUrlsSource.ZONE_DOMAIN)]
        [TestCase(DecentralandEnvironment.Custom, CUSTOM_DOMAIN, "https://feature-flags." + CUSTOM_DOMAIN)]
        public void ResolveThePreLoginFeatureFlagsHost(DecentralandEnvironment environment, string? customBaseDomain, string expected)
        {
            Assert.AreEqual(expected, DecentralandUrlsSource.GetFeatureFlagsUrl(environment, customBaseDomain));
        }

        [Test]
        public void RouteACustomBaseDomainThroughItsOwnGateway()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            GatewayUrlsSource urlsSource = GatewayUrlsSource.CreateForTest(CUSTOM_DOMAIN, ILaunchMode.PLAY);

            Assert.AreEqual("https://gateway." + CUSTOM_DOMAIN + "/auth-api", urlsSource.Url(DecentralandUrl.ApiAuth));
            Assert.AreEqual("https://gateway." + CUSTOM_DOMAIN + "/comms-gatekeeper/get-scene-adapter", urlsSource.Url(DecentralandUrl.GateKeeperSceneAdapter));
            Assert.AreEqual("https://gateway." + CUSTOM_DOMAIN + "/comms-gatekeeper/private-messages/token", urlsSource.Url(DecentralandUrl.ChatAdapter));

            // Its host is composed from the base domain like any other, so it routes through the gateway here
            // exactly as it does on org.
            Assert.AreEqual("https://gateway." + CUSTOM_DOMAIN + "/comms-gatekeeper-local/get-scene-adapter", urlsSource.Url(DecentralandUrl.LocalGateKeeperSceneAdapter));
        }

        [Test]
        public void KeepTheGatekeeperOverrideAboveTheCustomBaseDomain()
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            var urlsSource = new GatewayUrlsSource(DecentralandEnvironment.Custom, new IRealmData.Fake(), ILaunchMode.PLAY, cliGatekeeperUrl: "https://gk.example.com", customBaseDomain: CUSTOM_DOMAIN);

            Assert.AreEqual("https://gk.example.com/get-scene-adapter", urlsSource.Url(DecentralandUrl.GateKeeperSceneAdapter));
            Assert.AreEqual("https://gk.example.com/get-scene-adapter", urlsSource.Url(DecentralandUrl.LocalGateKeeperSceneAdapter));
        }

        [Test]
        public void ResolveIdentityUrlsFromTheEnvironmentWhenTheRealmIsALocalScene()
        {
            var urlsSource = new DecentralandUrlsSource(DecentralandEnvironment.Zone, RealmOfKind(RealmKind.LocalScene), ILaunchMode.LOCAL_SCENE_DEVELOPMENT);

            Assert.AreEqual("https://peer.decentraland.zone/content/entities/", urlsSource.Url(DecentralandUrl.EntitiesDeployment));
            Assert.AreEqual("https://peer.decentraland.zone/lambdas", urlsSource.Url(DecentralandUrl.Lambdas));
        }

        [TestCase(RealmKind.GenesisCity)]
        [TestCase(RealmKind.World)]
        public void ResolveIdentityUrlsFromTheRealmWhenItServesThem(RealmKind kind)
        {
            var urlsSource = new DecentralandUrlsSource(DecentralandEnvironment.Zone, RealmOfKind(kind), ILaunchMode.PLAY);

            Assert.AreEqual("http://127.0.0.1:8000/content/entities/", urlsSource.Url(DecentralandUrl.EntitiesDeployment));
            Assert.AreEqual("http://127.0.0.1:8000/lambdas", urlsSource.Url(DecentralandUrl.Lambdas));
        }

        [TestCase(false, "https://gateway.decentraland.zone/asset-bundle-registry-abgen/entities/active")]
        [TestCase(true, "http://127.0.0.1:8000/content/entities/active")]
        public void ResolveScenePointersIndependentlyOfStagingAssets(bool useRealmScenePointers, string expectedSceneUrl)
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true, assetBundleFallback: true);
            IRealmData realm = RealmOfKind(RealmKind.GenesisCity);
            realm.Ipfs.EntitiesActiveEndpoint.Returns(URLDomain.FromString("http://127.0.0.1:8000/content/entities/active"));
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Zone, realm, ILaunchMode.PLAY, useRealmScenePointers: useRealmScenePointers);

            Assert.AreEqual(expectedSceneUrl, urls.Url(DecentralandUrl.EntitiesActive));
            Assert.AreEqual(useRealmScenePointers ? expectedSceneUrl : expectedSceneUrl + "?world_name={0}", urls.Url(DecentralandUrl.WorldEntitiesActive));
            Assert.AreEqual("https://gateway.decentraland.zone/asset-bundle-registry-abgen/entities/active", urls.Url(DecentralandUrl.EntitiesActiveElements));
            Assert.AreEqual("https://feature-flags.decentraland.zone", urls.Url(DecentralandUrl.FeatureFlags));
        }

        [TestCase(null, "pulse-server.decentraland.zone")]
        [TestCase("relay.example.test", "relay.example.test")]
        public void ResolvePulseWithoutChangingTheServiceDomain(string? overrideHost, string expectedHost)
        {
            InitializeFeatureFlags(optimizedAssets: false, useGateway: true);
            var urls = new GatewayUrlsSource(DecentralandEnvironment.Zone, RealmOfKind(RealmKind.GenesisCity), ILaunchMode.PLAY, pulseHost: overrideHost);

            Assert.AreEqual(expectedHost, urls.Url(DecentralandUrl.Pulse));
            Assert.AreEqual("https://gateway.decentraland.zone/auth-api", urls.Url(DecentralandUrl.ApiAuth));
        }

        private static IRealmData RealmOfKind(RealmKind kind)
        {
            var ipfs = Substitute.For<IIpfsRealm>();
            ipfs.EntitiesBaseUrl.Returns(URLDomain.FromString("http://127.0.0.1:8000/content/entities/"));
            ipfs.LambdasBaseUrl.Returns(URLDomain.FromString("http://127.0.0.1:8000/lambdas"));

            var realmData = Substitute.For<IRealmData>();
            realmData.Configured.Returns(true);
            realmData.Ipfs.Returns(ipfs);
            realmData.RealmType.Returns(new ReactiveProperty<RealmKind>(kind));

            return realmData;
        }
    }
}
