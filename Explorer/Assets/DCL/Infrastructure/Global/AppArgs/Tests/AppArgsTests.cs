using DCL.Browser.DecentralandUrls;
using DCL.Multiplayer.Connections.DecentralandUrls;
using DCL.Utility;
using ECS;
using NUnit.Framework;
using System.Collections.Generic;

namespace Global.AppArgs.Tests
{
    public class AppArgsTest
    {
        [TearDown]
        public void TearDown()
        {
            // Reset the cached/overridden world whitelist so tests don't leak state into one another.
            DeepLinkAllowlist.SetWhitelistedWorlds(null);
            DeepLinkAllowlist.SetTrustedBaseDomain(null);
        }

        [TestCase("relay.example.test", true)]
        [TestCase("127.0.0.1", true)]
        [TestCase("", false)]
        [TestCase("https://relay.example.test", false)]
        [TestCase("relay.example.test:7777", false)]
        [TestCase("relay.example.test/path", false)]
        [TestCase("::1", false)]
        public void RequireAHostnameOrIpv4ForAnExplicitPulseServer(string value, bool valid)
        {
            var args = new ApplicationParametersParser(false, "--pulse-server", value);
            Assert.AreEqual(valid, args.IsPulseServerArgValid(out string? host));
            if (valid) Assert.AreEqual(value, host);
        }

        [Test]
        public void SelectDclDevBeforeResolvingStartupServices()
        {
            var args = ApplicationParametersParser.CreateDeferringDeepLinks(new[] { "--gateway", "https://DCL.DEV:443/" });
            IReadOnlyDictionary<string, string> values = args.Args();
            Assert.AreEqual("dcl.dev", values[AppArgsFlags.BASE_DOMAIN]);
            Assert.AreEqual("https://dcl.dev", values[AppArgsFlags.REALM]);
            Assert.AreEqual("https://dcl.dev/feature-flags", values[AppArgsFlags.FeatureFlags.URL]);
            Assert.AreEqual("https://dcl.dev/comms-gatekeeper", values[AppArgsFlags.GATEKEEPER_URL]);
            Assert.AreEqual("dcl-one-poc-rt.decentraland.zone", values[AppArgsFlags.PULSE_SERVER]);
            Assert.AreEqual("true", values[AppArgsFlags.PULSE_MULTIPLAYER]);
            Assert.AreEqual("0,0", values[AppArgsFlags.POSITION]);
            Assert.IsFalse(values.ContainsKey(AppArgsFlags.LANDSCAPE_TERRAIN_ENABLED), "Terrain depends on the destination realm");
            Assert.IsTrue(args.HasFlag(AppArgsFlags.AUTH_BRIDGE_ONLY));
            Assert.IsTrue(args.HasFlag(AppArgsFlags.REALM_SCENE_POINTERS));
            Assert.IsFalse(args.HasFlag(AppArgsFlags.SKIP_AUTH_SCREEN));
        }

        [Test]
        public void AllowDisablingWorldsTerrainOnDclDev()
        {
            // Arrange
            var args = new ApplicationParametersParser(false, "--gateway", "https://dcl.dev", "--landscape-terrain-enabled", "false");

            // Act
            bool optedOut = args.HasFlagWithValueFalse(AppArgsFlags.LANDSCAPE_TERRAIN_ENABLED);

            // Assert
            Assert.IsTrue(optedOut);
        }

        [Test]
        public void PreferExplicitDclDevLaunchArguments()
        {
            var args = new ApplicationParametersParser(false, "--position", "1,2", "--gateway", "https://dcl.dev", "--pulse", "false");
            Assert.AreEqual("1,2", args.Args()[AppArgsFlags.POSITION]);
            Assert.AreEqual("false", args.Args()[AppArgsFlags.PULSE_MULTIPLAYER]);
        }

        [TestCase("https://gateway.localhost")]
        [TestCase("http://dcl.dev")]
        [TestCase("https://dcl.dev.example")]
        [TestCase("https://dcl.dev:8080")]
        [TestCase("https://dcl.dev/other")]
        public void KeepOtherGatewaysIndependentOfDclDev(string gateway)
        {
            var args = new ApplicationParametersParser(false, "--gateway", gateway);
            Assert.IsFalse(args.HasFlag(AppArgsFlags.BASE_DOMAIN));
            Assert.IsFalse(args.HasLaunchDestination());
        }

        [TestCase(AppArgsFlags.REALM_SCENE_POINTERS)]
        [TestCase(AppArgsFlags.AUTH_BRIDGE_ONLY)]
        [TestCase(AppArgsFlags.SKIP_VERSION_CHECK)]
        public void AllowEachDclDevSwitchToBeDisabled(string flag)
        {
            var defaults = new ApplicationParametersParser(false, "--gateway", "https://dcl.dev");
            Assert.IsTrue(defaults.ResolveFeatureFlagArg(flag, fallback: false, requireDebug: false));

            var disabled = new ApplicationParametersParser(false, "--gateway", "https://dcl.dev", "--" + flag, "false");
            Assert.IsFalse(disabled.ResolveFeatureFlagArg(flag, fallback: false, requireDebug: false));
        }

