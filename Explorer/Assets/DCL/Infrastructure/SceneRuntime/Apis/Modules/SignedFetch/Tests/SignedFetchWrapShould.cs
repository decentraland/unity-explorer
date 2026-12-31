using DCL.Diagnostics;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Web3.Chains;
using DCL.Web3.Identities;
using DCL.WebRequests;
using DCL.WebRequests.RequestsHub;
using ECS;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;
using SceneRuntime.Apis.Modules.SignedFetch.Messages;
using SceneRuntime.ScenePermissions;
using SceneRunner.Scene;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.TestTools;

namespace SceneRuntime.Apis.Modules.SignedFetch.Tests
{
    public class SignedFetchWrapShould
    {
        /// <summary>
        ///     Player loop ticks granted to a dispatched request to resume after the main thread is released.
        /// </summary>
        private const int MAX_CONTINUATION_TICKS = 10;

        private IWebRequestController webController = null!;
        private ISceneData sceneData = null!;
        private IRealmData realmData = null!;
        private IWeb3IdentityCache identityCache = null!;
        private CancellationTokenSource disposeCts = null!;
        private SignedFetchWrap signedFetchWrap = null!;

        private Vector2Int sceneBase;
        private string sceneID = null!;

        private string realmName = null!;
        private string realmHostname = null!;
        private string realmProtocol = null!;


        [SetUp]
        public void SetUp()
        {
            webController = Substitute.For<IWebRequestController>();
            sceneData = Substitute.For<ISceneData>();
            realmData = Substitute.For<IRealmData>();
            identityCache = Substitute.For<IWeb3IdentityCache>();
            disposeCts = new CancellationTokenSource();

            sceneBase = new Vector2Int(10, 20);
            sceneID = "test-scene-id";
            realmName = "test-realm";
            realmHostname = "test-realm-host";
            realmProtocol = "test-realm-protocol";
            // Setup scene data
            var sceneMetadata = new SceneMetadata
            {
                scene = new SceneMetadataScene
                {
                    DecodedBase = sceneBase,
                }
            };

            var sceneEntityDefinition = new SceneEntityDefinition(sceneID, sceneMetadata);
            sceneData.SceneEntityDefinition.Returns(sceneEntityDefinition);
            sceneData.SceneShortInfo.Returns(new SceneShortInfo(sceneBase, sceneID));

            // Setup realm data
            realmData.Hostname.Returns(realmHostname);
            realmData.Protocol.Returns(realmProtocol);
            realmData.RealmName.Returns(realmName);

            // Setup identity cache with a mock identity
            var mockIdentity = Substitute.For<IWeb3Identity>();
            // Return a new AuthChain with a signer link each time Sign is called
            mockIdentity.Sign(Arg.Any<string>()).Returns(_ =>
            {
                var authChain = AuthChain.Create();
                authChain.SetSigner("0x1234567890123456789012345678901234567890");
                return authChain;
            });
            identityCache.Identity.Returns(mockIdentity);
            identityCache.ClearReceivedCalls();

            signedFetchWrap = CreateWrapper(new RestrictedJsApiPermissionsProvider(new[] { ScenePermissionNames.USE_FETCH }));
        }

        private SignedFetchWrap CreateWrapper(IJsApiPermissionsProvider permissionsProvider) =>
            new (webController, DecentralandEnvironment.Org, sceneData, realmData, identityCache, permissionsProvider, disposeCts);

        [TearDown]
        public void TearDown()
        {
            disposeCts.Dispose();
        }

        [Test]
        public void ReturnEmptyHeadersWhenNoneWereReceived()
        {
            var response = new FlatFetchResponse(false, 0, "0", string.Empty, headers: null);

            Assert.That(response.headers, Is.Empty);
        }

        [Test]
        public void RejectSignedFetchWithoutFetchPermission()
        {
            // Arrange
            SignedFetchWrap restricted = CreateWrapper(new RestrictedJsApiPermissionsProvider(Array.Empty<string>()));
            LogAssert.Expect(LogType.Error, "Fetch API: permission denied");

            // Act
            Assert.Throws<InvalidOperationException>(() => restricted.SignedFetch("https://example.invalid", "", "{}", "get"));

            // Assert
            Assert.That(identityCache.ReceivedCalls(), Is.Empty);
            Assert.That(webController.ReceivedCalls(), Is.Empty);
        }

        [TestCase("https://example.invalid", ScenePermissionNames.USE_WEBSOCKET)]
        [TestCase("wss://example.invalid", ScenePermissionNames.USE_WEBSOCKET)]
        [TestCase("https://example.invalid", "use_fetch")]
        public void RejectSignedHeadersWithoutFetchPermission(string url, string permission)
        {
            // Arrange
            SignedFetchWrap restricted = CreateWrapper(new RestrictedJsApiPermissionsProvider(new[] { permission }));
            LogAssert.Expect(LogType.Error, "Fetch API: permission denied");

            // Act
            Assert.Throws<InvalidOperationException>(() => restricted.GetSignedHeaders(url, "", "{}", "get"));

            // Assert
            Assert.That(identityCache.ReceivedCalls(), Is.Empty);
            Assert.That(webController.ReceivedCalls(), Is.Empty);
        }

