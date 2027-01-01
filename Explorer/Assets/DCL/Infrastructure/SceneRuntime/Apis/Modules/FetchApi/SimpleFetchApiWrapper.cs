using Cysharp.Threading.Tasks;
using DCL.WebRequests;
using JetBrains.Annotations;
using Microsoft.ClearScript;
using System;
using System.Collections.Generic;
using System.Threading;

namespace SceneRuntime.Apis.Modules.FetchApi
{
    public class SimpleFetchApiWrapper : JsApiWrapper<ISimpleFetchApi>
    {
        private readonly IWebRequestController webController;
        private readonly CommonArguments.SchemePolicy allowedSchemes;

        public SimpleFetchApiWrapper(ISimpleFetchApi api, IWebRequestController webController, CancellationTokenSource disposeCts, CommonArguments.SchemePolicy allowedSchemes) : base(api, disposeCts)
        {
            this.webController = webController;
            this.allowedSchemes = allowedSchemes;
        }

        [PublicAPI("Used by StreamingAssets/Js/Modules/SimpleFetchApi.js")]
        public object Fetch(string requestMethod, string url, object headers, bool hasBody, string body,
            string redirect, int timeout)
        {
            return FetchAsync(disposeCts.Token).ToDisconnectedPromise(this);

            async UniTask<ResponseToJs> FetchAsync(CancellationToken ct)
            {
                ISimpleFetchApi.Response response = await api.FetchAsync(requestMethod, url, headers, hasBody, body, redirect, timeout, webController, ct, allowedSchemes);

                var headersToJs = new PropertyBag();

                if (response.Headers != null)
                    foreach (KeyValuePair<string, string> header in response.Headers)
                        headersToJs.Add(header.Key, header.Value);

                return new ResponseToJs
                {
                    data = response.Data,
                    headers = headersToJs,
                    ok = response.Ok,
                    redirected = response.Redirected,
                    status = response.Status,
                    statusText = response.StatusText,
                    type = response.Type,
                    url = response.URL,
                };
            }
        }

        [Serializable]
        [PublicAPI]
        public struct ResponseToJs
        {
            public bool ok;
            public bool redirected;
            public int status;
            public string statusText;
            public string url;
            public string data;
            public string type;
#pragma warning disable UAC1001 // ClearScript host object marshalled straight to V8; Unity serialization never sees this field.
            public PropertyBag headers;
#pragma warning restore UAC1001
        }
    }
}