        [TestCase(AppArgsFlags.AUTH_BRIDGE_ONLY)]
        [TestCase(AppArgsFlags.SKIP_VERSION_CHECK)]
        public void ReadSwitchValuesOutsideDclDev(string flag)
        {
            Assert.IsTrue(new ApplicationParametersParser(false, "--" + flag).ResolveFeatureFlagArg(flag, fallback: false, requireDebug: false));
            Assert.IsFalse(new ApplicationParametersParser(false, "--" + flag, "false").ResolveFeatureFlagArg(flag, fallback: false, requireDebug: false));
        }

        [Test]
        public void NeverSelectDclDevDefaultsFromADeepLink()
        {
            var args = ApplicationParametersParser.CreateDeferringDeepLinks(new[] { "decentraland://?gateway=https://dcl.dev" });
            args.InitializeDeepLinks();
            args.ApplyDeniedDeepLinkParams();
            Assert.IsFalse(args.HasFlag(AppArgsFlags.BASE_DOMAIN));
            Assert.IsFalse(args.HasFlag(AppArgsFlags.PULSE_SERVER));
        }

        [Test]
        public void KeepMixedRealmRoutingOutOfDeepLinks()
        {
            var args = ApplicationParametersParser.CreateDeferringDeepLinks(new[] { "decentraland://?realm=http://localhost&pulse-server=relay.example.test&realm-scene-pointers=true" });

            Assert.IsTrue(args.IsPulseServerArgValid(out string? host));
            Assert.IsNull(host);
            Assert.IsFalse(args.HasFlag(AppArgsFlags.REALM_SCENE_POINTERS));
            args.InitializeDeepLinks();
            Assert.IsTrue(args.DeniedDeepLinkParams.ContainsKey(AppArgsFlags.PULSE_SERVER));
            Assert.IsTrue(args.DeniedDeepLinkParams.ContainsKey(AppArgsFlags.REALM_SCENE_POINTERS));
        }

        [Test]
        public void DeepLinkSigninWithHostSegmentParsesSignin()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters("decentraland://open?signin=abc-123");
            Assert.AreEqual("abc-123", output.GetValueOrDefault(AppArgsFlags.SIGNIN), $"keys: {string.Join(", ", output.Keys)}");
        }

