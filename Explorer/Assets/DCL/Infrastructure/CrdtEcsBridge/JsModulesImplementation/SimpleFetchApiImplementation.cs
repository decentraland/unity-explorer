using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Profiles;
using DCL.Utilities.Extensions;
using DCL.WebRequests;
using Microsoft.ClearScript;
using SceneRuntime.Apis.Modules.FetchApi;
using SceneRuntime.ScenePermissions;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using static CrdtEcsBridge.JsModulesImplementation.SimpleFetchAdHoc;

namespace CrdtEcsBridge.JsModulesImplementation
{
    public class SimpleFetchApiImplementation : ISimpleFetchApi
    {
        [SuppressMessage("ReSharper", "InconsistentNaming")]
        private enum RequestMethod
        {
            GET,
            POST,
            PUT,
            DELETE,
            PATCH,
            HEAD,
            INVALID,
        }

        private readonly SceneShortInfo sceneShortInfo;
        private readonly IJsApiPermissionsProvider permissionsProvider;
        private readonly IProfileRepository profileRepository;

        public SimpleFetchApiImplementation(SceneShortInfo sceneShortInfo, IJsApiPermissionsProvider permissionsProvider, IProfileRepository profileRepository)
        {
            this.sceneShortInfo = sceneShortInfo;
            this.permissionsProvider = permissionsProvider;
            this.profileRepository = profileRepository;
        }

        public void Dispose() { }

        public async UniTask<ISimpleFetchApi.Response> FetchAsync(
            string requestMethod,
            string url,
            object headers,
            bool hasBody,
            string body,
            string redirect,
            int timeout,
            IWebRequestController webController,
            CancellationToken ct,
            CommonArguments.SchemePolicy allowedSchemes
        )
        {
            if (!permissionsProvider.CanInvokeFetchAPI()) return default(ISimpleFetchApi.Response);

            try
            {
                bool isLocalFile = SceneUrlPolicy.AllowsLocalFile(url, allowedSchemes);

                if (!isLocalFile && !SceneUrlPolicy.AllowsWebRequest(url, allowedSchemes))
                    throw new Exception("Can't make a request to this address, please use a public https one, or a local server or file while previewing the scene from this machine. url=" + url);

                RequestMethod parsedRequestMethod = ParseRequestMethod(requestMethod);

                if (parsedRequestMethod == RequestMethod.INVALID)
                    throw new ArgumentException("Invalid request method.");

                if (isLocalFile)
                {
                    if (parsedRequestMethod != RequestMethod.GET)
                        throw new ArgumentException("A local file can be requested only with GET.");

                    // The address is already checked, and a file has no redirects to validate
                    allowedSchemes = CommonArguments.SchemePolicy.Any;
                }

                var commonArguments = new CommonArguments(URLAddress.FromString(url), RetryPolicy.HEADER_REQUIRED, timeout: timeout, allowedSchemes: allowedSchemes);
                WebRequestHeadersInfo webRequestHeaders = HeadersFromJsObject(headers);

                await UniTask.SwitchToMainThread();

                ISimpleFetchApi.Response response;

                switch (parsedRequestMethod)
                {
                    case RequestMethod.GET:
                        response = await webController.GetAsync<GenerateResponseOp<GenericGetRequest>, ISimpleFetchApi.Response>(commonArguments, new GenerateResponseOp<GenericGetRequest>(), ct, GetReportData(), webRequestHeaders);
                        break;
                    case RequestMethod.POST:
                        string postContentType = webRequestHeaders.HeaderContentType();
                        var postArguments = GenericPostArguments.Create(body, postContentType);
                        response = await webController.InterceptPostAsync(profileRepository, commonArguments, postArguments, ct, GetReportData(), webRequestHeaders);
                        break;
                    case RequestMethod.PUT:
                        string putContentType = webRequestHeaders.HeaderContentType();
                        var putArguments = GenericPostArguments.Create(body, putContentType);
                        response = await webController.PutAsync<GenerateResponseOp<GenericPutRequest>, ISimpleFetchApi.Response>(commonArguments, new GenerateResponseOp<GenericPutRequest>(), putArguments, ct, GetReportData(), webRequestHeaders);
                        break;
                    case RequestMethod.DELETE:
                        string deleteContentType = webRequestHeaders.HeaderContentType();
                        var deleteArguments = GenericPostArguments.Create(body, deleteContentType);
                        response = await webController.DeleteAsync<GenerateResponseOp<GenericDeleteRequest>, ISimpleFetchApi.Response>(commonArguments, new GenerateResponseOp<GenericDeleteRequest>(), deleteArguments, ct, GetReportData(), webRequestHeaders);
                        break;
                    case RequestMethod.PATCH:
                        string patchContentType = webRequestHeaders.HeaderContentType();
                        var patchArguments = GenericPostArguments.Create(body, patchContentType);
                        response = await webController.PatchAsync<GenerateResponseOp<GenericPatchRequest>, ISimpleFetchApi.Response>(commonArguments, new GenerateResponseOp<GenericPatchRequest>(), patchArguments, ct, GetReportData(), webRequestHeaders);
                        break;
                    case RequestMethod.HEAD: throw new NotImplementedException();
                    case RequestMethod.INVALID:
                    default: throw new ArgumentOutOfRangeException();
                }

                return response;
            }
            catch (UnityWebRequestException e)
            {
                return new ISimpleFetchApi.Response
                {
                    Ok = false,
                    Status = (int)e.ResponseCode,
                    StatusText = e.ResponseCode.ToString(),
                    Data = e.Text,
                    Headers = e.ResponseHeaders,
                };
            }
            catch (InvalidOperationException e) when (e is not ObjectDisposedException)
            {
                // The request was stopped before it was sent, or before it was repeated at the address of a redirect
                ReportHub.LogWarning(GetReportData(), $"Fetch rejected: {e.Message}");

                return new ISimpleFetchApi.Response
                {
                    Ok = false,
                    Status = 0,
                    StatusText = e.Message,
                    URL = url,
                    Data = string.Empty,
                    Type = "error",
                };
            }
        }

        private ReportData GetReportData() =>
            new (ReportCategory.SCENE_FETCH_REQUEST, sceneShortInfo: sceneShortInfo);

        private static WebRequestHeadersInfo HeadersFromJsObject(object headers)
        {
            var webRequestHeaders = new WebRequestHeadersInfo();

            if (headers is IScriptObject scriptObject)
            {
                IEnumerable<string> propertyNames = scriptObject.PropertyNames.EnsureNotNull();

                foreach (string name in propertyNames)
                {
                    var property = scriptObject.GetProperty(name).EnsureNotNull().ToString()!;
                    webRequestHeaders.Add(name, property);
                }
            }

            return webRequestHeaders;
        }

        private static RequestMethod ParseRequestMethod(string request) =>
            Enum.TryParse(request, true, out RequestMethod method) ? method : RequestMethod.INVALID;
    }
}
