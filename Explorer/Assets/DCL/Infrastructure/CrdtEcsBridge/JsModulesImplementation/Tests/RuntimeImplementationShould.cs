using CommunicationData.URLHelpers;
using DCL.Ipfs;
using DCL.Multiplayer.Connections.RoomHubs;
using DCL.SkyBox;
using DCL.WebRequests;
using ECS;
using NSubstitute;
using NUnit.Framework;
using SceneRunner.Scene;
using SceneRuntime;
using SceneRuntime.Apis.Modules.Runtime;
using System.Threading;
using UnityEngine;

namespace CrdtEcsBridge.JsModulesImplementation.Tests
{
    public class RuntimeImplementationShould
    {
        private const string GATEWAYED_REALM = "https://gateway.decentraland.org/realm-provider-ea/main";
        private const string PUBLIC_REALM = "https://realm-provider-ea.decentraland.org/main";

        private RuntimeImplementation runtime = null!;
        private SkyboxSettingsAsset skyboxSettings = null!;

        [SetUp]
        public void SetUp()
        {
            ISceneData sceneData = Substitute.For<ISceneData>();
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
    }
}
