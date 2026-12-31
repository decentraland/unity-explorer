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

        private readonly long code;

        private RequestRedirect(string url, long code)
        {
            Url = url;
            this.code = code;
        }

        public static bool IsRedirectCode(long code) =>
            code is 300 or 301 or 302 or 303 or 307 or 308;

        /// <summary>
        ///     Reads the redirect from a request that finished with <see cref="UnityWebRequest.redirectLimit" /> set to 0.
        /// </summary>
        public static bool TryRead(UnityWebRequest webRequest, out RequestRedirect redirect)
        {
            redirect = default(RequestRedirect);
            long code = webRequest.responseCode;

            if (!IsRedirectCode(code))
                return false;

            string? location = webRequest.GetResponseHeader("Location");

            if (string.IsNullOrEmpty(location) || !Uri.TryCreate(new Uri(webRequest.url), location, out Uri? target))
                return false;

            redirect = new RequestRedirect(target.AbsoluteUri, code);
            return true;
        }

        /// <summary>
        ///     Points a request that is not sent yet at the new address.
        /// </summary>
        public void ApplyTo(UnityWebRequest webRequest)
        {
            webRequest.url = Url;

            if (!TurnsIntoGet(webRequest.method))
                return;

            UploadHandler? body = webRequest.uploadHandler;
            webRequest.uploadHandler = null;
            body?.Dispose();
            webRequest.method = UnityWebRequest.kHttpVerbGET;
        }

        /// <summary>
        ///     The rules of the fetch standard: in other cases the method and the body are repeated at the new address.
        /// </summary>
        private bool TurnsIntoGet(string method) =>
            code switch
            {
                301 or 302 => method == UnityWebRequest.kHttpVerbPOST,
                303 => method != UnityWebRequest.kHttpVerbHEAD,
                _ => false,
            };
    }
}