        [TestCase("http://example.invalid", "get")]
        [TestCase("file:///unused", "post")]
        [TestCase("other://example.invalid", "put")]
        [TestCase("relative", "delete")]
        [TestCase("wss://example.invalid", "get")]
        [TestCase("https://", "get")]
        [TestCase("", "get")]
        public void RejectNonHttpsBeforeDispatch(string url, string method)
        {
            // Arrange
            realmData.IsLocalSceneDevelopment.Returns(false);

            // Act
            Assert.Throws<InvalidOperationException>(() => signedFetchWrap.SignedFetch(url, "", "{}", method));

            // Assert
            Assert.That(webController.ReceivedCalls(), Is.Empty);
            Assert.That(identityCache.ReceivedCalls(), Is.Empty);
        }

        [TestCase("other://example.invalid", false)]
        [TestCase("other://example.invalid", true)]
        [TestCase("http://example.invalid", false)]
        [TestCase("Http://example.invalid", false)]
        [TestCase("ws://example.invalid", false)]
        public void RejectDisallowedUrlsBeforeSigningHeaders(string url, bool local)
        {
            // Arrange
            realmData.IsLocalSceneDevelopment.Returns(local);

            // Act
            Assert.Throws<InvalidOperationException>(() => signedFetchWrap.GetSignedHeaders(url, "", "{}", "get"));

            // Assert
            Assert.That(identityCache.ReceivedCalls(), Is.Empty);
        }

        [TestCase("https://example.com/api", false)]
        [TestCase("Https://example.invalid", false)]
        [TestCase("wss://example.invalid", false)]
        [TestCase("http://example.invalid", true)]
        [TestCase("ws://example.invalid", true)]
        public void UseCorrectMetadataWhenInvokingGetSignedHeaders(string url, bool local)
        {
            // Arrange
            realmData.IsLocalSceneDevelopment.Returns(local);
            string body = "";
            string headers = "{}";
            string method = "GET";

            // Act
            string? result = signedFetchWrap.GetSignedHeaders(url, body, headers, method) as string;

            // Assert
            Assert.IsNotNull(result, "GetSignedHeaders should return a non-null result");

            // Parse the returned headers JSON
            Dictionary<string, string>? headersDict = JsonConvert.DeserializeObject<Dictionary<string, string>>(result!);
            Assert.IsNotNull(headersDict, "Headers should be deserializable");

            // Extract the signature metadata from headers
            Assert.IsTrue(headersDict!.ContainsKey("x-identity-metadata"), "Headers should contain x-identity-metadata");
            Assert.That(headersDict, Does.ContainKey("x-identity-auth-chain-0"));
            string signatureMetadataJson = headersDict["x-identity-metadata"];

            // Parse the signature metadata JSON
            SignedFetchWrap.SignatureMetadata metadata = JsonUtility.FromJson<SignedFetchWrap.SignatureMetadata>(signatureMetadataJson);
            Assert.IsNotNull(metadata, "Signature metadata should be deserializable");

            DoAssertions(metadata);


        }

        [Test]
        public void DispatchWithSceneSchemePolicy([Values("get", "post", "put", "delete")] string method, [Values(false, true)] bool local)
        {
            // Arrange
            realmData.IsLocalSceneDevelopment.Returns(local);
            webController.RequestHub.Returns(Substitute.For<IRequestHub>());
            string url = local ? "http://example.invalid" : "https://example.invalid";
            CommonArguments.SchemePolicy expected = local ? CommonArguments.SchemePolicy.HttpOrHttps : CommonArguments.SchemePolicy.HttpsOnly;

            // Act
            try { signedFetchWrap.SignedFetch(url, "", "{}", method); }
            catch (ArgumentNullException)
            {
                // EditMode has no script engine to create the promise after dispatch.
            }

            // Assert
            switch (method)
            {
                case "get": AssertDispatched<GenericGetRequest, GenericGetArguments>(); break;
                case "post": AssertDispatched<GenericPostRequest, GenericPostArguments>(); break;
                case "put": AssertDispatched<GenericPutRequest, GenericPostArguments>(); break;
                case "delete": AssertDispatched<GenericDeleteRequest, GenericPostArguments>(); break;
                default: Assert.Fail($"Unexpected method {method}"); break;
            }

            void AssertDispatched<TRequest, TArgs>() where TRequest: struct, ITypedWebRequest where TArgs: struct
            {
                _ = webController.Received(1).SendAsync<TRequest, TArgs, FlatFetchResponse<TRequest>, FlatFetchResponse>(
                    Arg.Is<RequestEnvelope<TRequest, TArgs>>(e => e.signInfo.HasValue
                                                               && e.CommonArguments.AllowedSchemes == expected
                                                               && e.CommonArguments.URL.Value == url),
                    Arg.Any<FlatFetchResponse<TRequest>>());
            }
        }

