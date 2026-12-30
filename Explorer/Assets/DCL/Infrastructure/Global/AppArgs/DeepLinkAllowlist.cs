using DCL.Multiplayer.Connections.DecentralandUrls;
using System;
using System.Collections.Generic;

namespace Global.AppArgs
{
    /// <summary>
    ///     Deny-by-default allowlist of query params a <c>decentraland://</c> deep link may inject into app-args.
    ///     Shared by the cold-start argv path and the runtime bridge path (both funnel through
    ///     <see cref="ApplicationParametersParser.ProcessDeepLinkParameters(string,System.Collections.Generic.Dictionary{string,string})" />).
    ///     <para>
    ///     A deep link is fully attacker-controllable — anyone can craft one and get a victim to open it — so
    ///     params fall into four tiers:
    ///     </para>
    ///     <list type="bullet">
    ///         <item>
    ///             <b>Always permitted</b> — benign navigation / share / login intents whose worst case is already
    ///             gated elsewhere (a consent prompt, a matching login token, a plain coordinate, a closed
    ///             Decentraland-owned enum, or a read-only log view): realm, position, community, signin,
    ///             authRequestId, force-open-backpack, spawnpoint, dclenv, self-preview-builder-collections,
    ///             scene-console.
    ///         </item>
    ///         <item>
    ///             <b>Permitted only for a whitelisted realm</b> — the local-development params Creator Hub and the
    ///             SDK (<c>sdk-commands</c>) attach to their preview deep links: hub, skip-auth-screen,
    ///             landscape-terrain-enabled, multi-instance, local-ab, mcp, mcp-port — plus the loading-benchmark
    ///             param measure-loading-time. A realm is "whitelisted" when
    ///             it is loopback (127.0.0.1 / localhost / [::1]) OR it names a world of the
    ///             <c>deeplink-whitelisted-worlds</c> feature flag, bare or by its exact World server address (see
    ///             <see cref="IsRealmWhitelisted" /> and
    ///             <see cref="SetWhitelistedWorlds" />). A remote-realm deep link from a web page can never enable
    ///             them unless that exact world was explicitly whitelisted. All but the MCP pair are individually
    ///             low-harm — an analytics tag, a cosmetic toggle, an instance count, a screen skip that still forces
    ///             auth when no valid identity is cached, a benchmark that quits instead of bypassing that auth, or
    ///             asset loading pointed at the realm the link already
    ///             targets — and the whitelisted-realm gate confines them to the dev context.
    ///             <c>mcp</c>/<c>mcp-port</c> start an unauthenticated loopback control port and are the one
    ///             non-low-harm pair in this set; they lean on the gate plus the server's own 127.0.0.1 bind and
    ///             Origin check — see the per-key comment for what the gate does and does not cover.
    ///         </item>
    ///         <item>
    ///             <b>Permitted only for a loopback realm</b> (see <see cref="IsLoopbackRealm" />) — local-scene, which
    ///             needs a scene server on this machine. A whitelisted world does not unlock it.
    ///         </item>
    ///         <item>
    ///             <b>Never permitted</b> — everything else, in particular params that launch code
    ///             (<c>creator-hub-bin-path</c>, <c>launch-cdp-monitor-on-start</c> — SEC-005); point the client at
    ///             attacker infrastructure (<c>comms-adapter</c>, <c>gatekeeper-url</c>, <c>friends-api-url</c> —
    ///             SEC-052, <c>feature-flags-url</c>/<c>-hostname</c>/<c>-user-id</c>, <c>pulse</c>,
    ///             <c>gateway</c>); move the client
    ///             onto another chain (<c>base-domain</c>, <c>eth-network</c>); bypass a version/specs screen
    ///             (<c>skip-version-check</c>, <c>skip-minimum-specs-screen</c>); or enable the remaining dev/test
    ///             modes (<c>debug</c>, <c>autopilot</c>, <c>alttester</c>, <c>simulate*</c>). A whitelisted realm
    ///             does not unlock these: unlike the tiers above, a key that is in no set is dropped for every
    ///             realm.
    ///         </item>
    ///     </list>
    ///     The permitted sets and the world whitelist are a product decision —
    ///     changing them requires sign-off.
    /// </summary>
    public static class DeepLinkAllowlist
    {
        private static readonly HashSet<string> PERMITTED_KEYS = new()
        {
            // Which world/realm to enter. Attacker-controllable, but never applied silently: the switch is routed
            // through the ChangeRealm consent prompt (SEC-004) and a host-suffix environment check.
            AppArgsFlags.REALM,

            // Target parcel "x,y" to land on. A plain coordinate — no security impact.
            AppArgsFlags.POSITION,

            // Community id shown as a "view this community" notification; opening the card is a user action. Benign UI.
            AppArgsFlags.COMMUNITY,

            // Login flow: opaque identity id from the auth website's signin link. Consumed only while a local login
            // is actively awaiting one AND AUTH_REQUEST_ID matches the request that minted it (see DeepLinkHandle).
            AppArgsFlags.SIGNIN,

            // Login flow: binds a signin link to the login that requested it; inert without a matching pending login.
            AppArgsFlags.AUTH_REQUEST_ID,

            // Opens the user's own backpack panel on landing (shipped deep-link feature). Benign in-client navigation.
            AppArgsFlags.FORCE_OPEN_BACKPACK,

            // Named spawn point within the destination scene (#9369). A landing refinement in the same class as
            // POSITION — it only picks where inside an already-permitted realm/position navigation the user arrives,
            // with no capability, infra, or exec impact.
            AppArgsFlags.SPAWN_POINT,

            // Builder collection ids to preview unreleased wearables/emotes with. This is the documented one-click
            // creator flow (docs/unreleased-wearables-emotes-preview.md), and a deep link carries no realm, so the
            // whitelisted-realm tier below could not serve it. Three properties keep it in this tier: every id must
            // parse as a GUID before it reaches a URL (BuilderCollectionIds.IsValid), the Builder API itself only
            // serves a collection to its owner or an authorized curator, and the preview is local — equipping does not
            // publish a profile change.
            AppArgsFlags.SELF_PREVIEW_BUILDER_COLLECTIONS,

            // Target environment (org|zone). Not realm-gated: the login callbacks and jump-in links that carry
            // it have no realm at all, so the loopback-realm condition below could never pass for them and the session
            // would silently fall back to the default environment. Safe on its own — a closed Decentraland-owned enum,
            // parsed with Enum.TryParse where it is consumed and ignored when it does not match, never a URL, so it
            // cannot point the client at attacker infrastructure. Worst case is a session in a Decentraland-owned test
            // environment, strictly less capable than the attacker-supplied REALM above.
            AppArgsFlags.ENVIRONMENT,

            // Opens the per-scene JS console: a read-only view of the log lines the running scene already emits, and
            // Opens the debug menu with its informational widget categories — scene logs, performance, memory,
            // room and realm info, entity requests, analytics, and web request metrics. Not realm-gated (product
            // production realms and worlds to diagnose a deployed scene, which is exactly what the whitelisted-realm
            // tier below forbids. It unlocks no capability of its own: it loads no content, changes no endpoint, and
            // the menu it opens is restricted to the informational widget categories (see DebugUtilitiesContainer) —
            // the full debug panel still needs the never-permitted "debug". Worst case is a session logging verbosely
            // (ReportHub.EnforceUnconditionalVerboseLogs) with a log panel on screen.
            AppArgsFlags.SCENE_CONSOLE,
        };

