using CommunicationData.URLHelpers;
using Newtonsoft.Json;
using System;

namespace DCL.WebRequests
{
    public readonly struct CommonArguments
    {
        public enum SchemePolicy : byte
        {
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

        /// <summary>Apply the request's scheme restriction to its original and final URLs.</summary>
        public void ValidateUrl(string? url)
        {
            if (AllowedSchemes == SchemePolicy.Any) return;

            if (url == null
                || !(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                     || (AllowedSchemes == SchemePolicy.HttpOrHttps && url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
                || string.IsNullOrEmpty(uri.Host))
                throw new InvalidOperationException("The original request URL or final redirect target does not use a permitted web scheme.");
        }

        public TimeSpan TotalTimeout() =>
            Timeout == 0
                ? TimeSpan.MaxValue
                : TimeSpan.FromSeconds(Timeout);

        public override string ToString() =>
            $"CommonArguments: {URL} with retries {RetryPolicy} with timeout {Timeout}";
    }
}
