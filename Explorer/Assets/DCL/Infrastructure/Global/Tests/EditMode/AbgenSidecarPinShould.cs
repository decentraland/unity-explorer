using DCL.FeatureFlags;
using Global.Dynamic;
using NUnit.Framework;
using System.Collections.Generic;

namespace Global.Tests.EditMode
{
    /// <summary>
    ///     Pins which feature-flag payloads may replace the built-in abgen pin. The version reaches a download
    ///     URL and an install path, and the checksum is what the archive is verified against, so a regression in
    ///     the negative cases lets a malformed flag choose what is downloaded.
    /// </summary>
    public class AbgenSidecarPinShould
    {
        private const string TARGET = "x86_64-pc-windows-gnu";
        private const string OTHER_TARGET = "aarch64-apple-darwin";
        private const string SHA256 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        private static AbgenSidecarPin.RemoteConfig Config(string? version, string? target = TARGET, string? sha256 = SHA256)
        {
            var config = new AbgenSidecarPin.RemoteConfig { version = version };

            if (target != null)
                config.sha256 = new Dictionary<string, string> { [target] = sha256! };

            return config;
        }

        private static FeatureFlagsConfiguration Flags(bool enabled, FeatureFlagPayload? payload)
        {
            var dto = new FeatureFlagsResultDto
            {
                flags = new Dictionary<string, bool> { [FeatureFlagsStrings.ABGEN_SIDECAR_PIN] = enabled },
                variants = new Dictionary<string, FeatureFlagVariantDto>(),
            };

            if (payload != null)
                dto.variants[FeatureFlagsStrings.ABGEN_SIDECAR_PIN] = new FeatureFlagVariantDto
                {
                    name = FeatureFlagsStrings.CONFIG_VARIANT,
                    enabled = true,
                    payload = payload.Value,
                };

            return new FeatureFlagsConfiguration(dto);
        }

        [Test]
        public void CarryAChecksumForEveryReleaseTargetWhenBuiltIn()
        {
            Assert.IsTrue(AbgenSidecarPin.BUILT_IN.IsBuiltIn);

            foreach (string target in new[] { "x86_64-pc-windows-gnu", "aarch64-apple-darwin", "x86_64-apple-darwin", "x86_64-unknown-linux-gnu" })
            {
                Assert.IsTrue(AbgenSidecarPin.BUILT_IN.TryGetSha256(target, out string sha256), target);
                Assert.AreEqual(64, sha256.Length, target);
            }
        }

        [Test]
        public void TakeTheVersionAndChecksumFromAValidPayload()
        {
            AbgenSidecarPin pin = AbgenSidecarPin.Resolve(Config("1.2.3"), TARGET, out string? rejection);

            Assert.IsNull(rejection);
            Assert.IsFalse(pin.IsBuiltIn);
            Assert.AreEqual("1.2.3", pin.Version);
            Assert.IsTrue(pin.TryGetSha256(TARGET, out string sha256));
            Assert.AreEqual(SHA256, sha256);
        }

        // The downloaded archive's digest is compared in lowercase.
        [Test]
        public void LowercaseTheChecksum()
        {
            AbgenSidecarPin pin = AbgenSidecarPin.Resolve(Config("1.2.3", sha256: SHA256.ToUpperInvariant()), TARGET, out string? rejection);

            Assert.IsNull(rejection);
            Assert.IsTrue(pin.TryGetSha256(TARGET, out string sha256));
            Assert.AreEqual(SHA256, sha256);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("1.2")]
        [TestCase("1.2.3.4")]
        [TestCase("v1.2.3")]
        [TestCase("1.2.3-rc1")]
        [TestCase("1..3")]
        [TestCase("1.2.x")]
        [TestCase("1.2.3/../../evil")]
        [TestCase("../1.2.3")]
        [TestCase("1.2.3 ")]
        [TestCase("1.2.123456")]
        public void KeepTheBuiltInPinWhenTheVersionIsNotPlain(string? version)
        {
            AbgenSidecarPin pin = AbgenSidecarPin.Resolve(Config(version), TARGET, out string? rejection);

            Assert.AreSame(AbgenSidecarPin.BUILT_IN, pin);
            Assert.IsNotNull(rejection);
        }

