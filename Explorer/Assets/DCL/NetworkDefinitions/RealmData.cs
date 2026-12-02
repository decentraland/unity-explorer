using CommunicationData.URLHelpers;
using DCL.Ipfs;
using DCL.Utilities;
using System;
using System.Text;

// ReSharper disable once CheckNamespace
namespace ECS
{
    /// <summary>
    ///     Reference data that is retained in a single instance
    /// </summary>
    public class RealmData : IRealmData
    {
        private const int DEFAULT_NETWORK_ID = 1;

        private readonly ReactiveProperty<RealmKind> realmType = new (RealmKind.Uninitialized);

        private IIpfsRealm ipfs = InvalidIpfsRealm.Instance;
        private URLDomain publicBaseUrl = URLDomain.EMPTY;
        private bool hasSceneURNs;
        private string pendingWorldCommsSecret = string.Empty;
        private URLDomain? pendingSecretScope;

        public string RealmName { get; private set; }
        public int NetworkId { get; private set; }
        public string CommsAdapter { get; private set; }
        public string Protocol { get; private set; }
        public string Hostname { get; private set; }
        public bool IsLocalSceneDevelopment { get; private set; }
        public string WorldCommsSecret { get; private set; }
        public bool Configured { get; private set; }
        public float? SkyboxFixedHour { get; private set; }

        /// <summary>
        ///     World manifest from asset-bundle-registry (occupied parcels, spawn coordinate, total). Null when not fetched or not applicable.
        /// </summary>
        public WorldManifest WorldManifest { get; private set; }

        public bool SingleScene
        {
            get
            {
                Validate();

                if (RealmType.Value is RealmKind.GenesisCity)
                    return false;

                if (RealmType.Value is RealmKind.LocalScene)
                    return true;

                //World Analysis
                //Means that this is a single scene world or that this world does not have access to the
                //a gatekeeper per room
                if(WorldManifest.IsEmpty)
                    return true;

                return false;
            }
        }

        public IReadonlyReactiveProperty<RealmKind> RealmType => realmType;

        public IIpfsRealm Ipfs
        {
            get
            {
                Validate();
                return ipfs;
            }
        }

        public URLDomain PublicBaseUrl
        {
            get
            {
                Validate();
                return publicBaseUrl;
            }
        }

        public bool ScenesAreFixed
        {
            get
            {
                Validate();

                if (RealmType.Value is RealmKind.GenesisCity)
                    return false;

                if (RealmType.Value is RealmKind.LocalScene)
                    return false;

                //TODO: Worlds that use the Genesis discoverability.
                //For now, all worlds and their scenes are fetched on startup
                return true;
            }
        }

        /// <summary>
        /// Create an empty data to configure later
        /// </summary>
        public RealmData()
        {
            RealmName = string.Empty;
            CommsAdapter = string.Empty;
            Protocol = string.Empty;
            Hostname = string.Empty;
            WorldCommsSecret = string.Empty;
            WorldManifest = WorldManifest.Empty;
        }

        //Testing purposes
        public RealmData(IIpfsRealm ipfsRealm)
        {
            Reconfigure(ipfsRealm, ipfsRealm.CatalystBaseUrl, string.Empty, DEFAULT_NETWORK_ID, string.Empty, string.Empty, string.Empty, false, WorldManifest.Empty);
        }

        public void Reconfigure(IIpfsRealm ipfsRealm, URLDomain publicRealmUrl, string realmName, int networkId, string commsAdapter, string protocol,
            string hostname, bool isLocalSceneDevelopment, WorldManifest worldManifest, float? skyboxFixedHour = null,
            URLDomain realmUrl = default) // Security: omitting realmUrl clears any pending world secret (fail-closed).
        {
            IsDirty = true;
            Configured = true;
            RealmName = realmName;
            hasSceneURNs = ipfsRealm.SceneUrns is { Count: > 0 };
            ipfs = ipfsRealm;
            publicBaseUrl = publicRealmUrl;
            CommsAdapter = commsAdapter;
            Protocol = protocol;
            NetworkId = networkId;
            Hostname = hostname;
            IsLocalSceneDevelopment = isLocalSceneDevelopment;
            WorldManifest = worldManifest;
            SkyboxFixedHour = skyboxFixedHour;

            if (isLocalSceneDevelopment)
                realmType.Value = RealmKind.LocalScene;
            else if (!hasSceneURNs)
                realmType.Value = RealmKind.GenesisCity;
            else
                realmType.Value = RealmKind.World;

            // Pending is kept on a match so the same realm can be reconfigured again without re-validation.
            if (pendingSecretScope.HasValue && !string.IsNullOrEmpty(realmUrl.Value) && pendingSecretScope.Value == realmUrl)
                WorldCommsSecret = pendingWorldCommsSecret;
            else
            {
                WorldCommsSecret = string.Empty;
                ClearPendingWorldCommsSecret();
            }
        }

        public void SetPendingWorldCommsSecret(URLDomain validatedRealm, string secret)
        {
            if (string.IsNullOrEmpty(validatedRealm.Value))
                return;

            pendingSecretScope = validatedRealm;
            pendingWorldCommsSecret = secret;
        }

        public void ClearPendingWorldCommsSecret()
        {
            pendingSecretScope = null;
            pendingWorldCommsSecret = string.Empty;
        }

        /// <summary>
        ///     Make the data invalid (forbidding access to the URLs)
        /// </summary>
        public void Invalidate()
        {
            Configured = false;

            // Pending survives so a password validated for the upcoming realm isn't lost before Reconfigure applies it.
            WorldCommsSecret = string.Empty;
            ipfs = InvalidIpfsRealm.Instance;
            publicBaseUrl = URLDomain.EMPTY;
            WorldManifest.Dispose();
            WorldManifest = WorldManifest.Empty;
            SkyboxFixedHour = null;
            realmType.Value = RealmKind.Uninitialized;
        }

        private void Validate()
        {
            if (!Configured)
                throw new InvalidOperationException("RealmData has not been configured");
        }

        public bool IsDirty { get; set; } = true;

        public override string ToString()
        {
            if (!Configured)
                return "[RealmData: Not Configured]";

            var sb = new StringBuilder();
            sb.AppendLine("[RealmData Snapshot]");
            sb.AppendLine($"  - Realm Name: {RealmName}");
            sb.AppendLine($"  - Network ID: {NetworkId}");
            sb.AppendLine($"  - Realm Type: {RealmType.Value}");
            sb.AppendLine($"  - Hostname: {Hostname}");
            sb.Append("  - Public Base URL: ").AppendLine(PublicBaseUrl.Value);
            sb.AppendLine($"  - Protocol: {Protocol}");
            sb.AppendLine($"  - Comms Adapter: {CommsAdapter}");
            sb.AppendLine("  - IPFS Endpoints:");
            sb.AppendLine($"    - Content URL: {Ipfs.ContentBaseUrl}");
            sb.AppendLine($"    - Lambdas URL: {Ipfs.LambdasBaseUrl}");
            sb.AppendLine($"    - Scene URNs: {(Ipfs.SceneUrns is { Count: > 0 } ? string.Join(", ", Ipfs.SceneUrns) : "N/A")}");
            sb.AppendLine("  - Flags:");
            sb.AppendLine($"    - Is Local Scene Dev: {IsLocalSceneDevelopment}");
            sb.AppendLine($"    - Scenes Are Fixed: {ScenesAreFixed}");
            sb.AppendLine($"    - Is Dirty: {IsDirty}");
            return sb.ToString();
        }
    }
}