        private void DoAssertions(SignedFetchWrap.SignatureMetadata metadata)
        {
            // Assert the signer is always "decentraland-kernel-scene"
            Assert.AreEqual(
                "decentraland-kernel-scene",
                metadata.signer,
                "CreateSignatureMetadata must always use 'decentraland-kernel-scene' as the signer. This is critical for security and must not be changed."
            );

            // Assert the parcel has the correct coords
            Assert.AreEqual(
                $"{sceneBase.x},{sceneBase.y}",
                metadata.parcel,
                "CreateSignatureMetadata must always have the scene base in the metadata. This is critical for security and must not be changed."
            );

            // Assert the parcel has the correct Scene Base
            Assert.AreEqual(
                sceneID,
                metadata.sceneId,
                "CreateSignatureMetadata must always have the scene ID in the metadata. This is critical for security and must not be changed."
            );

            // Assert the realm name is the correct one has the correct Scene Base
            Assert.AreEqual(
                realmHostname,
                metadata.realm.hostname,
                "CreateSignatureMetadata must always have the realm hostname in the metadata. This is critical for security and must not be changed."
            );

            Assert.AreEqual(
                realmProtocol,
                metadata.realm.protocol,
                "CreateSignatureMetadata must always have the realm protocol in the metadata. This is critical for security and must not be changed."
            );

            Assert.AreEqual(
                realmName,
                metadata.realm.serverName,
                "CreateSignatureMetadata must always have the realm server Name in the metadata. This is critical for security and must not be changed."
            );
        }

        [Test]
        public void UseCorrectMetadataWhenInvokingCreatingSignatureMetadata()
        {
            // Arrange - Test CreateSignatureMetadata directly (now internal for testing)
            string? hashPayload = null;

            // Act
            string signatureMetadataJson = signedFetchWrap.CreateSignatureMetadata(hashPayload);

            // Assert
            Assert.IsNotNull(signatureMetadataJson, "CreateSignatureMetadata should return a non-null result");

            // Parse the signature metadata JSON
            SignedFetchWrap.SignatureMetadata metadata = JsonUtility.FromJson<SignedFetchWrap.SignatureMetadata>(signatureMetadataJson);
            Assert.IsNotNull(metadata, "Signature metadata should be deserializable");

            DoAssertions(metadata);
        }

        /// <summary>
        ///     Regression: reading <c>disposeCts.Token</c> after the main-thread hop raced runtime disposal and dropped the request.
        /// </summary>
        [UnityTest]
        public IEnumerator DispatchRequestWithTokenCapturedBeforeMainThreadHop()
        {
            SignedFetchWrap scene = CreateWrapper(new AllowEverythingJsApiPermissionsProvider());
            string url = "https://example.com/api";
            string body = "";
            string headers = "{}";
            string method = "get";

            CancellationToken tokenBeforeDisposal = disposeCts.Token;
            CancellationToken dispatchedToken = default;
            var dispatched = false;

            webController.RequestHub.Returns(Substitute.For<IRequestHub>());

            webController.When(controller =>
                            controller.SendAsync<GenericGetRequest, GenericGetArguments, FlatFetchResponse<GenericGetRequest>, FlatFetchResponse>(
                                Arg.Any<RequestEnvelope<GenericGetRequest, GenericGetArguments>>(),
                                Arg.Any<FlatFetchResponse<GenericGetRequest>>(),
                                Arg.Any<long>(),
                                Arg.Any<IProgress<float>>()))
                         .Do(callInfo =>
                          {
                              dispatchedToken = callInfo.Arg<RequestEnvelope<GenericGetRequest, GenericGetArguments>>().Ct;
                              dispatched = true;
                          });

            Exception? dispatchFailure = null;

            // Join() parks the main thread for the whole dispatch, so disposal always lands before the hop resumes
            var sceneThread = new Thread(() =>
            {
                try { scene.SignedFetch(url, body, headers, method); }
                catch (ArgumentNullException)
                {
                    // No script engine in EditMode to build the returned promise; the request is already dispatched by then
                }
                catch (Exception e) { dispatchFailure = e; }

                disposeCts.Dispose();
            });

            sceneThread.Start();
            sceneThread.Join();

            for (var i = 0; i < MAX_CONTINUATION_TICKS && !dispatched; i++)
                yield return null;

            Assert.IsNull(dispatchFailure, $"Dispatching the request threw {dispatchFailure}");
            Assert.IsTrue(dispatched, "The request never reached the web request controller.");
            Assert.AreEqual(tokenBeforeDisposal, dispatchedToken, "The request must carry the token read before the source was disposed.");
        }
    }
}

