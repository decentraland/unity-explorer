using CommunicationData.URLHelpers;
using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Web3.Chains;
using DCL.Web3.Identities;
using DCL.WebRequests;
using ECS;
using JetBrains.Annotations;
using Newtonsoft.Json;
using SceneRunner.Scene;
using SceneRuntime.Apis.Modules.SignedFetch.Messages;
using SceneRuntime.ScenePermissions;
using System;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Security.Cryptography;
using UnityEngine;
using Utility.Times;

namespace SceneRuntime.Apis.Modules.SignedFetch
{
    public class SignedFetchWrap : JsApiWrapper
    {
        private readonly IWebRequestController webController;
        private readonly string decentralandEnvironment;
        private readonly ISceneData sceneData;
        private readonly IRealmData realmData;
        private readonly IWeb3IdentityCache identityCache;
        private readonly IJsApiPermissionsProvider permissionsProvider;

        public SignedFetchWrap(
            IWebRequestController webController,
            DecentralandEnvironment environment,
            ISceneData sceneData,
            IRealmData realmData,
            IWeb3IdentityCache identityCache,
            IJsApiPermissionsProvider permissionsProvider,
            CancellationTokenSource disposeCts)
            : base(disposeCts)
        {
            this.webController = webController;
            this.decentralandEnvironment = environment.ToString().ToLower();
            this.sceneData = sceneData;
            this.realmData = realmData;
            this.identityCache = identityCache;
            this.permissionsProvider = permissionsProvider;
        }

        [UsedImplicitly]
        public object GetSignedHeaders(string url, string body, string headers, string method)
        {
            EnsureFetchPermission();

            Dictionary<string, string>? deserializedHeaders = JsonConvert.DeserializeObject<Dictionary<string, string>>(headers);

            string response = GetSignedHeaders(new SignedFetchRequest
            {
                url = url,
                init = new FlatFetchInit
                {
                    body = body,
                    headers = deserializedHeaders ?? new Dictionary<string, string>(),
                    method = string.IsNullOrEmpty(method) ? "get" : method,
                },
            });

            return response;
        }

        private string GetSignedHeaders(SignedFetchRequest request)
        {
            if (!Uri.TryCreate(request.url, UriKind.Absolute, out Uri? uri)
                || string.IsNullOrEmpty(uri.Host)
                || !(uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == "wss"
                     || (realmData.IsLocalSceneDevelopment && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == "ws"))))
            {
                ReportHub.LogWarning(GetReportData(), "Signed headers rejected: the URL scheme is not permitted.");
                throw new InvalidOperationException("Cannot sign headers for this URL scheme.");
            }

            string? method = request.init?.method?.ToLower();
            ulong unixTimestamp = DateTime.UtcNow.UnixTimeAsMilliseconds();
            string? hashBody = null;

            if (request.init != null)
                if (!string.IsNullOrEmpty(request.init.body))
                    hashBody = sha256_hash(request.init.body);

            string signatureMetadata = CreateSignatureMetadata(hashBody);

            Dictionary<string, string> headers = new WebRequestHeadersInfo(request.init?.headers)
                                                .WithSign(signatureMetadata, unixTimestamp)
                                                .AsMutableDictionary();

            var signInfo = WebRequestSignInfo.NewFromRaw(
                signatureMetadata,
                request.url,
                unixTimestamp,
                method ?? string.Empty
            );

            using AuthChain authChain = identityCache.EnsuredIdentity().Sign(signInfo.StringToSign);
            var authChainIndex = 0;

            foreach (AuthLink link in authChain)
            {
                headers[$"x-identity-auth-chain-{authChainIndex}"] = link.ToJson();
                authChainIndex++;
            }

            return JsonConvert.SerializeObject(headers);
        }

        //IMPORTANT: Validate that the correct SignatureMetadata is created if this method is altered
        [UsedImplicitly]
        public object SignedFetch(string url, string body, string headers, string method)
        {
            EnsureFetchPermission();

