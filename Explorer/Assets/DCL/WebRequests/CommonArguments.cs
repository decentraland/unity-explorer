using CommunicationData.URLHelpers;
using Newtonsoft.Json;
using System;

namespace DCL.WebRequests
{
    public readonly struct CommonArguments
    {
        /// <summary>
        ///     Restricted requests are limited in both schemes and hosts, see <see cref="SceneUrlPolicy" />
        /// </summary>
        public enum SchemePolicy : byte
        {
            /// <summary>
            ///     No restriction, for the requests the client makes on its own
            /// </summary>
            Any,
            HttpsOnly,
            HttpOrHttps,
        }

        /// <summary>
        ///     No timeout
        /// </summary>
        public const int DEFAULT_TIMEOUT = 0;

        /// <summary>
        ///     It's an input original URL which can be transformed further in Web Requests - related systems
        /// </summary>
        public readonly URLAddress URL;

        public readonly int Timeout;
        public readonly RetryPolicy RetryPolicy;
        public readonly SchemePolicy AllowedSchemes;

        [JsonConstructor]
        public CommonArguments(URLAddress url, RetryPolicy? retryPolicy = null, int timeout = DEFAULT_TIMEOUT, SchemePolicy allowedSchemes = SchemePolicy.Any)
        {
            URL = url;
            Timeout = timeout;
            RetryPolicy = retryPolicy ?? RetryPolicy.DEFAULT;
            AllowedSchemes = allowedSchemes;
            ValidateUrl(url.Value);
        }

        public static implicit operator CommonArguments(URLAddress url) =>
            new (url);

        public static implicit operator CommonArguments(string url) =>
            new (URLAddress.FromString(url));

        /// <summary>Apply the request's restriction to its original URL and to every address it is redirected to.</summary>
        public void ValidateUrl(string? url)
        {
            if (AllowedSchemes == SchemePolicy.Any || SceneUrlPolicy.AllowsWebRequest(url, AllowedSchemes)) return;

            throw new InvalidOperationException("The original request URL or a redirect target does not use a permitted web scheme or host.");
        }

        public CommonArguments RestrictedTo(SchemePolicy allowedSchemes) =>
            new (URL, RetryPolicy, Timeout, allowedSchemes);

        public TimeSpan TotalTimeout() =>
            Timeout == 0
                ? TimeSpan.MaxValue
                : TimeSpan.FromSeconds(Timeout);

        public override string ToString() =>
            $"CommonArguments: {URL} with retries {RetryPolicy} with timeout {Timeout}";
    }
}