        [Test]
        public void DeepLinkSigninWithoutHostSegmentParsesSignin()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters("decentraland://?signin=abc-123");
            Assert.AreEqual("abc-123", output.GetValueOrDefault(AppArgsFlags.SIGNIN), $"keys: {string.Join(", ", output.Keys)}");
        }

        [Test]
        public void DeepLinkLegacyHostlessParamsUnaffectedByHostStripping()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters("decentraland://realm=http://127.0.0.1:8000&position=100,100");
            Assert.AreEqual("http://127.0.0.1:8000", output.GetValueOrDefault(AppArgsFlags.REALM), $"keys: {string.Join(", ", output.Keys)}");
            Assert.AreEqual("100,100", output.GetValueOrDefault(AppArgsFlags.POSITION), $"keys: {string.Join(", ", output.Keys)}");
        }

        [Test]
        public void DebugArgSuccessWithoutFlagTest()
        {
            // This succeeds because the Debug.isDebugBuild is always true when running tests
            IAppArgs args = new ApplicationParametersParser(false);
            Assert.True(args.HasDebugFlag(), $"flags in args: {string.Join(", ", args.Flags())}");
        }

        [Test]
        public void DebugArgFailTest()
        {
            IAppArgs args = new ApplicationParametersParser(false, "-debug");
            Assert.False(args.HasDebugFlag(false), $"flags in args: {string.Join(", ", args.Flags())}");
        }

        [Test]
        public void DebugArgContainsTest()
        {
            IAppArgs args = new ApplicationParametersParser(false, "--debug");
            Assert.True(args.HasDebugFlag(false), $"flags in args: {string.Join(", ", args.Flags())}");
        }

        [TestCase("--realm", "https://peer.decentraland.org")]
        [TestCase("--position", "10,20")]
        public void ReportALaunchDestinationFromTheCommandLine(string flag, string value)
        {
            IAppArgs args = new ApplicationParametersParser(false, flag, value);
            Assert.True(args.HasLaunchDestination(), $"flags in args: {string.Join(", ", args.Flags())}");
        }

        [Test]
        public void ReportALaunchDestinationFromADeepLink()
        {
            IAppArgs args = new ApplicationParametersParser(false, "decentraland://?position=1,2");
            Assert.True(args.HasLaunchDestination(), $"flags in args: {string.Join(", ", args.Flags())}");
        }

        [Test]
        public void ReportNoLaunchDestinationWithoutRealmOrPosition()
        {
            Assert.False(new ApplicationParametersParser(false).HasLaunchDestination());
            Assert.False(new ApplicationParametersParser(false, "decentraland://?signin=abc-123&force-open-backpack=true").HasLaunchDestination(), "a sign-in or backpack link names no destination");
        }

        [Test]
        public void DeepLinkDropsInternalFlags()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?creator-hub-bin-path=%5C%5Cattacker%5Cshare%5Cp.exe&launch-cdp-monitor-on-start&local-scene=true&comms-adapter=x&accept-untrusted-realm=true&skip-auth-screen=true");

            Assert.IsFalse(output.ContainsKey("creator-hub-bin-path"), "creator-hub-bin-path must be dropped from deep links (not an app-arg; the Creator Hub path is resolved at runtime)");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LAUNCH_CDP_MONITOR_ON_START), "launch-cdp-monitor-on-start must be dropped");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LOCAL_SCENE), "local-scene must be dropped");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.COMMS_ADAPTER), "comms-adapter must be dropped");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.ACCEPT_UNTRUSTED_REALM), "accept-untrusted-realm must be dropped — it lowers a transport guarantee");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.SKIP_AUTH_SCREEN), "skip-auth-screen must be dropped");
        }

        [Test]
        public void DeepLinkKeepsAllowlistedParams()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=https://peer.decentraland.org&position=10,20&community=abc&signin=id1&authRequestId=req1&force-open-backpack=true&spawnpoint=lobby&dclenv=zone");

            Assert.AreEqual("https://peer.decentraland.org", output.GetValueOrDefault(AppArgsFlags.REALM));
            Assert.AreEqual("10,20", output.GetValueOrDefault(AppArgsFlags.POSITION));
            Assert.AreEqual("abc", output.GetValueOrDefault(AppArgsFlags.COMMUNITY));
            Assert.AreEqual("id1", output.GetValueOrDefault(AppArgsFlags.SIGNIN));
            Assert.AreEqual("req1", output.GetValueOrDefault(AppArgsFlags.AUTH_REQUEST_ID));
            Assert.IsTrue(output.ContainsKey(AppArgsFlags.FORCE_OPEN_BACKPACK), "force-open-backpack must survive (shipped feature #9398)");
            Assert.AreEqual("lobby", output.GetValueOrDefault(AppArgsFlags.SPAWN_POINT), "spawnpoint must survive (named scene spawn point #9369)");
            Assert.AreEqual("zone", output.GetValueOrDefault(AppArgsFlags.ENVIRONMENT), "dclenv must survive for any realm: it is the only channel that carries the environment into a launched client");
        }

        [Test]
        public void DeepLinkKeepsEnvironmentForRealmlessLoginCallback()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://open?signin=id1&dclenv=zone&authRequestId=req1&local-scene=true&skip-auth-screen=true&multi-instance=true&scene-console=true");

            Assert.AreEqual("zone", output.GetValueOrDefault(AppArgsFlags.ENVIRONMENT), "dclenv must survive a realm-less login callback, otherwise the client falls back to the default environment");
            Assert.AreEqual("id1", output.GetValueOrDefault(AppArgsFlags.SIGNIN));
            Assert.AreEqual("req1", output.GetValueOrDefault(AppArgsFlags.AUTH_REQUEST_ID));
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LOCAL_SCENE), "local-scene must still require a loopback realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.SKIP_AUTH_SCREEN), "skip-auth-screen must still require a loopback realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.MULTIPLE_RUNNING_INSTANCES), "multi-instance must still require a loopback realm");
            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.SCENE_CONSOLE), "scene-console must survive without a realm: it is not realm-gated");
        }

        [Test]
        public void DeepLinkKeepsSelfPreviewBuilderCollections()
        {
            // The documented creator flow carries no realm (docs/unreleased-wearables-emotes-preview.md), so this has
            // to survive on the always-permitted tier rather than the whitelisted-realm one.
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?position=100,100&self-preview-builder-collections=a2041268-189e-4cef-902d-70272aed077c");

            Assert.AreEqual("a2041268-189e-4cef-902d-70272aed077c", output.GetValueOrDefault(AppArgsFlags.SELF_PREVIEW_BUILDER_COLLECTIONS),
                "self-preview-builder-collections must survive without a realm; ids are GUID-validated before reaching a URL");
        }

        [Test]
        public void DeepLinkKeepsLocalSceneForLoopbackRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=http://127.0.0.1:8000&position=100,100&local-scene=true");

            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.LOCAL_SCENE), "local-scene must survive for a loopback (local dev) realm");
        }

        [Test]
        public void DeepLinkDropsLocalSceneForRemoteRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=https://evil.example&local-scene=true");

            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LOCAL_SCENE), "local-scene must be dropped for a non-loopback (remote) realm (SEC-020)");
        }

        [Test]
        public void DeepLinkKeepsSdkAndCreatorHubDevParamsForLoopbackRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=http://127.0.0.1:8000&position=10,20&local-scene=true&hub=true&skip-auth-screen=true&landscape-terrain-enabled=true&multi-instance=true");

            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.LOCAL_SCENE), "local-scene");
            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.DCL_EDITOR), "hub");
            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.SKIP_AUTH_SCREEN), "skip-auth-screen");
            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.LANDSCAPE_TERRAIN_ENABLED), "landscape-terrain-enabled");
            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.MULTIPLE_RUNNING_INSTANCES), "multi-instance");
        }

        [Test]
        public void DeepLinkDropsSdkAndCreatorHubDevParamsForRemoteRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=https://peer.decentraland.org&local-scene=true&hub=true&skip-auth-screen=true&landscape-terrain-enabled=true&multi-instance=true");

            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LOCAL_SCENE), "local-scene must be dropped for a remote realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.DCL_EDITOR), "hub must be dropped for a remote realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.SKIP_AUTH_SCREEN), "skip-auth-screen must be dropped for a remote realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LANDSCAPE_TERRAIN_ENABLED), "landscape-terrain-enabled must be dropped for a remote realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.MULTIPLE_RUNNING_INSTANCES), "multi-instance must be dropped for a remote realm");
        }

        [Test]
        public void DeepLinkDropsExecAndInfraParamsEvenForLoopbackRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=http://127.0.0.1:8000&creator-hub-bin-path=x&launch-cdp-monitor-on-start=true&comms-adapter=y&gateway=https://evil.example");

            Assert.IsFalse(output.ContainsKey("creator-hub-bin-path"), "creator-hub-bin-path must never be permitted (SEC-005), even for a loopback realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LAUNCH_CDP_MONITOR_ON_START), "launch-cdp-monitor-on-start must never be permitted, even for a loopback realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.COMMS_ADAPTER), "comms-adapter must never be permitted, even for a loopback realm");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.GATEWAY), "gateway must never be permitted, even for a loopback realm — it aims every supported backend url at a host of the link's choosing for the whole session");
        }

        [Test]
        public void DeepLinkKeepsMcpForLoopbackRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=http://127.0.0.1:8000&local-scene=true&mcp=true&mcp-port=8124");

            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.MCP), "mcp must survive for a loopback (local dev) realm — sdk-commands forwards it into the preview deep link");
            Assert.AreEqual("8124", output.GetValueOrDefault(AppArgsFlags.MCP_PORT), "mcp-port must survive for a loopback (local dev) realm");
        }

        [TestCase("decentraland://realm=http://127.0.0.1:8000&local-scene=true&mcp=true&mcp-port=8124/")]
        [TestCase("decentraland://?realm=http://127.0.0.1:8000&local-scene=true&mcp=true&mcp-port=8124/")]
        public void DeepLinkIgnoresTrailingSlashAfterTheLastParam(string deepLink)
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(deepLink);

            Assert.AreEqual("8124", output.GetValueOrDefault(AppArgsFlags.MCP_PORT), "a trailing '/' must not end up in the value of the last param");
            Assert.AreEqual("http://127.0.0.1:8000", output.GetValueOrDefault(AppArgsFlags.REALM));
        }

        [Test]
        public void DeepLinkNormalizesTrailingSlashOnRealmNotLast()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters("decentraland://?realm=http://127.0.0.1:8000/&position=10,20");

            Assert.AreEqual("http://127.0.0.1:8000", output.GetValueOrDefault(AppArgsFlags.REALM));
        }

        [Test]
        public void DeepLinkDropsMcpForRemoteRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=https://peer.decentraland.org&mcp=true&mcp-port=8124");

            Assert.IsFalse(output.ContainsKey(AppArgsFlags.MCP), "mcp must be dropped for a non-loopback (remote) realm — it starts an unauthenticated loopback control port");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.MCP_PORT), "mcp-port must be dropped for a non-loopback (remote) realm (it implies mcp)");
        }

        [Test]
        public void DeepLinkDropsMcpWithoutRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters("decentraland://?mcp=true&mcp-port=8124");

            Assert.IsFalse(output.ContainsKey(AppArgsFlags.MCP), "mcp must be dropped when the link carries no realm at all (drive-by link against the default realm)");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.MCP_PORT), "mcp-port must be dropped when the link carries no realm at all");
        }

        // scene-console is always permitted: creators and QA need the scene log console against production realms and
        // worlds, and it unlocks no capability (read-only view of logs the scene already emits; the full debug panel
        // still needs the never-permitted `debug`).
        [TestCase("decentraland://?realm=http://127.0.0.1:8000&scene-console=true", TestName = "loopback realm")]
        [TestCase("decentraland://?realm=https://peer.decentraland.org&scene-console=true", TestName = "production catalyst realm")]
        [TestCase("decentraland://?realm=other-world.dcl.eth&scene-console=true", TestName = "non-whitelisted world realm")]
        [TestCase("decentraland://?scene-console=true", TestName = "no realm")]
        public void DeepLinkKeepsSceneConsoleForEveryRealm(string deepLink)
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(deepLink);

            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.SCENE_CONSOLE), "scene-console must survive for every realm");
        }

        [TestCase("test-world.dcl.eth", TestName = "listed world, short form")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth", TestName = "listed world, full form")]
        public void DeepLinkKeepsOnlyWhitelistedRealmParamsForListedWorld(string realm)
        {
            // Arrange
            DeepLinkAllowlist.SetWhitelistedWorlds(new[] { "test-world.dcl.eth" });
            var denied = new Dictionary<string, string>();

            // Act
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                $"decentraland://?realm={realm}&dclenv=zone&hub=true&skip-auth-screen=true&landscape-terrain-enabled=true&multi-instance=true&local-ab=true&lsd-raw-gltf=true&measure-loading-time=true&local-scene=true&mcp=true&mcp-port=8124",
                denied);

            // Assert
            CollectionAssert.AreEquivalent(new[]
            {
                AppArgsFlags.REALM, AppArgsFlags.ENVIRONMENT, AppArgsFlags.DCL_EDITOR, AppArgsFlags.SKIP_AUTH_SCREEN, AppArgsFlags.LANDSCAPE_TERRAIN_ENABLED,
                AppArgsFlags.MULTIPLE_RUNNING_INSTANCES, AppArgsFlags.LOCAL_AB, AppArgsFlags.LSD_RAW_GLTF, AppArgsFlags.MEASURE_LOADING_TIME,
                AppArgsFlags.MCP, AppArgsFlags.MCP_PORT,
            }, output.Keys);

            CollectionAssert.AreEquivalent(new Dictionary<string, string> { [AppArgsFlags.LOCAL_SCENE] = "true" }, denied,
                "local-scene must be reported as denied for a listed world");
        }

        [TestCase("http://127.0.0.1:8000")]
        [TestCase("http://localhost:8000")]
        [TestCase("http://[::1]:8000")]
        [TestCase("https://127.0.0.1:8000")]
        public void DeepLinkKeepsLocalSceneAndMcpForLoopbackRealm(string realm)
        {
            // Arrange
            var denied = new Dictionary<string, string>();

            // Act
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                $"decentraland://?realm={realm}&local-scene=true&mcp=true&mcp-port=8124", denied);

            // Assert
            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.LOCAL_SCENE));
            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.MCP));
            Assert.AreEqual("8124", output.GetValueOrDefault(AppArgsFlags.MCP_PORT));
            Assert.IsEmpty(denied);
        }

        [Test]
        public void DeepLinkDropsLocalSceneAndMcpForFileRealm()
        {
            // Arrange
            var denied = new Dictionary<string, string>();

            // Act
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=file:///scene&local-scene=true&mcp=true&mcp-port=8124", denied);

            // Assert
            CollectionAssert.AreEquivalent(new[] { AppArgsFlags.REALM }, output.Keys);
            CollectionAssert.AreEquivalent(new[] { AppArgsFlags.LOCAL_SCENE, AppArgsFlags.MCP, AppArgsFlags.MCP_PORT }, denied.Keys);
        }

        [Test]
        public void DeepLinkDropsDevParamsForNonWhitelistedWorldRealm()
        {
            // Arrange
            DeepLinkAllowlist.SetWhitelistedWorlds(new[] { "test-world.dcl.eth" });

            // Act
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=other-world.dcl.eth&local-scene=true&mcp=true");

            // Assert
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LOCAL_SCENE), "local-scene must be dropped for a world that is not whitelisted");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.MCP), "mcp must be dropped for a world that is not whitelisted");
        }

        // IsRealmWhitelisted gates BOTH the whitelisted-realm dev params and skipping the realm-change consent prompt
        // (DeepLinkHandle), so its exact semantics are pinned here.
        [TestCase("http://127.0.0.1:8000", true, TestName = "loopback ip")]
        [TestCase("http://localhost:8000", true, TestName = "loopback name")]
        [TestCase("test-world.dcl.eth", true, TestName = "whitelisted world, short form")]
        [TestCase("TEST-WORLD.DCL.ETH", true, TestName = "whitelisted world, case insensitive")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth", true, TestName = "whitelisted world, full form")]
        [TestCase("other-world.dcl.eth", false, TestName = "world not whitelisted")]
        [TestCase("https://peer.decentraland.org", false, TestName = "remote catalyst realm")]
        [TestCase("https://evil.example/world/test-world.dcl.eth", false, TestName = "attacker host naming a whitelisted world must not inherit its trust")]
        [TestCase("https://worlds-content-server.decentraland.org@evil.example/world/test-world.dcl.eth", false, TestName = "userinfo cannot spoof the host")]
        [TestCase("https://decentraland.org.attacker.com/world/test-world.dcl.eth", false, TestName = "suffix-lookalike host is rejected")]
        [TestCase("https://worlds-content-server.decentraland.zone/world/test-world.dcl.eth", true, TestName = "zone worlds server")]
        [TestCase("https://WORLDS-content-server.decentraland.org/world/TEST-world.dcl.eth", true, TestName = "host and name are case insensitive")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth/", true, TestName = "one trailing slash")]
        [TestCase("https://worlds-content-server.decentraland.org:443/world/test-world.dcl.eth", true, TestName = "default port spelled out")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth//", false, TestName = "two trailing slashes")]
        [TestCase("https://worlds-content-server.decentraland.org/world/other-world.dcl.eth", false, TestName = "world not listed, full form")]
        [TestCase("https://peer.decentraland.org/world/test-world.dcl.eth", false, TestName = "another host of the base domain")]
        [TestCase("https://sub.worlds-content-server.decentraland.org/world/test-world.dcl.eth", false, TestName = "subdomain of the worlds server")]
        [TestCase("https://decentraland.org/world/test-world.dcl.eth", false, TestName = "base domain itself")]
        [TestCase("https://worlds-content-server-decentraland.org/world/test-world.dcl.eth", false, TestName = "hyphen instead of the dot before the base domain")]
        [TestCase("https://worlds-content-server.decentraland.org.example.com/world/test-world.dcl.eth", false, TestName = "base domain with a longer suffix")]
        [TestCase("https://worlds-content-server.other-decentraland.org/world/test-world.dcl.eth", false, TestName = "base domain with a prefix")]
        [TestCase("http://worlds-content-server.decentraland.org/world/test-world.dcl.eth", false, TestName = "http instead of https")]
        [TestCase("https://worlds-content-server.decentraland.org:8443/world/test-world.dcl.eth", false, TestName = "non-default port")]
        [TestCase("https://user@worlds-content-server.decentraland.org/world/test-world.dcl.eth", false, TestName = "user name in the address")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth?a=b", false, TestName = "query")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth#a", false, TestName = "fragment")]
        [TestCase("https://worlds-content-server.decentraland.org/test-world.dcl.eth", false, TestName = "missing world segment")]
        [TestCase("https://worlds-content-server.decentraland.org/World/test-world.dcl.eth", false, TestName = "world segment is case sensitive")]
        [TestCase("https://worlds-content-server.decentraland.org/a/world/test-world.dcl.eth", false, TestName = "extra segment before the world segment")]
        [TestCase("https://worlds-content-server.decentraland.org/world/a/test-world.dcl.eth", false, TestName = "extra segment before the name")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth/a", false, TestName = "extra segment after the name")]
        [TestCase("https://worlds-content-server.decentraland.org/world/other-world.dcl.eth/world/test-world.dcl.eth", false, TestName = "repeated world path")]
        [TestCase("https://worlds-content-server.decentraland.org/a/../world/test-world.dcl.eth", false, TestName = "dot segments")]
        [TestCase("https://worlds-content-server.decentraland.org\\world\\test-world.dcl.eth", false, TestName = "backslashes")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test%2Dworld.dcl.eth", false, TestName = "percent-encoded name")]
        [TestCase("https://worlds-content-server.decentraland.org/world/", false, TestName = "missing name")]
        [TestCase("file:///test-world.dcl.eth", false, TestName = "file:// reports IsLoopback but must not be trusted")]
        [TestCase("", false, TestName = "empty")]
        public void ClassifyRealmAsWhitelisted(string realm, bool expected)
        {
            // Arrange
            DeepLinkAllowlist.SetWhitelistedWorlds(new[] { "test-world.dcl.eth" });

            // Act & Assert
            Assert.AreEqual(expected, DeepLinkAllowlist.IsRealmWhitelisted(realm));
        }

        [TestCase("https://worlds-content-server.interconnected.online/world/test-world.dcl.eth", true, TestName = "worlds server of the custom base domain")]
        [TestCase("https://peer.interconnected.online/world/test-world.dcl.eth", false, TestName = "another host under the custom base domain")]
        [TestCase("http://worlds-content-server.interconnected.online/world/test-world.dcl.eth", false, TestName = "http under the custom base domain")]
        [TestCase("test-world.dcl.eth", true, TestName = "short form under a custom base domain")]
        [TestCase("https://interconnected.online.attacker.com/world/test-world.dcl.eth", false, TestName = "suffix-lookalike of the custom base domain is rejected")]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth", false, TestName = "a custom deployment does not inherit trust in decentraland hosts")]
        [TestCase("http://127.0.0.1:8000", true, TestName = "loopback stays trusted")]
        public void ClassifyRealmAsWhitelistedUnderACustomBaseDomain(string realm, bool expected)
        {
            // Arrange
            DeepLinkAllowlist.SetWhitelistedWorlds(new[] { "test-world.dcl.eth" });
            DeepLinkAllowlist.SetTrustedBaseDomain("interconnected.online");

            // Act & Assert
            Assert.AreEqual(expected, DeepLinkAllowlist.IsRealmWhitelisted(realm));
        }

        [Test]
        public void KeepTheDecentralandFamilyTrustedWhenTheBaseDomainIsOneOfItsOwn()
        {
            // Arrange: passing a decentraland domain must not narrow trust to that single environment.
            DeepLinkAllowlist.SetWhitelistedWorlds(new[] { "test-world.dcl.eth" });
            DeepLinkAllowlist.SetTrustedBaseDomain(IDecentralandUrlsSource.ORG_DOMAIN);

            // Act & Assert
            Assert.IsTrue(DeepLinkAllowlist.IsRealmWhitelisted("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth"));
            Assert.IsTrue(DeepLinkAllowlist.IsRealmWhitelisted("https://worlds-content-server.decentraland.zone/world/test-world.dcl.eth"));
        }

        // The allowlist restates the World server address, so it is checked against the url the client itself uses.
        [TestCase(DecentralandEnvironment.Org, null)]
        [TestCase(DecentralandEnvironment.Zone, null)]
        [TestCase(DecentralandEnvironment.Custom, "interconnected.online")]
        public void MatchTheWorldServerUrlOfTheClient(DecentralandEnvironment environment, string? customBaseDomain)
        {
            // Arrange
            var urls = new DecentralandUrlsSource(environment, new IRealmData.Fake(), ILaunchMode.PLAY, customBaseDomain: customBaseDomain);
            DeepLinkAllowlist.SetTrustedBaseDomain(urls.BaseDomain);
            DeepLinkAllowlist.SetWhitelistedWorlds(new[] { "test-world.dcl.eth" });

            // Act & Assert
            Assert.IsTrue(DeepLinkAllowlist.IsRealmWhitelisted($"{urls.Url(DecentralandUrl.WorldServer)}/test-world.dcl.eth"));
        }

        [TestCase("test-world.dcl.eth", true)]
        [TestCase("TEST-world.dcl.eth", true)]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth", true)]
        [TestCase("https://worlds-content-server.decentraland.org/world/test-world.dcl.eth/", true)]
        [TestCase("http://worlds-content-server.decentraland.org/world/test-world.dcl.eth", false)]
        [TestCase("https://peer.decentraland.org/world/test-world.dcl.eth", false)]
        [TestCase("https://worlds-content-server.decentraland.org/world/a/test-world.dcl.eth", false)]
        [TestCase("world/test-world.dcl.eth", false)]
        [TestCase("  ", false)]
        public void NormalizeConfiguredWorldEntries(string entry, bool listsTheWorld)
        {
            // Arrange: the second entry shows that an ignored one does not discard the rest of the list.
            DeepLinkAllowlist.SetWhitelistedWorlds(new[] { entry, "second-world.dcl.eth" });

            // Act & Assert
            Assert.AreEqual(listsTheWorld, DeepLinkAllowlist.IsRealmWhitelisted("test-world.dcl.eth"));
            Assert.IsTrue(DeepLinkAllowlist.IsRealmWhitelisted("second-world.dcl.eth"));

            if (!listsTheWorld)
                Assert.IsFalse(DeepLinkAllowlist.IsRealmWhitelisted(entry), "an ignored entry must not match itself");
        }

        /// <summary>
        ///     The base domain decides which realm hosts are trusted, so a deep link must never be able to set it:
        ///     it stays a command-line-only flag, denied (and surfaced for consent) like any other unlisted param.
        /// </summary>
        [Test]
        public void NeverPermitTheBaseDomainFromADeepLink()
        {
            Assert.IsFalse(DeepLinkAllowlist.IsPermitted(AppArgsFlags.BASE_DOMAIN));
            Assert.IsFalse(DeepLinkAllowlist.IsPermittedForWhitelistedRealm(AppArgsFlags.BASE_DOMAIN));

            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters($"decentraland://?realm=https://peer.decentraland.org&{AppArgsFlags.BASE_DOMAIN}=evil.example");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.BASE_DOMAIN), $"keys: {string.Join(", ", output.Keys)}");
        }

        /// <summary>
        ///     Which chain the client signs against is not something a link may pick, so it is denied like any other
        ///     unlisted param. Denial is only half of it: the value is read from the command line before the deep
        ///     link is processed, so consenting to it in the denied-params dialog does not apply it either.
        /// </summary>
        [Test]
        public void NeverPermitTheEthNetworkFromADeepLink()
        {
            Assert.IsFalse(DeepLinkAllowlist.IsPermitted(AppArgsFlags.ETH_NETWORK));
            Assert.IsFalse(DeepLinkAllowlist.IsPermittedForWhitelistedRealm(AppArgsFlags.ETH_NETWORK));

            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters($"decentraland://?realm=https://peer.decentraland.org&{AppArgsFlags.ETH_NETWORK}=mainnet");
            Assert.IsFalse(output.ContainsKey(AppArgsFlags.ETH_NETWORK), $"keys: {string.Join(", ", output.Keys)}");
        }

        [Test]
        public void DeferDeepLinkUntilInitializeDeepLinksIsCalled()
        {
            // Arrange
            DeepLinkAllowlist.SetWhitelistedWorlds(null);

            var args = ApplicationParametersParser.CreateDeferringDeepLinks(new[]
            {
                "--feature-flags-url", "https://feature-flags.decentraland.zone",
                "decentraland://?realm=http://127.0.0.1:8000&local-scene=true",
            });

            // Assert: CLI flags are available immediately, the deep link is not applied yet
            Assert.IsTrue(args.TryGetValue(AppArgsFlags.FeatureFlags.URL, out string? url) && url == "https://feature-flags.decentraland.zone");
            Assert.IsTrue(args.HasPendingDeepLink, "the deep link must stay pending until the whitelist is fetched");
            Assert.IsFalse(args.HasFlag(AppArgsFlags.REALM), "deep-link params must not be applied before InitializeDeepLinks");

            // Act
            args.InitializeDeepLinks();

            // Assert
            Assert.IsFalse(args.HasPendingDeepLink);
            Assert.AreEqual("http://127.0.0.1:8000", args.TryGetValue(AppArgsFlags.REALM, out string? realm) ? realm : null);
            Assert.AreEqual("true", args.TryGetValue(AppArgsFlags.LOCAL_SCENE, out string? localScene) ? localScene : null, "loopback realm keeps the whitelisted-realm params");

            // Act & Assert: idempotent
            args.InitializeDeepLinks();
            Assert.IsFalse(args.HasPendingDeepLink);
        }

        [Test]
        public void CaptureDeniedDeepLinkParamsWithoutApplyingThem()
        {
            // Arrange
            // Note: "debug" is unusable here — in the Editor the parser always injects it (ALWAYS_IN_EDITOR).
            var args = ApplicationParametersParser.CreateDeferringDeepLinks(new[]
            {
                "decentraland://?realm=https://peer.decentraland.org&position=1,2&autopilot=true&comms-adapter=wss://evil.example/ws",
            });

            // Act
            args.InitializeDeepLinks();

            // Assert: permitted params applied, denied ones captured (key and value) but NOT applied
            Assert.AreEqual("https://peer.decentraland.org", args.TryGetValue(AppArgsFlags.REALM, out string? realm) ? realm : null);
            Assert.IsFalse(args.HasFlag(AppArgsFlags.AUTOPILOT), "denied params must not reach the app args without consent");
            Assert.IsFalse(args.HasFlag(AppArgsFlags.COMMS_ADAPTER), "denied params must not reach the app args without consent");
            Assert.AreEqual("true", args.DeniedDeepLinkParams.GetValueOrDefault(AppArgsFlags.AUTOPILOT));
            Assert.AreEqual("wss://evil.example/ws", args.DeniedDeepLinkParams.GetValueOrDefault(AppArgsFlags.COMMS_ADAPTER));
        }

        [Test]
        public void ApplyDeniedDeepLinkParamsOnConsent()
        {
            // Arrange
            var args = ApplicationParametersParser.CreateDeferringDeepLinks(new[]
            {
                "decentraland://?realm=https://peer.decentraland.org&debug=true&skip-version-check=true",
            });

            args.InitializeDeepLinks();

            // Act
            args.ApplyDeniedDeepLinkParams();

            // Assert
            Assert.AreEqual("true", args.TryGetValue(AppArgsFlags.DEBUG, out string? debug) ? debug : null);
            Assert.AreEqual("true", args.TryGetValue(AppArgsFlags.SKIP_VERSION_CHECK, out string? skip) ? skip : null);
            Assert.IsEmpty(args.DeniedDeepLinkParams, "applied params must not stay pending");
        }

        [Test]
        public void ReportNoDeniedParamsForFullyAllowlistedDeepLink()
        {
            // Arrange
            var args = ApplicationParametersParser.CreateDeferringDeepLinks(new[]
            {
                "decentraland://?realm=http://127.0.0.1:8000&position=1,2&local-scene=true",
            });

            // Act
            args.InitializeDeepLinks();

            // Assert
            Assert.IsEmpty(args.DeniedDeepLinkParams, "a fully allowlisted deep link must not trigger the warning dialog");
        }

        [Test]
        public void NotWhitelistAnyWorldWithoutConfiguration()
        {
            // Arrange
            DeepLinkAllowlist.SetWhitelistedWorlds(null);

            // Act & Assert
            Assert.IsFalse(DeepLinkAllowlist.IsRealmWhitelisted("test-world.dcl.eth"), "no configured worlds must mean loopback-only");
            Assert.IsTrue(DeepLinkAllowlist.IsRealmWhitelisted("http://127.0.0.1:8000"), "loopback is always whitelisted");
        }

        [Test]
        public void DeepLinkKeepsLsdRawGltfForLoopbackRealmOnly()
        {
            Dictionary<string, string> loopback = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=http://127.0.0.1:8000&local-scene=true&lsd-raw-gltf=true");

            Dictionary<string, string> remote = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=https://peer.decentraland.org&local-scene=true&lsd-raw-gltf=true");

            Assert.IsTrue(loopback.ContainsKey(AppArgsFlags.LSD_RAW_GLTF), "lsd-raw-gltf must survive for a loopback (local dev) realm");
            Assert.IsFalse(remote.ContainsKey(AppArgsFlags.LSD_RAW_GLTF), "lsd-raw-gltf must be dropped for a non-loopback (remote) realm");
        }

        [Test]
        public void DeepLinkKeepsLocalAbForLoopbackRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=http://127.0.0.1:8000&local-scene=true&local-ab=true");

            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.LOCAL_AB), "local-ab must survive for a loopback (local dev) realm — Creator Hub forwards it into the preview deep link");
        }

        [Test]
        public void DeepLinkDropsLocalAbForRemoteRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=https://peer.decentraland.org&local-scene=true&local-ab=true");

            Assert.IsFalse(output.ContainsKey(AppArgsFlags.LOCAL_AB), "local-ab must be dropped for a non-loopback (remote) realm");
        }

        [Test]
        public void DeepLinkKeepsMeasureLoadingTimeForLoopbackRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=http://127.0.0.1:8000&measure-loading-time=true");

            Assert.AreEqual("true", output.GetValueOrDefault(AppArgsFlags.MEASURE_LOADING_TIME), "measure-loading-time must survive for a loopback (local dev) realm");
        }

        [Test]
        public void DeepLinkDropsMeasureLoadingTimeForRemoteRealm()
        {
            Dictionary<string, string> output = ApplicationParametersParser.ProcessDeepLinkParameters(
                "decentraland://?realm=https://peer.decentraland.org&measure-loading-time=true");

            Assert.IsFalse(output.ContainsKey(AppArgsFlags.MEASURE_LOADING_TIME), "measure-loading-time must be dropped for a non-whitelisted realm — it suppresses the sign-in screen and quits the client when no identity is cached");
        }
    }
}
