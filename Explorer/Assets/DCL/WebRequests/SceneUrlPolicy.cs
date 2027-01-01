using CommunicationData.URLHelpers;
using ECS;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Utility.Networking;

namespace DCL.WebRequests
{
    /// <summary>
    ///     The addresses a scene may ask the client to open. Every channel available to a scene shares these rules:
    ///     <list type="bullet">
    ///         <item><see cref="CommonArguments.SchemePolicy.HttpsOnly" />: https and wss, public hosts only.</item>
    ///         <item>
    ///             <see cref="CommonArguments.SchemePolicy.HttpOrHttps" />: also http, ws and hosts of the local network,
    ///             except for the ports the client listens on itself.
    ///         </item>
    ///     </list>
    ///     Any other value is treated as <see cref="CommonArguments.SchemePolicy.HttpsOnly" />.
    /// </summary>
    public static class SceneUrlPolicy
    {
        private const string LOCAL_FILE_PREFIX = "file:///";
        private const string LOCALHOST_SUFFIX = ".localhost";

        private static readonly object RESERVED_PORTS_GATE = new ();

        /// <summary>
        ///     Ports served by the client and its companion tools, listed whether or not this instance has opened them.
        /// </summary>
        private static volatile (int first, int last)[] reservedPorts =
        {
            (8123, 8132), // McpServerPlugin: the default port and its fallbacks
            (5147, 5147), // AbgenSidecar
            (ChromeDevtool.ChromeDevToolHandler.PORT, ChromeDevtool.ChromeDevToolHandler.PORT),
            (13000, 13000), // AltTester Server
        };

        /// <summary>
        ///     Rules for the files of a scene: they can be served by this machine only when the realm is.
        ///     A realm behind a local gateway can be addressed by a subdomain of localhost.
        ///     While no realm is configured, only public addresses are available.
        /// </summary>
        public static CommonArguments.SchemePolicy ForContent(IRealmData realmData) =>
            realmData.Configured && IsServedByThisMachine(realmData.Ipfs.CatalystBaseUrl.Value)
                ? CommonArguments.SchemePolicy.HttpOrHttps
                : CommonArguments.SchemePolicy.HttpsOnly;

        /// <summary>
        ///     Rules for the addresses picked by the code of a scene: the local network is available while a scene is previewed
        ///     from this machine, i.e. in local scene development when both the realm and the scene files are served by it.
        /// </summary>
        public static CommonArguments.SchemePolicy ForSceneCode(IRealmData realmData, URLDomain contentBaseUrl) =>
            realmData.Configured
            && realmData.IsLocalSceneDevelopment
            && LoopbackUrls.IsLoopbackWebUrl(realmData.Ipfs.CatalystBaseUrl.Value)
            && LoopbackUrls.IsLoopbackWebUrl(contentBaseUrl.Value)
                ? CommonArguments.SchemePolicy.HttpOrHttps
                : CommonArguments.SchemePolicy.HttpsOnly;

        /// <summary>
        ///     The part of <paramref name="policy" /> that <paramref name="url" /> needs: an address with a public https host is limited to
        ///     such hosts, redirects included, even where the local network is available.
        /// </summary>
        public static CommonArguments.SchemePolicy Narrow(string url, CommonArguments.SchemePolicy policy) =>
            IsLocal(policy) && AllowsWebRequest(url, CommonArguments.SchemePolicy.HttpsOnly)
                ? CommonArguments.SchemePolicy.HttpsOnly
                : policy;

        public static bool AllowsWebRequest([NotNullWhen(true)] string? url, CommonArguments.SchemePolicy policy) =>
            IsAllowed(url, "https://", IsLocal(policy) ? "http://" : null, policy);

        public static bool AllowsWebSocket(string? url, CommonArguments.SchemePolicy policy) =>
            IsAllowed(url, "wss://", IsLocal(policy) ? "ws://" : null, policy);

        /// <summary>
        ///     Whether <paramref name="url" /> is a <c>file:///path</c> address of a file on this machine. It is available under the same
        ///     rules as http. Network shares are not accepted.
        /// </summary>
        public static bool AllowsLocalFile(string? url, CommonArguments.SchemePolicy policy)
        {
            if (url == null
                || !IsLocal(policy)
                || !url.StartsWith(LOCAL_FILE_PREFIX, StringComparison.OrdinalIgnoreCase)
                || !HasNameAt(url, LOCAL_FILE_PREFIX.Length)
                || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
                || uri.IsUnc
                || uri.Host.Length > 0)
                return false;

            // The path is opened unescaped, with or without the leading slash depending on the platform
            string path = Uri.UnescapeDataString(uri.AbsolutePath);
            return HasNameAt(path, path.StartsWith('/') ? 1 : 0);
        }

        /// <summary>
        ///     Whether the files of a scene can be addressed from <paramref name="url" />: a public https host or, where the local network
        ///     is available, this machine. The host must be followed by a path.
        /// </summary>
        public static bool AllowsContentBase(string? url, CommonArguments.SchemePolicy policy) =>
            AllowsWebRequest(url, policy)
            && (IsServedByThisMachine(url) || AllowsWebRequest(url, CommonArguments.SchemePolicy.HttpsOnly))
            && url.IndexOf('/', url.IndexOf("://", StringComparison.Ordinal) + 3) >= 0;