        // Local-development params Creator Hub / sdk-commands attach to preview deep links. Permitted ONLY when the
        // target realm is whitelisted — loopback OR a world configured in the deeplink-whitelisted-worlds feature flag
        // (see IsRealmWhitelisted). A remote-realm deep link can never enable them unless that world was explicitly
        // whitelisted. The SEC-005 exec params (creator-hub-bin-path, launch-cdp-monitor-on-start) are deliberately
        // NOT here; they stay dropped for every realm.
        private static readonly HashSet<string> WHITELISTED_REALM_PERMITTED_KEYS = new()
        {
            // Marks the session as launched from the Creator Hub (analytics trait only — no capability unlock).
            AppArgsFlags.DCL_EDITOR,

            // Skips the login screen. Cannot bypass authentication: auth is still forced when no valid identity is
            // cached (RealUserInAppInitializationFlow). A convenience for the local-dev loop.
            AppArgsFlags.SKIP_AUTH_SCREEN,

            // Toggles landscape terrain rendering. Cosmetic.
            AppArgsFlags.LANDSCAPE_TERRAIN_ENABLED,

            // Allows multiple client instances (local multi-instance dev workflow).
            AppArgsFlags.MULTIPLE_RUNNING_INSTANCES,

            // Starts the embedded MCP automation server so a coding agent can drive the client (#9339). The odd one
            // out in this set: the listener binds 127.0.0.1 with no auth token, so any local process can screenshot
            // the viewport, run chat commands as the signed-in user, and move the player. Loopback-gated because the
            // only launch that needs it is the local dev loop — sdk-commands forwards --mcp into a deep link whose
            // realm is the scene server it just started on 127.0.0.1. The gate drops the drive-by link that would
            // enable it against a production realm; it does not make the flag unreachable, since a crafted link can
            // supply a loopback realm of its own.
            AppArgsFlags.MCP,

            // Port the server above listens on. Presence alone also starts it (MCP_PORT implies MCP), so it carries
            // the same gate; the value is clamped to 1024-65535 and falls back to the default port (McpServerPlugin).
            AppArgsFlags.MCP_PORT,

            // Legacy, ignored by the client (local asset bundles are what local scene development always does),
            // but still forwarded by Creator Hub into preview deep links. Kept permitted so it is not listed as a
            // denied parameter in the startup warning; it unlocks nothing.
            AppArgsFlags.LOCAL_AB,

            // Local-scene development only: skips the embedded abgen sidecar and loads the scene's raw GLTFs. A
            // pure boolean that removes a capability (no bundle server is started), so it adds no
            // attacker-controllable input; whitelisted-realm-gated only because it is meaningless elsewhere.
            AppArgsFlags.LSD_RAW_GLTF,

            // Runs the loading-time benchmark (LoadingTimeBenchmark reports stage timings to analytics) and, like
            // autopilot, suppresses the auth screen — it cannot bypass authentication: when no valid identity is
            // cached the client quits instead (RealUserInAppInitializationFlow). Whitelisted-realm-gated because
            // it's a CI based action used internally on a specific realm.
            AppArgsFlags.MEASURE_LOADING_TIME,
        };

