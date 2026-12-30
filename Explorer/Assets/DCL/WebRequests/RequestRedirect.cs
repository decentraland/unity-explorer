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
        ///     Whether the method and the body are repeated at the new address
        /// </summary>
        private readonly bool repeatsBody;

        private RequestRedirect(string url, bool repeatsBody)
        {
            Url = url;
            this.repeatsBody = repeatsBody;
        }

        /// <summary>
        ///     Reads the redirect from a request that finished with <see cref="UnityWebRequest.redirectLimit" /> set to 0.
        /// </summary>
        public static bool TryRead(UnityWebRequest webRequest, out RequestRedirect redirect)
        {
            redirect = default(RequestRedirect);
            long code = webRequest.responseCode;

            if (code is not (300 or 301 or 302 or 303 or 307 or 308))
                return false;

            string? location = webRequest.GetResponseHeader("Location");

            if (string.IsNullOrEmpty(location) || !Uri.TryCreate(new Uri(webRequest.url), location, out Uri? target))
                return false;

            redirect = new RequestRedirect(target.AbsoluteUri, code is 300 or 307 or 308);
            return true;
        }

        /// <summary>
        ///     Points a request that is not sent yet at the new address.
        /// </summary>
        public void ApplyTo(UnityWebRequest webRequest)
        {
            webRequest.url = Url;

            if (repeatsBody || webRequest.method == UnityWebRequest.kHttpVerbHEAD)
                return;

            UploadHandler? body = webRequest.uploadHandler;
            webRequest.uploadHandler = null;
            body?.Dispose();
            webRequest.method = UnityWebRequest.kHttpVerbGET;
        }
    }
}