        /// <summary>
        ///     Links are opened by the system browser, so http is accepted under any rules.
        /// </summary>
        public static bool AllowsExternalLink(string? url, CommonArguments.SchemePolicy policy) =>
            IsAllowed(url, "https://", "http://", policy);

        /// <summary>
        ///     Images with a public http address are downloaded by the media converter, so http is accepted under any rules.
        ///     The request itself needs <see cref="CommonArguments.SchemePolicy.HttpsOrConverted" />.
        /// </summary>
        public static bool AllowsImage(string? url, CommonArguments.SchemePolicy policy) =>
            IsAllowed(url, "https://", "http://", policy);

        /// <summary>
        ///     Adds ports the client listens on to the ones scenes can't address.
        /// </summary>
        public static void ReservePorts(int first, int count)
        {
            (int first, int last) range = (first, first + count - 1);

            lock (RESERVED_PORTS_GATE)
            {
                (int first, int last)[] current = reservedPorts;

                if (Array.IndexOf(current, range) >= 0)
                    return;

                var extended = new (int first, int last)[current.Length + 1];
                current.CopyTo(extended, 0);
                extended[current.Length] = range;
                reservedPorts = extended;
            }
        }

        private static bool IsLocal(CommonArguments.SchemePolicy policy) =>
            policy == CommonArguments.SchemePolicy.HttpOrHttps;

        private static bool IsServedByThisMachine(string url) =>
            LoopbackUrls.IsLoopbackWebUrl(url) || IsLocalhostSubdomain(url);

        private static bool IsLocalhostSubdomain(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.Host.EndsWith(LOCALHOST_SUFFIX, StringComparison.OrdinalIgnoreCase);

        private static bool HasNameAt(string path, int index) =>
            path.Length > index && path[index] is not ('/' or '\\');

        private static bool IsAllowed([NotNullWhen(true)] string? url, string tlsScheme, string? plainScheme, CommonArguments.SchemePolicy policy)
        {
            if (url == null) return false;

            bool isTls = url.StartsWith(tlsScheme, StringComparison.OrdinalIgnoreCase);
            string? scheme = isTls ? tlsScheme : plainScheme;

            if (scheme == null || !url.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
                return false;

            if (!IsPlainAuthority(url.AsSpan(scheme.Length))
                || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
                || !TryGetAsciiHost(uri, out string host))
                return false;

            bool isLocalHost = IsLocalNetworkHost(host);

            if (!IsLocal(policy))
                return !isLocalHost;

            // With http and ws a port is reserved under any host name, with https and wss only under a local one
            return !IsReservedPort(uri.Port) || (isTls && !isLocalHost);
        }

        /// <summary>
        ///     Whether the address names only its host and port, without user info, escapes, backslashes and spaces.
        /// </summary>
        private static bool IsPlainAuthority(ReadOnlySpan<char> afterScheme)
        {
            int end = afterScheme.IndexOfAny('/', '?', '#');
            ReadOnlySpan<char> authority = end < 0 ? afterScheme : afterScheme.Slice(0, end);

            if (authority.IsEmpty) return false;

            foreach (char c in authority)
                if (c is '@' or '\\' or '%' || char.IsWhiteSpace(c) || char.IsControl(c))
                    return false;

            return true;
        }

        private static bool TryGetAsciiHost(Uri uri, out string host)
        {
            host = uri.Host.Trim('[', ']');

            foreach (char c in host)
            {
                if (c <= 127) continue;

                // Full-width and other compatibility characters turn into their ASCII counterparts here
                try { host = new IdnMapping().GetAscii(host); }
                catch (ArgumentException) { return false; }

                break;
            }

            host = host.TrimEnd('.');
            return host.Length > 0;
        }

        private static bool IsLocalNetworkHost(string host) =>
            host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(LOCALHOST_SUFFIX, StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out IPAddress? address) && IsLocalNetworkAddress(address));

        /// <summary>
        ///     Unspecified, loopback, private, carrier-shared and link-local ranges.
        /// </summary>
        private static bool IsLocalNetworkAddress(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();

            byte[] bytes = address.GetAddressBytes();

            if (address.AddressFamily == AddressFamily.InterNetworkV6)
                return (bytes[0] & 0xFE) == 0xFC // fc00::/7
                       || (bytes[0] == 0xFE && (bytes[1] & 0x80) == 0x80) // fe80::/10 and fec0::/10
                       || StartsWithZeros(bytes, 12); // ::, ::1 and ::a.b.c.d

            return bytes[0] switch
                   {
                       0 or 10 or 127 => true,
                       100 => (bytes[1] & 0xC0) == 64,
                       169 => bytes[1] == 254,
                       172 => (bytes[1] & 0xF0) == 16,
                       192 => bytes[1] == 168,
                       _ => false,
                   };
        }

        private static bool StartsWithZeros(byte[] bytes, int count)
        {
            for (var i = 0; i < count; i++)
                if (bytes[i] != 0)
                    return false;

            return true;
        }

        private static bool IsReservedPort(int port)
        {
            foreach ((int first, int last) in reservedPorts)
                if (port >= first && port <= last)
                    return true;

            return false;
        }
    }
}