        // Params that need a scene server on this machine. Permitted ONLY when the target realm is loopback (see
        // IsLoopbackRealm); the deeplink-whitelisted-worlds feature flag does not extend to them.
        private static readonly HashSet<string> LOOPBACK_REALM_PERMITTED_KEYS = new()
        {
            // Enables local-scene-development mode (opens an LSD websocket to the realm). Only meaningful against a
            // local dev server.
            AppArgsFlags.LOCAL_SCENE,
        };

        // The World server address (DecentralandUrl.WorldServer) around the base domain:
        // https://worlds-content-server.{BaseDomain}/world/{name}
        private const string WORLD_SERVER_PREFIX = "https://worlds-content-server.";
        private const string WORLD_PATH = "/world/";
        private const string HTTPS_DEFAULT_PORT = ":443";

        // None of these can be part of a world name, so a value holding one is an address or a path.
        private static readonly char[] ADDRESS_CHARACTERS = { ':', '/', '\\', '?', '#', '@', '%' };

        // World names without their address, set from the deeplink-whitelisted-worlds feature flag. Empty
        // means loopback-only — the safe default when feature flags are unavailable (e.g. before they are fetched).
        private static HashSet<string> whitelistedWorlds = new(StringComparer.OrdinalIgnoreCase);

        // The one base domain whose World server is accepted, or null for the decentraland family. Set from
        // IDecentralandUrlsSource.BaseDomain; see SetTrustedBaseDomain.
        private static string? trustedBaseDomain;

