# Local asset bundles via the abgen sidecar

**Pinned:** abgen v0.28.2 built in, replaceable by the `alfa-abgen-sidecar-pin` feature flag · **Gated** by the `alfa-lsd-forced-ab` feature flag, read at startup
(off or unreachable means raw GLTFs and no sidecar); no Editor switch, no opt-in argument (Creator
Hub's legacy `local-ab=true` is accepted and ignored); `--lsd-raw-gltf` is the opt-out and skips the
sidecar entirely · **Guarantee:** every scene-model failure — install, launch, manifest, a single
file, the server dying later — degrades to raw GLTFs and is reported on the AB tab. If the server
dies mid-session, wearables, emotes and LODs stay unavailable until relaunch.

## Architecture

`AbgenSidecar` (Global/Dynamic) runs the abgen JIT server as a supervised localhost child on
abgen's **default bind** (`127.0.0.1:5147`) — the endpoint is deliberately not exported, because
abgen's `HTTP_SERVER_HOST`/`HTTP_SERVER_PORT` are generic names that would leak into every child
process spawned afterwards; a second local-scene instance loses the port and its scene degrades
to raw GLTFs. Everything else is env-configured (preview content server as `ABGEN_CATALYST_URL`,
`ABGEN_UPSTREAM_AB_CDN` read-through, `ABGEN_UPSTREAM_AB_REGISTRY` pass-through, `ABGEN_JIT_CONTENT_DIGEST=1` so edits reconvert under the
preview server's path-derived hashes, persistent disk cache under `persistentDataPath/abgen-lsd`,
and `ABGEN_GPU_BACKEND=off` — see below), health-checked, restarted up to 3× on unexpected exit.

The lifecycle is owned end to end by `MainSceneLoader` and is deliberately **serial where it
matters**: in local scene development with local asset bundles on (the default),
**`AbgenSidecarBootstrap`** is constructed and its `StartAsync` *awaited under the splash screen,
before the URL sources are built*. It resolves the realm directly from the launch settings (LSD is
only entered with a web-scheme realm param or the editor's Localhost preset), downloads the pinned
binary when absent (`EnsurePinnedBinaryAsync` — the AB panel is auto-opened so the wait is
visible), creates the sidecar (`TryCreate`), launches it and polls it to health (`StartAsync`).
Only when it returns `true` — the server is provably serving — is its base URL passed into the URL
sources as the optimized-assets override; on `false` the override is never set and
`BootstrapContainer.UseLocalAssetBundles` is false for everything built afterwards, so the session
is wired for raw GLTFs (manual LSD manifest, GLTF lane) — every failure path inside `StartAsync`
records its reason on `AbgenConversionMetrics` (`OnRawGltfFallback`) on the way out. The whole-scene warm-up
then runs in the background (`WarmUpTask`), overlapping the rest of boot. The child is killed on
dispose (`MainSceneLoader.Shutdown()`, registered as a quit-cleanup candidate). In every other
mode no sidecar object is ever constructed.

The sidecar's base URL becomes the optimized-assets source
(`AssetBundlesCDN` / `LodGeneratorCDN` / `AssetBundleRegistry`): the server JIT-converts the local
scene and answers everything else — wearables, emotes, LODs, registry records — from the base
domain's upstream (`abgen-cdn.<base domain>` and `asset-bundle-registry-abgen.<base domain>`, both named by the explorer) via its
built-in CDN read-through and registry pass-through, so no lane
loses content. The loading flow is untouched: bundles stream over loopback via
`DownloadHandlerAssetBundle` directly into native memory (no managed copies), requested on the
standard v25+ hash-in-path lane (`{version}/{sceneID}/{hash}`). Deps digests are skipped in LSD
(`SceneAssetBundleDigestsLoader` takes `isLocalSceneDevelopment`): LSD hashes are path-derived and
unique per file, so the collisions digests disambiguate cannot occur, and skipping the second
manifest download removes ~3 s of scene-entry latency against a JIT-revalidating server.

At boot the warm-up (`WarmUpLocalSceneAsync`) resolves the scene entity from the realm (`/about`
`scenesUrn`, falling back to `localSceneParcels` + `POST /entities/active`) and requests its
manifest, which makes abgen convert the whole scene in one pass — parallelized across files since
v0.16.0 (bounded file-level workers overlap one file's single-threaded fetch/parse/BC5/IO
phases with another file's core-parallel BC7 encode; `ABGEN_JIT_FILE_CONCURRENCY` caps the workers);
`/progress/{entity}` is polled into `AbgenConversionMetrics` for the AB Conversion debug panel.

**CPU encoder pin**: with no backend pinned abgen auto-tries its GPU BC7/BC5 encoder, and arming
CUDA costs ~60 s before the HTTP listener binds (measured on an RTX 3060: 63.6 s/59.0 s unpinned,
1.03 s with `ABGEN_GPU_BACKEND=off`) — far past the health timeout, so the sidecar was killed
before it ever answered. The CPU encoder is the reference the GPU path is qualified against, so
bundles stay byte-identical; the pin trades encode throughput for a usable startup.

**IL2CPP-safe process control**: `System.Diagnostics.Process` cannot spawn in player builds
(Win32Exception "Native error= Success"), so the child is held as a raw OS handle/pid — Windows
uses `CreateProcessW` with `CREATE_NO_WINDOW`, macOS/Linux the `DclProcesses` native plugin
(`posix_spawnp`) plus libc `kill`/`chmod`; liveness is a poll (`WaitForSingleObject` /
`kill(pid, 0)`), not the managed `Exited` event. Only the editor keeps the managed `Process`
path (with drained stdout/stderr pipes).

Measured (Linux x86_64, CPU encoder): cold whole-entity JIT 0.8s (2-GLB scene) / 5.3s (24-GLB,
12MB); warm disk-cache hits <1ms; server RSS ~16MB idle, 130–435MB peak during converts. v0.16.0's
per-file parallelization cut cold whole-scene conversion by ~30 s on an M-series Mac against a real
scene (the single-threaded valleys between BC7 bursts now overlap); peak RSS runs higher since up to
`ABGEN_JIT_FILE_CONCURRENCY` files (default `min(4, cores)`) decode concurrently.

## Binary acquisition

The binary is never embedded in the build. On first run `AbgenSidecarBootstrap` downloads the
**pinned release** into `persistentDataPath/abgen/bin/{version}/`, verified against the pin's
sha256, then starts the sidecar in the same session; download progress lands in the
AB panel as milestone rows (25% steps). Only the pinned version is ever executed — upgrading
abgen requires a deliberate pin+checksum change, so a compromised GitHub release
cannot propagate to users on its own. `StreamingAssets/abgen(.exe)` acts as an explicit developer
override when no pinned install exists.

### Changing the pin without a client release

The pin (`AbgenSidecarPin`) is a version plus the sha256 of its archive per release target. The one
compiled into the client is the default. The `alfa-abgen-sidecar-pin` feature flag replaces it when
it is on and its `config` variant carries a json payload:

```json
{
  "version": "0.28.2",
  "sha256": {
    "x86_64-pc-windows-gnu": "<sha256>",
    "aarch64-apple-darwin": "<sha256>",
    "x86_64-apple-darwin": "<sha256>",
    "x86_64-unknown-linux-gnu": "<sha256>"
  }
}
```

The checksums are the `abgen-v{version}-{target}.tar.gz` lines of that release's `SHA256SUMS.txt`.
The flag is read once at startup, with the same fetch as `alfa-lsd-forced-ab`.

- The built-in pin stays in place when the flag is off or unreachable, the version is not a plain
  `x.y.z`, or the payload has no valid sha256 for the running platform. A payload that was ignored
  is reported on the AB tab with its reason.
- Installing a pin removes every other installed version, so moving the flag between versions
  downloads the archive again on the next local-scene launch.
- A sidecar of another version left running by another client is not adopted, as with a built-in
  pin change.
- The archive is verified against the flag's checksum, so the flag decides which abgen release a
  client runs. Edit access to it carries the trust a pin bump in code review had before.

**Boot holds on the warm-up**: the scene's bundles-vs-GLTFs verdict is made once, at the scene's
first manifest request, and a failure is cached for the session (`IrrecoverableFailures`). So
`MainSceneLoader` awaits `AbgenSidecarBootstrap.WarmUpTask` before loading the starting realm
(which is what starts scene loading), so the first manifest request lands on converted bundles
rather than a server mid-conversion; the warm-up's outcome carries no signal (a healthy server
JIT-converts per request regardless), and the task is pre-completed when the server never came
up. First run therefore enters the world with bundles already served; outside LSD no sidecar
exists and boot is unaffected. Both waits — the serial health launch and this hold —
are absorbed under the splash screen, before the authentication screen.

## Degrading to raw GLTFs

The scene must load whatever happens to the sidecar, so every failure has a raw-GLTF answer:

- **Server never comes up** (no release for the platform, download or checksum failure, launch
  that never answers, port held by a foreign or mismatched server): `AbgenSidecarBootstrap`
  records the reason and `MainSceneLoader` passes `useLocalAssetBundles: false` into
  `BootstrapContainer` — everything built afterwards is wired for raw GLTFs.
- **Scene manifest cannot be fetched** from a healthy server: `LoadSceneDefinition(List)System`
  leaves the manifest `FAILED`, `PrepareGltfAssetLoadingSystem` routes every container of the scene
  to the raw-GLTF lane (whole-scene degrade, no per-asset round trips), and the reason is recorded.
- **A single bundle fails** (the converter skipped the file, the bundle has no GameObject, or the
  server died after the manifest was served): `CreateGltfAssetFromAssetBundleSystem`, built with
  `rawGltfFallback` in LSD, re-issues the request as a `GetGLTFIntention` on the same promise
  entity — the bundle lane's intention and result are dropped and a fresh `StreamableLoadingState`
  is installed so deferred loading admits it like any new request. The file shows as `FAILED` on the
  AB tab.
- **Scene emotes** (`*_emote.glb` in the scene's content, from the player, `triggerSceneEmote` or an
  SDK `AvatarShape`) follow the same rules: `LoadSceneEmotesSystem` requests the emote's bundle from
  the sidecar when the scene manifest was fetched, and loads the raw GLB directly when it was not.
  When the bundle fails, `FinalizeEmoteLoadingSystem` replaces its promise with a raw-GLB one for the
  same emote (`SceneEmoteRawGltfFallback`) and the file shows as `FAILED` on the AB tab.
- **Server dies mid-session** and supervision gives up (3 restarts): the dead port makes every
  bundle request fail fast, the per-file fallback above loads the scene's raw files, and the reason
  is recorded. Wearables, emotes, LODs and registry lookups still resolve to the dead port and have
  no fallback; they stay unavailable until relaunch.

The recorded reason is `AbgenConversionMetrics.RawGltfFallbackReason`: the AB tab's summary leads
with `RAW GLTFs — <reason>`, the tab opens itself, never auto-closes while degraded, and the
sidebar AB button stays lit until the tab has been looked at.

## Visibility

The scene dev console's AB tab mirrors `/progress/{entity}` live: the summary shows the server's
authoritative `converted/total` counter, per-file rows show whatever the 500 ms poll catches
(backfilled to the full census when the manifest lands), and milestone rows mark every lifecycle
moment — download progress, installed, warm-up started, READY in Ns, already-warm, server-side
failures (manifest exitCode), sidecar failed. The sidebar AB button pulses while conversion runs
and stays lit after unseen failures. The panel **opens itself** when long-running work starts
(consumable open-request on `AbgenConversionMetrics`, consumed by `DebugMenuController`) and
**closes itself** a few seconds after a clean READY — any failure keeps it open, and a manual
toggle cancels the automation. A CLEAR CACHE button empties the local bundle cache; a HIGHLIGHT
SOURCES toggle tints scene objects green (bundle-sourced) or red (raw-GLTF roots).

## Verification

- `AbgenSidecarShould` — reserves and starts the sidecar exactly as the production flow does, JIT-converts a real
  2-GLB scene via the manifest lane, fetches a bundle through `UnityWebRequestAssetBundle` (the
  client's real consumption path) and verifies Dispose kills the listener. Green on v16 (14.9s).
- macOS player (M-series): full first-run flow — download, install, launch, whole-scene
  conversion, bundles served — verified by QA/dev testing on this branch.