            Dictionary<string, string>? deserializedHeaders = JsonConvert.DeserializeObject<Dictionary<string, string>>(headers);

            return SignedFetch(new SignedFetchRequest
            {
                url = url,
                init = new FlatFetchInit
                {
                    body = body,
                    headers = deserializedHeaders ?? new Dictionary<string, string>(),
                    method = string.IsNullOrEmpty(method) ? "get" : method,
                },
            });
        }

        private void EnsureFetchPermission()
        {
            if (!permissionsProvider.CanInvokeFetchAPI())
                throw new InvalidOperationException("Signed fetch requires the USE_FETCH permission.");
        }

        private static string sha256_hash(string value)
        {
            var sb = new StringBuilder();

            using (var hash = SHA256.Create())
            {
                Encoding enc = Encoding.UTF8;
                byte[] result = hash.ComputeHash(enc.GetBytes(value));

                foreach (byte b in result)
                    sb.Append(b.ToString("x2"));
            }

            return sb.ToString();
        }

        private object SignedFetch(SignedFetchRequest request)
        {
            CommonArguments.SchemePolicy policy = realmData.IsLocalSceneDevelopment
                ? CommonArguments.SchemePolicy.HttpOrHttps
                : CommonArguments.SchemePolicy.HttpsOnly;
            CommonArguments arguments;

            try { arguments = new CommonArguments(URLAddress.FromString(request.url), allowedSchemes: policy); }
            catch (InvalidOperationException e)
            {
                ReportHub.LogWarning(GetReportData(), $"Signed fetch rejected: {e.Message}");
                throw;
            }

            ReportHub.Log(ReportCategory.SCENE_FETCH_REQUEST, $"Signed request received {request}");

            string? method = request.init?.method?.ToLower();
            ulong unixTimestamp = DateTime.UtcNow.UnixTimeAsMilliseconds();
            string? hashBody = null;

            if (request.init != null)
                if (!string.IsNullOrEmpty(request.init.body))
                    hashBody = sha256_hash(request.init.body);

            string signatureMetadata = CreateSignatureMetadata(hashBody);

            WebRequestHeadersInfo headers = new WebRequestHeadersInfo(request.init?.headers)
               .WithSign(signatureMetadata, unixTimestamp);

            var signInfo = WebRequestSignInfo.NewFromRaw(
                signatureMetadata,
                request.url,
                unixTimestamp,
                method ?? string.Empty
            );

            // Read before the main-thread hop: disposeCts can be disposed while the request is still hopping
            CancellationToken token = disposeCts.Token;