        /// <summary>
        ///     Declares the base domain this client is deployed under — pass
        ///     <see cref="IDecentralandUrlsSource.BaseDomain" />, the single source for it. A domain of the
        ///     decentraland family keeps the whole family trusted (they are one deployment); any other domain
        ///     <i>replaces</i> it, because a client pointed at a custom deployment has no reason to trust
        ///     decentraland-hosted realms. Passing null resets to the decentraland family.
        /// </summary>
        public static void SetTrustedBaseDomain(string? baseDomain)
        {
            string? domain = baseDomain?.Trim();
            trustedBaseDomain = domain is { Length: > 0 } && !IsDecentralandDomain(domain) ? domain : null;
        }

        public static bool IsPermitted(string key) =>
            PERMITTED_KEYS.Contains(key);

        public static bool IsPermittedForWhitelistedRealm(string key) =>
            WHITELISTED_REALM_PERMITTED_KEYS.Contains(key);

        public static bool IsPermittedForLoopbackRealm(string key) =>
            LOOPBACK_REALM_PERMITTED_KEYS.Contains(key);

        /// <summary>
        ///     Sets the trusted worlds from the <c>deeplink-whitelisted-worlds</c> feature flag. Entries are accepted
        ///     in full form (the exact World server address) or short form (a bare ENS name); both are normalized to
        ///     the world name, and an entry in any other form is ignored. Passing null / empty resets to loopback-only.
        /// </summary>
        public static void SetWhitelistedWorlds(IEnumerable<string>? worlds)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (worlds != null)
                foreach (string world in worlds)
                    if (!string.IsNullOrWhiteSpace(world) && TryGetWorldName(world, out string name))
                        set.Add(name);

            whitelistedWorlds = set;
        }

        /// <summary>
        ///     Whether the realm a deep link targets is an http(s) server on this machine.
        /// </summary>
        public static bool IsLoopbackRealm(string? realm) =>

            // The scheme is checked because Uri.IsLoopback is true for any file:/// URI (its host is empty).
            Uri.TryCreate(realm, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.IsLoopback;

        /// <summary>
        ///     Whether a deep link to this realm accepts the whitelisted-realm dev params and enters it without a
        ///     prompt: loopback, or a world listed in the <c>deeplink-whitelisted-worlds</c> feature flag, given as a
        ///     bare name or as its exact World server address.
        /// </summary>
        public static bool IsRealmWhitelisted(string? realm)
        {
            if (string.IsNullOrEmpty(realm))
                return false;

            return IsLoopbackRealm(realm)
                   || (TryGetWorldName(realm, out string name) && whitelistedWorlds.Contains(name));
        }

        // Reads the name out of the exact World server address, or takes a bare name as it is. The address is matched
        // as written, without the normalization Uri applies.
        private static bool TryGetWorldName(string value, out string name)
        {
            name = value;

            if (value.StartsWith(WORLD_SERVER_PREFIX, StringComparison.OrdinalIgnoreCase))
            {
                int pathStart = value.IndexOf(WORLD_PATH, WORLD_SERVER_PREFIX.Length, StringComparison.Ordinal);

                if (pathStart < 0)
                    return false;

                string domain = value.Substring(WORLD_SERVER_PREFIX.Length, pathStart - WORLD_SERVER_PREFIX.Length);

                if (domain.EndsWith(HTTPS_DEFAULT_PORT, StringComparison.Ordinal))
                    domain = domain.Remove(domain.Length - HTTPS_DEFAULT_PORT.Length);

                if (!IsTrustedBaseDomain(domain))
                    return false;

                name = value.Substring(pathStart + WORLD_PATH.Length);

                if (name.EndsWith('/'))
                    name = name.Remove(name.Length - 1);
            }

            return name.Length > 0 && name.IndexOfAny(ADDRESS_CHARACTERS) < 0;
        }

        private static bool IsTrustedBaseDomain(string domain) =>
            trustedBaseDomain != null
                ? string.Equals(domain, trustedBaseDomain, StringComparison.OrdinalIgnoreCase)
                : IsDecentralandDomain(domain);

        private static bool IsDecentralandDomain(string domain)
        {
            // Indexed loop, not foreach: enumerating the IReadOnlyList would allocate an enumerator.
            IReadOnlyList<string> domains = IDecentralandUrlsSource.ALL_DOMAINS;

            for (var i = 0; i < domains.Count; i++)
            {
                if (string.Equals(domain, domains[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
