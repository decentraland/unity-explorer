using System;
using UnityEngine.Networking;

namespace DCL.WebRequests
{
    /// <summary>
    ///     The next address of a request that was answered with a redirect.
    /// </summary>
    public readonly struct RequestRedirect
    {
        /// <summary>
        ///     The default limit of <see cref="UnityWebRequest.redirectLimit" />
        /// </summary>
        public const int MAX_COUNT = 32;

        public readonly string Url;

        /// <summary>
        ///     Whether the scheme, host and port have been the same since the original address.
        /// </summary>
        public readonly bool IsSameOrigin;

        private readonly bool isGet;

        private RequestRedirect(string url, bool isSameOrigin, bool isGet)
        {
            Url = url;
            IsSameOrigin = isSameOrigin;
            this.isGet = isGet;
        }

        public static bool IsRedirectCode(long code) =>
            code is 300 or 301 or 302 or 303 or 307 or 308;

        /// <summary>
        ///     Reads the redirect from a request that finished with <see cref="UnityWebRequest.redirectLimit" /> set to 0.
        /// </summary>
        /// <param name="previous">The redirect that led to <paramref name="webRequest" />, or null when it was sent to the original address</param>
        public static bool TryRead(UnityWebRequest webRequest, RequestRedirect? previous, out RequestRedirect redirect)
        {
            redirect = default(RequestRedirect);
            long code = webRequest.responseCode;

            if (!IsRedirectCode(code))
                return false;

            string? location = webRequest.GetResponseHeader("Location");
            var current = new Uri(webRequest.url);

            if (string.IsNullOrEmpty(location) || !Uri.TryCreate(current, location, out Uri? target))
                return false;

            bool isSameOrigin = (previous?.IsSameOrigin ?? true)
                                && Uri.Compare(current, target, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

            string method = webRequest.method;
            redirect = new RequestRedirect(target.AbsoluteUri, isSameOrigin, method == UnityWebRequest.kHttpVerbGET || TurnsIntoGet(code, method));
            return true;
        }

        /// <summary>
        ///     Points a request that is not sent yet at the new address.
        /// </summary>
        public void ApplyTo(UnityWebRequest webRequest)
        {
            webRequest.url = Url;

            if (!isGet || webRequest.method == UnityWebRequest.kHttpVerbGET)
                return;

            UploadHandler? body = webRequest.uploadHandler;
            webRequest.uploadHandler = null;
            body?.Dispose();
            webRequest.method = UnityWebRequest.kHttpVerbGET;
        }

        /// <summary>
        ///     The rules of the fetch standard: in other cases the method and the body are repeated at the new address.
        /// </summary>
        private static bool TurnsIntoGet(long code, string method) =>
            code switch
            {
                301 or 302 => method == UnityWebRequest.kHttpVerbPOST,
                303 => method != UnityWebRequest.kHttpVerbHEAD,
                _ => false,
            };
    }
}