            async UniTask<FlatFetchResponse> ExecuteRequestAsync()
            {
                await UniTask.SwitchToMainThread();

                try
                {
                    FlatFetchResponse response;

                    switch (method)
                    {
                        case null:
                            response = await webController.SignedFetchPostAsync<FlatFetchResponse<GenericPostRequest>, FlatFetchResponse>(
                                arguments,
                                new FlatFetchResponse<GenericPostRequest>(),
                                signatureMetadata,
                                GetReportData(),
                                token);

                            break;
                        case "post":
                            response = await webController.PostAsync<FlatFetchResponse<GenericPostRequest>, FlatFetchResponse>(
                                arguments,
                                new FlatFetchResponse<GenericPostRequest>(),
                                GenericPostArguments.CreateJsonOrDefault(request.init?.body),
                                token,
                                headersInfo: headers,
                                signInfo: signInfo,
                                reportCategory: GetReportData());

                            break;
                        case "get":
                            response = await webController.GetAsync<FlatFetchResponse<GenericGetRequest>, FlatFetchResponse>(
                                arguments,
                                new FlatFetchResponse<GenericGetRequest>(),
                                token,
                                headersInfo: headers,
                                signInfo: signInfo,
                                reportData: GetReportData());

                            break;
                        case "put":
                            response = await webController.PutAsync<FlatFetchResponse<GenericPutRequest>, FlatFetchResponse>(
                                arguments,
                                new FlatFetchResponse<GenericPutRequest>(),
                                GenericPostArguments.CreateJsonOrDefault(request.init?.body),
                                token,
                                headersInfo: headers,
                                signInfo: signInfo,
                                reportCategory: GetReportData());

                            break;
                        case "delete":
                            response = await webController.DeleteAsync<FlatFetchResponse<GenericDeleteRequest>, FlatFetchResponse>(
                                arguments,
                                new FlatFetchResponse<GenericDeleteRequest>(),
                                GenericPostArguments.CreateJsonOrDefault(request.init?.body),
                                token,
                                headersInfo: headers,
                                signInfo: signInfo,
                                reportCategory: GetReportData());

                            break;
                        default: throw new Exception($"Method {method} is not supported for signed fetch");
                    }

                    return response;
                }
                catch (UnityWebRequestException e)
                {
                    if (e.ResponseHeaders != null
                        && e.ResponseHeaders.TryGetValue("Content-type", out string? contentType)
                        && contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
                    {
                        FlatFetchError flatFetchError = JsonConvert.DeserializeObject<FlatFetchError>(e.Text);

                        return new FlatFetchResponse(false, e.ResponseCode, e.ResponseCode.ToString(), flatFetchError.error,
                            e.ResponseHeaders);
                    }

                    return new FlatFetchResponse(false, e.ResponseCode, e.ResponseCode.ToString(), e.Error,
                        e.ResponseHeaders);
                }
                catch (OperationCanceledException)
                {
                    // If we are disposing we don't want to throw an exception into oblivion.
                    // We cannot rethrow as a response to javascript, so we return a dummy response.
                    // Code on JS is likely to be stopped execution either way.
                    return FlatFetchResponse.Cancelled;
                }
                catch (InvalidOperationException e)
                {
                    ReportHub.LogWarning(GetReportData(), $"Signed fetch rejected: {e.Message}");
                    throw;
                }
                catch (Exception e)
                {
                    ReportHub.LogException(e, new ReportData(ReportCategory.SCENE_FETCH_REQUEST));
                    throw;
                }
            }

            return ExecuteRequestAsync().ToDisconnectedPromise(this);
        }

        private ReportData GetReportData() =>
            new (ReportCategory.SCENE_FETCH_REQUEST, sceneShortInfo: sceneData.SceneShortInfo);

        internal string CreateSignatureMetadata(string? hashPayload)
        {
            Vector2Int parcel = sceneData.SceneEntityDefinition.metadata.scene.DecodedBase;

            var metadata = new SignatureMetadata
            {
                sceneId = sceneData.SceneEntityDefinition.id!,
                parcel = $"{parcel.x},{parcel.y}",
                tld = decentralandEnvironment,
                network = "mainnet",
                isGuest = identityCache.IsGuest(),
                signer = "decentraland-kernel-scene",

                // It is used for external servers to verify that the user is currently valid for that realm
                // For example the hostname can be used to form a request to: https://{hostname}/comms/peers to check the user is currently on that parcel
                realm = new SignatureMetadata.Realm
                {
                    hostname = realmData.Hostname,
                    protocol = realmData.Protocol,
                    serverName = realmData.RealmName,
                },
                hashPayload = hashPayload,
            };

            return JsonUtility.ToJson(metadata);
        }

        // Wire format serialized with JsonUtility: field names must match the JSON keys.
        // ReSharper disable InconsistentNaming
        [Serializable]
        internal struct SignatureMetadata
        {
            public string sceneId;
            public string parcel;

            // TODO: deprecated? https://github.com/decentraland/unity-renderer/blob/f782a1245d8737db2eeaad1939f3fbc17749f4f1/browser-interface/packages/shared/apis/host/SignedFetch.ts#L39
            public string tld;
            public string network;
            public bool isGuest;
            public Realm realm;
            public string signer;
            public string? hashPayload;

            [Serializable]
            public struct Realm
            {
                public string hostname;
                public string protocol;
                public string serverName;
            }
        }

        // ReSharper restore InconsistentNaming
    }
}
