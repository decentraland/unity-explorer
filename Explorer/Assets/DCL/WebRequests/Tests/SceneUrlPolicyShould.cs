using CommunicationData.URLHelpers;
using DCL.Ipfs;
using ECS;
using NSubstitute;
using NUnit.Framework;
using System;

namespace DCL.WebRequests.Tests
{
    public class SceneUrlPolicyShould
    {
        private const string LOCAL_REALM = "http://127.0.0.1:8000";
        private const string LOCAL_CONTENT = "http://127.0.0.1:8000/content/contents/";
        private const string REMOTE_REALM = "https://realm.example.com/main";
        private const string REMOTE_CONTENT = "https://realm.example.com/content/contents/";

        [Test]
        public void RefuseNonWebSchemesUnderAnyRules(
            [Values(null, "", " ", "relative/path.png", "//example.com/path", "file:///C:/unused.txt", "FILE:///unused", "file://localhost/unused",
                "\\\\example.com\\share", "C:/unused.txt", "ftp://example.com", "data:text/plain,unused", "blob:https://example.com/unused", "decentraland://unused",
                " https://example.com", "https:/example.com", "https:example.com", "https://", "https:///path", "wss://", "http://")]
            string? url,
            [Values] CommonArguments.SchemePolicy policy)
        {
            Assert.That(SceneUrlPolicy.AllowsWebRequest(url, policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebSocket(url, policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsExternalLink(url, policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsImage(url, policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsContentBase(url, policy), Is.False);
        }

        [TestCase("http://example.com/a.png", CommonArguments.SchemePolicy.HttpsOnly, true)]
        [TestCase("https://example.com/a.png", CommonArguments.SchemePolicy.HttpsOnly, true)]
        [TestCase("http://localhost:3000/a.png", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("http://192.168.1.10/a.png", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("http://user@example.com/a.png", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("http://localhost:3000/a.png", CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase("http://localhost:8123/a.png", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        public void AcceptImagesWithPublicHttpAddress(string url, CommonArguments.SchemePolicy policy, bool expected)
        {
            Assert.That(SceneUrlPolicy.AllowsImage(url, policy), Is.EqualTo(expected));
        }

        [TestCase("http://example.com/a.png", CommonArguments.SchemePolicy.HttpsOrConverted, true)]
        [TestCase("http://example.com/a.png", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("http://localhost:3000/a.png", CommonArguments.SchemePolicy.HttpsOrConverted, false)]
        [TestCase("ws://example.com/a.png", CommonArguments.SchemePolicy.HttpsOrConverted, false)]
        [TestCase("file:///unused.png", CommonArguments.SchemePolicy.HttpsOrConverted, false)]
        public void AcceptPublicHttpAsOriginalAddressOnlyOfConvertedImages(string url, CommonArguments.SchemePolicy policy, bool expected)
        {
            void Create() => _ = new CommonArguments(URLAddress.FromString(url), allowedSchemes: policy);

            if (expected) Assert.DoesNotThrow(Create);
            else Assert.Throws<InvalidOperationException>(Create);
        }

        [Test]
        public void AcceptPublicHttpsAddressesUnderAnyRules(
            [Values("example.com", "EXAMPLE.com:8443/path?query=1#hash", "example.com:8123", "example.com?a=b@c", "example.com/a@b%20c", "localhost.example.com", "notlocalhost",
                "8.8.8.8", "11.0.0.1", "100.63.0.1", "100.128.0.1", "126.0.0.1", "128.0.0.1", "169.253.0.1", "172.15.0.1", "172.32.0.1", "192.167.0.1", "[2606:4700::1111]")]
            string address,
            [Values] CommonArguments.SchemePolicy policy)
        {
            Assert.That(SceneUrlPolicy.AllowsWebRequest($"https://{address}", policy), Is.True);
            Assert.That(SceneUrlPolicy.AllowsWebSocket($"wss://{address}", policy), Is.True);
            Assert.That(SceneUrlPolicy.AllowsExternalLink($"https://{address}", policy), Is.True);
        }

        [TestCase(CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(CommonArguments.SchemePolicy.Any)]
        public void AcceptPlainHttpOnlyForLinksOutsideLocalPreview(CommonArguments.SchemePolicy policy)
        {
            Assert.That(SceneUrlPolicy.AllowsWebRequest("http://example.com", policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebSocket("ws://example.com", policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsExternalLink("http://example.com", policy), Is.True);
        }

        [Test]
        public void KeepWebAndSocketSchemesApart([Values] CommonArguments.SchemePolicy policy)
        {
            Assert.That(SceneUrlPolicy.AllowsWebRequest("wss://example.com", policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebSocket("https://example.com", policy), Is.False);
        }

        [TestCase("localhost")]
        [TestCase("LOCALHOST")]
        [TestCase("localhost.")]
        [TestCase("api.localhost")]
        [TestCase("127.0.0.1")]
        [TestCase("127.1")]
        [TestCase("2130706433")]
        [TestCase("0x7f000001")]
        [TestCase("0177.0.0.1")]
        [TestCase("127.255.255.254")]
        [TestCase("0.0.0.0")]
        [TestCase("10.0.0.1")]
        [TestCase("100.64.0.1")]
        [TestCase("169.254.169.254")]
        [TestCase("172.16.0.1")]
        [TestCase("172.31.255.255")]
        [TestCase("192.168.1.10")]
        [TestCase("[::1]")]
        [TestCase("[::]")]
        [TestCase("[::ffff:127.0.0.1]")]
        [TestCase("[::127.0.0.1]")]
        [TestCase("[fc00::1]")]
        [TestCase("[fdff::1]")]
        [TestCase("[fe80::1]")]
        [TestCase("\uFF11\uFF12\uFF17.0.0.1")]
        [TestCase("\uFF4Cocalhost")]
        public void RefuseLocalNetworkOutsideLocalPreview(string host)
        {
            const CommonArguments.SchemePolicy POLICY = CommonArguments.SchemePolicy.HttpsOnly;

            Assert.That(SceneUrlPolicy.AllowsWebRequest($"https://{host}/", POLICY), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebRequest($"https://{host}:3000/", POLICY), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebSocket($"wss://{host}:3000/", POLICY), Is.False);
            Assert.That(SceneUrlPolicy.AllowsExternalLink($"http://{host}:3000/", POLICY), Is.False);
        }

        [TestCase("localhost:3000")]
        [TestCase("localhost")]
        [TestCase("127.0.0.1:8000")]
        [TestCase("[::1]:3000")]
        [TestCase("192.168.1.10:3000")]
        [TestCase("backend.example.com:3000")]
        public void AcceptOwnServersInLocalPreview(string address)
        {
            const CommonArguments.SchemePolicy POLICY = CommonArguments.SchemePolicy.HttpOrHttps;

            Assert.That(SceneUrlPolicy.AllowsWebRequest($"http://{address}/api", POLICY), Is.True);
            Assert.That(SceneUrlPolicy.AllowsWebRequest($"https://{address}/api", POLICY), Is.True);
            Assert.That(SceneUrlPolicy.AllowsWebSocket($"ws://{address}/api", POLICY), Is.True);
            Assert.That(SceneUrlPolicy.AllowsExternalLink($"http://{address}/api", POLICY), Is.True);
        }

        [Test]
        public void RefuseReservedPortsInLocalPreview(
            [Values("localhost", "127.0.0.1", "[::1]", "192.168.1.10", "name.example.com")] string host,
            [Values(8123, 8132, 5147, 1473, 13000)] int port)
        {
            const CommonArguments.SchemePolicy POLICY = CommonArguments.SchemePolicy.HttpOrHttps;

            Assert.That(SceneUrlPolicy.AllowsWebRequest($"http://{host}:{port}/", POLICY), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebSocket($"ws://{host}:{port}/", POLICY), Is.False);
            Assert.That(SceneUrlPolicy.AllowsExternalLink($"http://{host}:{port}/", POLICY), Is.False);
        }

        [Test]
        public void RefuseReservedPortsOfLocalHttpsServers()
        {
            Assert.That(SceneUrlPolicy.AllowsWebRequest("https://localhost:8123/", CommonArguments.SchemePolicy.HttpOrHttps), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebSocket("wss://localhost:8123/", CommonArguments.SchemePolicy.HttpOrHttps), Is.False);
        }

        [Test]
        public void RefusePortsReservedAtRuntime()
        {
            // Arrange
            const int FIRST_PORT = 47100;
            const string BEFORE = "http://localhost:47099";
            const string LAST = "http://localhost:47109";
            const string AFTER = "http://localhost:47110";

            // Act
            SceneUrlPolicy.ReservePorts(FIRST_PORT, 10);

            // Assert
            Assert.That(SceneUrlPolicy.AllowsWebRequest($"http://localhost:{FIRST_PORT}", CommonArguments.SchemePolicy.HttpOrHttps), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebRequest(LAST, CommonArguments.SchemePolicy.HttpOrHttps), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebRequest(BEFORE, CommonArguments.SchemePolicy.HttpOrHttps), Is.True);
            Assert.That(SceneUrlPolicy.AllowsWebRequest(AFTER, CommonArguments.SchemePolicy.HttpOrHttps), Is.True);
        }

        [TestCase("file:///C:/folder/data.json")]
        [TestCase("FILE:///C:/folder/with%20space/data.json")]
        [TestCase("file:///Users/name/data.json")]
        public void AcceptLocalFilesOnlyInLocalPreview(string url)
        {
            Assert.That(SceneUrlPolicy.AllowsLocalFile(url, CommonArguments.SchemePolicy.HttpOrHttps), Is.True);
            Assert.That(SceneUrlPolicy.AllowsLocalFile(url, CommonArguments.SchemePolicy.HttpsOnly), Is.False);
            Assert.That(SceneUrlPolicy.AllowsLocalFile(url, CommonArguments.SchemePolicy.Any), Is.False);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("file:")]
        [TestCase("file:///")]
        [TestCase("file://C:/folder/data.json")]
        [TestCase("file://server/share/data.json")]
        [TestCase("file:////server/share/data.json")]
        [TestCase("file://///server/share/data.json")]
        [TestCase("file:///\\\\server\\share\\data.json")]
        [TestCase("file:///%5C%5Cserver/share/data.json")]
        [TestCase("file:///%2F/server/share/data.json")]
        [TestCase("C:/folder/data.json")]
        [TestCase("http://localhost:3000/data.json")]
        public void RefuseAddressesThatAreNotLocalFiles(string? url)
        {
            Assert.That(SceneUrlPolicy.AllowsLocalFile(url, CommonArguments.SchemePolicy.HttpOrHttps), Is.False);
        }

        [Test]
        public void RefuseUserInfoEscapesAndSpacesInHost(
            [Values("example.com@localhost", "user:pass@example.com", "example.com\\@localhost", "example.com\\path", "localhost%2eexample.com", "exam ple.com", "example.com\t", "example.com\n.org")]
            string authority,
            [Values] CommonArguments.SchemePolicy policy)
        {
            Assert.That(SceneUrlPolicy.AllowsWebRequest($"https://{authority}/", policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsWebSocket($"wss://{authority}/", policy), Is.False);
            Assert.That(SceneUrlPolicy.AllowsExternalLink($"https://{authority}/", policy), Is.False);
        }

        [TestCase(true, LOCAL_REALM, LOCAL_CONTENT, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase(true, "http://localhost:8000", "http://localhost:8000/content/contents/", CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase(true, LOCAL_REALM, REMOTE_CONTENT, CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(true, REMOTE_REALM, LOCAL_CONTENT, CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(true, REMOTE_REALM, REMOTE_CONTENT, CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(true, "https://gateway.localhost/main", "https://gateway.localhost/content/contents/", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(true, "", "", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(false, LOCAL_REALM, LOCAL_CONTENT, CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(false, REMOTE_REALM, REMOTE_CONTENT, CommonArguments.SchemePolicy.HttpsOnly)]
        public void OpenLocalNetworkToSceneCodeOnlyInLocalPreview(bool isLocalSceneDevelopment, string realm, string content, CommonArguments.SchemePolicy expected)
        {
            // Arrange
            IRealmData realmData = CreateRealm(realm, isLocalSceneDevelopment);

            // Act
            CommonArguments.SchemePolicy policy = SceneUrlPolicy.ForSceneCode(realmData, URLDomain.FromString(content));

            // Assert
            Assert.That(policy, Is.EqualTo(expected));
        }

        [TestCase(LOCAL_REALM, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("https://gateway.localhost/main", CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("https://gateway.localhost:5000", CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("https://gateway.localhost.example.com", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase("ftp://gateway.localhost", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(REMOTE_REALM, CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase("http://192.168.1.10:8000", CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase("file:///unused/", CommonArguments.SchemePolicy.HttpsOnly)]
        public void ServeContentFromThisMachineOnlyForLocalRealms(string realm, CommonArguments.SchemePolicy expected)
        {
            Assert.That(SceneUrlPolicy.ForContent(CreateRealm(realm, false)), Is.EqualTo(expected));
            Assert.That(SceneUrlPolicy.ForContent(CreateRealm(realm, true)), Is.EqualTo(expected));
        }

        [Test]
        public void AllowOnlyPublicAddressesWhileRealmIsNotConfigured([Values] bool wasConfigured)
        {
            // Arrange
            var realmData = new RealmData();

            if (wasConfigured)
            {
                IIpfsRealm ipfs = CreateRealm(LOCAL_REALM, true).Ipfs;
                realmData.Reconfigure(ipfs, ipfs.CatalystBaseUrl, string.Empty, 1, string.Empty, string.Empty, string.Empty, true, WorldManifest.Empty);
                Assert.That(SceneUrlPolicy.ForSceneCode(realmData, URLDomain.FromString(LOCAL_CONTENT)), Is.EqualTo(CommonArguments.SchemePolicy.HttpOrHttps));
                realmData.Invalidate();
            }

            // Act
            CommonArguments.SchemePolicy contentPolicy = SceneUrlPolicy.ForContent(realmData);
            CommonArguments.SchemePolicy requestPolicy = SceneUrlPolicy.ForSceneCode(realmData, URLDomain.FromString(LOCAL_CONTENT));

            // Assert
            Assert.That(contentPolicy, Is.EqualTo(CommonArguments.SchemePolicy.HttpsOnly));
            Assert.That(requestPolicy, Is.EqualTo(CommonArguments.SchemePolicy.HttpsOnly));
        }

        [TestCase("https://converter.example.com/convert?url={0}", CommonArguments.SchemePolicy.HttpOrHttps, CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase("https://converter.example.com/convert?url={0}", CommonArguments.SchemePolicy.Any, CommonArguments.SchemePolicy.Any)]
        [TestCase(REMOTE_CONTENT + "hash", CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpsOnly)]
        [TestCase(LOCAL_CONTENT + "hash", CommonArguments.SchemePolicy.HttpOrHttps, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("https://gateway.localhost/convert?url={0}", CommonArguments.SchemePolicy.HttpOrHttps, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("https://localhost:5000/convert?url={0}", CommonArguments.SchemePolicy.HttpOrHttps, CommonArguments.SchemePolicy.HttpOrHttps)]
        [TestCase("https://localhost:5000/convert?url={0}", CommonArguments.SchemePolicy.HttpsOnly, CommonArguments.SchemePolicy.HttpsOnly)]
        public void LimitPublicAddressesToPublicHosts(string url, CommonArguments.SchemePolicy policy, CommonArguments.SchemePolicy expected)
        {
            Assert.That(SceneUrlPolicy.Narrow(url, policy), Is.EqualTo(expected));
        }

        [TestCase(REMOTE_CONTENT, CommonArguments.SchemePolicy.HttpsOnly, true)]
        [TestCase("https://gateway.localhost/content/contents/", CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase(REMOTE_CONTENT, CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase(LOCAL_CONTENT, CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase(LOCAL_CONTENT, CommonArguments.SchemePolicy.HttpOrHttps, true)]
        [TestCase("https://realm.example.com", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("https://realm.example.com:", CommonArguments.SchemePolicy.HttpsOnly, false)]
        [TestCase("http://localhost:8123/", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("http://192.168.1.10:8000/content/contents/", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("https://192.168.1.10/content/contents/", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        [TestCase("http://realm.example.com/content/contents/", CommonArguments.SchemePolicy.HttpOrHttps, false)]
        public void AcceptContentBaseOnPublicHostOrThisMachine(string url, CommonArguments.SchemePolicy policy, bool expected)
        {
            Assert.That(SceneUrlPolicy.AllowsContentBase(url, policy), Is.EqualTo(expected));
        }

        private static IRealmData CreateRealm(string url, bool isLocalSceneDevelopment)
        {
            IIpfsRealm ipfs = Substitute.For<IIpfsRealm>();
            ipfs.CatalystBaseUrl.Returns(URLDomain.FromString(url));

            IRealmData realmData = Substitute.For<IRealmData>();
            realmData.Configured.Returns(true);
            realmData.Ipfs.Returns(ipfs);
            realmData.IsLocalSceneDevelopment.Returns(isLocalSceneDevelopment);
            return realmData;
        }
    }
}