        [TestCase("")]
        [TestCase("abc")]
        [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 63
        [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 65
        [TestCase("zaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
        public void KeepTheBuiltInPinWhenTheChecksumIsNotASha256(string sha256)
        {
            AbgenSidecarPin pin = AbgenSidecarPin.Resolve(Config("1.2.3", sha256: sha256), TARGET, out string? rejection);

            Assert.AreSame(AbgenSidecarPin.BUILT_IN, pin);
            Assert.IsNotNull(rejection);
        }

        [Test]
        public void KeepTheBuiltInPinWhenThePayloadHasNoChecksumForThisTarget()
        {
            Assert.AreSame(AbgenSidecarPin.BUILT_IN, AbgenSidecarPin.Resolve(Config("1.2.3", OTHER_TARGET), TARGET, out string? otherTarget));
            Assert.IsNotNull(otherTarget);

            Assert.AreSame(AbgenSidecarPin.BUILT_IN, AbgenSidecarPin.Resolve(Config("1.2.3", target: null), TARGET, out string? noChecksums));
            Assert.IsNotNull(noChecksums);
        }

        [Test]
        public void KeepTheBuiltInPinWhenThePayloadIsEmpty()
        {
            Assert.AreSame(AbgenSidecarPin.BUILT_IN, AbgenSidecarPin.Resolve((AbgenSidecarPin.RemoteConfig?)null, TARGET, out string? rejection));
            Assert.IsNotNull(rejection);
        }

        // Nothing is installed on a platform abgen has no release for, so there is nothing to report either.
        [Test]
        public void KeepTheBuiltInPinSilentlyWithoutAReleaseTarget()
        {
            Assert.AreSame(AbgenSidecarPin.BUILT_IN, AbgenSidecarPin.Resolve(Config("1.2.3"), null, out string? rejection));
            Assert.IsNull(rejection);
        }

        [Test]
        public void ReadThePinFromTheFeatureFlagPayload()
        {
            string json = $"{{\"version\":\"1.2.3\",\"sha256\":{{\"{TARGET}\":\"{SHA256}\"}}}}";
            FeatureFlagsConfiguration flags = Flags(true, new FeatureFlagPayload { type = "json", value = json });

            AbgenSidecarPin pin = AbgenSidecarPin.Resolve(flags, TARGET, out string? rejection);

            Assert.IsNull(rejection);
            Assert.AreEqual("1.2.3", pin.Version);
            Assert.IsTrue(pin.TryGetSha256(TARGET, out string sha256));
            Assert.AreEqual(SHA256, sha256);
        }

        [Test]
        public void KeepTheBuiltInPinSilentlyWhenTheFlagIsOffOrUnreachable()
        {
            Assert.AreSame(AbgenSidecarPin.BUILT_IN, AbgenSidecarPin.Resolve((FeatureFlagsConfiguration?)null, TARGET, out string? unreachable));
            Assert.IsNull(unreachable);

            string json = $"{{\"version\":\"1.2.3\",\"sha256\":{{\"{TARGET}\":\"{SHA256}\"}}}}";
            FeatureFlagsConfiguration off = Flags(false, new FeatureFlagPayload { type = "json", value = json });

            Assert.AreSame(AbgenSidecarPin.BUILT_IN, AbgenSidecarPin.Resolve(off, TARGET, out string? disabled));
            Assert.IsNull(disabled);
        }

        [Test]
        public void ReportAFlagThatIsOnWithoutAReadablePayload()
        {
            Assert.AreSame(AbgenSidecarPin.BUILT_IN, AbgenSidecarPin.Resolve(Flags(true, null), TARGET, out string? noPayload));
            Assert.IsNotNull(noPayload);

            FeatureFlagsConfiguration notJson = Flags(true, new FeatureFlagPayload { type = "string", value = "1.2.3" });

            Assert.AreSame(AbgenSidecarPin.BUILT_IN, AbgenSidecarPin.Resolve(notJson, TARGET, out string? wrongType));
            Assert.IsNotNull(wrongType);
        }
    }
}
