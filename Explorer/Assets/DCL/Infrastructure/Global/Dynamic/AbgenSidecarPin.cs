using DCL.FeatureFlags;
using System;
using System.Collections.Generic;

namespace Global.Dynamic
{
    /// <summary>
    ///     The abgen release the sidecar runs: a version and the sha256 of its archive per release target.
    ///     <see cref="BUILT_IN" /> ships with the client. The <see cref="FeatureFlagsStrings.ABGEN_SIDECAR_PIN" />
    ///     feature flag can replace it without a client release, and has to carry the checksums with the version:
    ///     the archive is still verified before it is installed, so a release cannot be swapped under a pin, but
    ///     whoever can edit the flag decides which release that is.
    ///     A payload that is absent, malformed or has no checksum for this platform leaves the built-in pin in
    ///     place, so a bad flag edit degrades to the release this client was shipped with rather than to no sidecar.
    /// </summary>
    public sealed class AbgenSidecarPin
    {
        private const int SHA256_HEX_LENGTH = 64;
        private const int VERSION_PARTS = 3;
        private const int MAX_VERSION_PART_DIGITS = 5;

        public static readonly AbgenSidecarPin BUILT_IN = new (
            "0.28.2",
            new Dictionary<string, string>
            {
                ["x86_64-pc-windows-gnu"] = "63827980bfd8b5615aebada707468a9d25ef1bd23c4ea5bd854e0e1e75aa68b1",
                ["aarch64-apple-darwin"] = "3bcb23bedf610965edeaa7b0edbc9b54a2677dc9bb147c0800221cb52d1b255d",
                ["x86_64-apple-darwin"] = "5db73b3393786311fa8807c0759f2c2f7f2f2231865dd3717ec4773162d81348",
                ["x86_64-unknown-linux-gnu"] = "0671e259110c05383ad91120fb0ab364aa749dfed5e95e00633f061017f401d2",
            },
            true);

        private readonly IReadOnlyDictionary<string, string> sha256ByTarget;

        public string Version { get; }

        /// <summary>True for the pin compiled into this client, false for one taken from the feature flag.</summary>
        public bool IsBuiltIn { get; }

        private AbgenSidecarPin(string version, IReadOnlyDictionary<string, string> sha256ByTarget, bool isBuiltIn)
        {
            Version = version;
            this.sha256ByTarget = sha256ByTarget;
            IsBuiltIn = isBuiltIn;
        }

        /// <summary>The lowercase sha256 of this pin's archive for <paramref name="target" />; false when the pin has none.</summary>
        public bool TryGetSha256(string target, out string sha256) =>
            sha256ByTarget.TryGetValue(target, out sha256!);

        /// <summary>
        ///     The pin for this session: the flag's when it carries a usable one for <paramref name="target" />,
        ///     otherwise <see cref="BUILT_IN" />. <paramref name="rejection" /> is non-null only when the flag
        ///     carried a payload that was not used, and says why.
        /// </summary>
        /// <param name="flags">Null when the feature flags could not be fetched</param>
        /// <param name="target">The release target of this platform, null when abgen has none for it</param>
        public static AbgenSidecarPin Resolve(FeatureFlagsConfiguration? flags, string? target, out string? rejection)
        {
            rejection = null;

            if (flags == null || !flags.IsEnabled(FeatureFlagsStrings.ABGEN_SIDECAR_PIN))
                return BUILT_IN;

            if (!flags.TryGetJsonPayload(FeatureFlagsStrings.ABGEN_SIDECAR_PIN, FeatureFlagsStrings.CONFIG_VARIANT, out RemoteConfig? config))
            {
                rejection = $"the flag has no readable \"{FeatureFlagsStrings.CONFIG_VARIANT}\" json payload";
                return BUILT_IN;
            }

            return Resolve(config, target, out rejection);
        }

        public static AbgenSidecarPin Resolve(RemoteConfig? config, string? target, out string? rejection)
        {
            rejection = null;

            if (config == null)
            {
                rejection = "the payload is empty";
                return BUILT_IN;
            }

            // The version is spliced into a download URL and an install path, so only a plain x.y.z is accepted.
            if (!IsPlainVersion(config.version))
            {
                rejection = "the version is not of the form x.y.z";
                return BUILT_IN;
            }

            // Nothing is installed without a release target, whichever pin applies.
            if (target == null)
                return BUILT_IN;

            if (config.sha256 == null || !config.sha256.TryGetValue(target, out string? sha256) || !IsSha256(sha256))
            {
                rejection = $"the payload has no sha256 for {target}";
                return BUILT_IN;
            }

            return new AbgenSidecarPin(config.version!, new Dictionary<string, string> { [target] = sha256!.ToLowerInvariant() }, false);
        }

        private static bool IsPlainVersion(string? version)
        {
            if (string.IsNullOrEmpty(version)) return false;

            string[] parts = version!.Split('.');

            if (parts.Length != VERSION_PARTS) return false;

            foreach (string part in parts)
            {
                if (part.Length is 0 or > MAX_VERSION_PART_DIGITS) return false;

                foreach (char c in part)
                    if (c is < '0' or > '9')
                        return false;
            }

            return true;
        }

        private static bool IsSha256(string? value)
        {
            if (value is not { Length: SHA256_HEX_LENGTH }) return false;

            foreach (char c in value)
                if (!Uri.IsHexDigit(c))
                    return false;

            return true;
        }

        // alfa-abgen-sidecar-pin payload:
        // {"version":"0.28.2","sha256":{"x86_64-pc-windows-gnu":"…","aarch64-apple-darwin":"…","x86_64-apple-darwin":"…","x86_64-unknown-linux-gnu":"…"}}
        // The checksums are the release's SHA256SUMS.txt entries for abgen-v{version}-{target}.tar.gz.
        [Serializable]
        public class RemoteConfig
        {
#pragma warning disable UAC1001 // Newtonsoft-only feature-flag payload (TryGetJsonPayload -> JsonConvert); Unity serialization never reads this class.
            public string? version;
            public Dictionary<string, string>? sha256;
#pragma warning restore UAC1001
        }
    }
}
