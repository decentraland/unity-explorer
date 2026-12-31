using CommunicationData.URLHelpers;
using DCL.Diagnostics.Tests;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.RoomHubs;
using DCL.SkyBox;
using DCL.WebRequests;
using DCL.WebRequests.Tests;
using ECS;
using NSubstitute;
using NUnit.Framework;
using SceneRunner.Scene;
using SceneRuntime;
using SceneRuntime.Apis.Modules.Runtime;
using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CrdtEcsBridge.JsModulesImplementation.Tests
{
    public class RuntimeImplementationShould
    {
        private const string GATEWAYED_REALM = "https://gateway.decentraland.org/realm-provider-ea/main";
        private const string PUBLIC_REALM = "https://realm-provider-ea.decentraland.org/main";

        private ISceneData sceneData = null!;
        private RuntimeImplementation runtime = null!;
        private SkyboxSettingsAsset skyboxSettings = null!;

        [SetUp]
        public void SetUp()
        {
            sceneData = Substitute.For<ISceneData>();
            sceneData.SceneEntityDefinition.Returns(new SceneEntityDefinition());

            IIpfsRealm ipfsRealm = Substitute.For<IIpfsRealm>();
            ipfsRealm.CatalystBaseUrl.Returns(URLDomain.FromString(GATEWAYED_REALM));

            IRealmData realmData = Substitute.For<IRealmData>();
            realmData.Ipfs.Returns(ipfsRealm);
            realmData.PublicBaseUrl.Returns(URLDomain.FromString(PUBLIC_REALM));
            realmData.RealmName.Returns("main");

            skyboxSettings = ScriptableObject.CreateInstance<SkyboxSettingsAsset>();

            runtime = new RuntimeImplementation(
                Substitute.For<IJsOperations>(),
                sceneData,
                realmData,
                IWebRequestController.TEST,
                skyboxSettings,
                Substitute.For<IRoomHub>(),
                string.Empty);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(skyboxSettings);
        }

        [Test]
        public void ReportTheRealmsOwnOriginWhenItIsReachedThroughTheGateway()
        {
            // Act
            IRuntime.GetRealmResponse response = runtime.GetRealmAsync(CancellationToken.None).GetAwaiter().GetResult();

            // Assert
            Assert.AreEqual("https://realm-provider-ea.decentraland.org", response.realmInfo?.baseUrl);
        }

        [Test]
        public async Task ReadFilesOnlyFromAddressesAvailableToSceneContent()
        {
            // Arrange
            using var mockedReportScope = new MockedReportScope();
            using var reserved = new LocalHttpServer(static (_, response) => LocalHttpServer.Respond(response, "reserved"));
            var redirectUrl = $"{reserved.Url}/next";
            using var content = new LocalHttpServer((_, response) => LocalHttpServer.Redirect(response, 302, redirectUrl));
            SceneUrlPolicy.ReservePorts(reserved.Port, 1);

            // Act
            bool isFileRead = await TryReadFileAsync("file:///unused", CommonArguments.SchemePolicy.HttpOrHttps);
            bool isLocalServerRead = await TryReadFileAsync($"{content.Url}/file", CommonArguments.SchemePolicy.HttpsOnly);
            bool isRedirectRead = await TryReadFileAsync($"{content.Url}/redirect", CommonArguments.SchemePolicy.HttpOrHttps);

            // Assert
            Assert.That(isFileRead, Is.False);
            Assert.That(isLocalServerRead, Is.False);
            Assert.That(isRedirectRead, Is.False);
            Assert.That(content.Requests, Is.EqualTo(new[] { "GET /redirect" }));
            Assert.That(reserved.Requests, Is.Empty);
        }

        private async Task<bool> TryReadFileAsync(string url, CommonArguments.SchemePolicy contentPolicy)
        {
            const string FILE_NAME = "file";

            sceneData.ContentPolicy.Returns(contentPolicy);

            sceneData.TryGetContentUrl(FILE_NAME, out Arg.Any<URLAddress>())
                     .Returns(call =>
                      {
                          call[1] = URLAddress.FromString(url);
                          return true;
                      });

            try { await runtime.ReadFileAsync(FILE_NAME, CancellationToken.None); }
            catch (InvalidOperationException) { return false; }

            return true;
        }
    }
}
