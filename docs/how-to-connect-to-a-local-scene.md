# How to Connect to a Local Scene (Unity Editor / Custom Build / Latest Released Build)

## Installing NodeJS

1. Download the installer from here: [https://nodejs.org/en](https://nodejs.org/en)
2. Press next in all steps. If it asks you whether to "install tools for native modules", install it too.
3. Open a console (cmd or powershell) and type `node -v` to check that it is correctly installed.

## Running the scene

**1. Download the desired SDK7 scene:** e.g. [SDK7 Scene Template](https://github.com/decentraland/sdk7-scene-template) / [Any scene from SDK7 Test Scenes](https://github.com/decentraland/sdk7-test-scenes/blob/main/scenes/54,-55-Testing-3d-models/) / [Any scene from the Goerli Plaza Test Scenes](https://github.com/decentraland/sdk7-goerli-plaza/tree/main/Shark-animation). This is the source code of the scene you will modify and run.

**2. Run the scene locally:** Open a console at the root of the scene folder and run `npm i` (alternatively if you run `npm i @dcl/sdk@latest` you can make sure you are using the latest SDK released version). Once it finishes, execute `npm run start -- --explorer-alpha` (on Windows it may need to be `npm run start '--' --explorer-alpha`). This will create the compiled bin file in `sdk7-scene-template/bin/`.

**3. The Latest Released Build of the Explorer opens:** The command ran in step 2 ends up opening the **Latest Released Build** (that gets downloaded by the launcher) and connects it to the locally running scene. If you want to test the scene with the latest released build of the Explorer then next steps are not needed.

**4. Close the Launcher / Explorer that auto-opened:** Since you will be connecting to it with Unity Editor or a custom build. Keep the console open.

**Note: Modify the scene's code to your liking:** Modify the code files inside `sdk7-scene-template/src/` according to your needs and it will be automatically updated on the connected Explorer. Remember that you have the [SDK Documentation](https://docs.decentraland.org/creator/) available to learn how to implement each component from the SDK side.

### (Optional) Run a local test environment with several scenes (AKA SDK Workspace)

For example you could be interested in testing some scenes from the [SDK Goerli Plaza Test Scenes](https://github.com/decentraland/sdk7-goerli-plaza) and you want to run some/all of them together.

1. Clone the [sdk7-goerli-plaza](https://github.com/decentraland/sdk7-goerli-plaza) repo.
2. Modify the `dcl-workspace.json` file in order to have ONLY the list of scene paths that you want to test. For example:

```json
{
  "folders": [
    {
      "path": "advanced-avatar-swap"
    },
    {
      "path": "avatar-swap"
    },
    {
      "path": "Cube"
    }
  ]
}
```

3. In the console, run `npm i` and then `npm run start -- --explorer-alpha` (on Windows it may need to be `npm run start '--' --explorer-alpha`) to run the workspace locally.

## Connecting Unity Editor to the scene

1. Set the Main Scene Loader -> Startup Config -> Initial Realm to "Localhost".
2. Set the initial position to one of the locally running scene.
3. Models load as local asset bundles or raw GLTFs as described in [Local asset bundles](#local-asset-bundles); there is no Editor switch for it. Note: edits to a `.glb` file are picked up on `/reload` even though the dev server's content hash is path-based (and so unchanged across content edits) — `ECSReloadScene` drains the asset caches eagerly on every LSD reload to force fresh loads.
4. Hit PLAY and the editor should connect to the locally running scene.

## Connecting a custom build to the scene

Custom builds can be just locally built executables or for example the PR builds exposed by the CI.

Run the build from a console/terminal specifying the needed parameters, for example:

### Windows

```
"C:\Users\[YOUR-USER]\Downloads\Decentraland_windows64\Decentraland.exe" --realm http://127.0.0.1:8000 --position 0,0 --local-scene true --debug --skip-version-check true
```

### macOS

```
open Decentraland.app --args --realm http://127.0.0.1:8000 --position 0,0 --local-scene true --debug --skip-version-check true
```

## Multiplayer in a local scene

Local scene development runs **two transports at once**, and both are on by default:

| Traffic | Transport |
|---|---|
| Player state — movement, emotes, teleports, profile-version announcements | **Pulse** (`pulse-server.decentraland.org`) |
| Scene Messages — the SDK `MessageBus`, and client↔client CRDT sync | **LiveKit**, via the local gatekeeper scene room |

So two Explorers pointed at the same `npm run start` server see each other move *and* exchange scene
messages. Nothing was removed to make this work — the gatekeeper room is still there.

**Concurrent dev processes stay isolated.** Pulse has no rooms; it partitions by an exact realm
string, and each local session derives one from the preview entity id its dev server serves
(`lsd:b64-…`). Two scenes running out of two different project folders — or the same folder on two
machines — land in different realms and never see each other. Nothing is exchanged to arrange this:
every party derives the same key from the same id. The full contract, including the hashed form used
when the key would exceed 255 characters, is in [Pulse → Realm](pulse.md#realm--pulserealm).

Because the id is path-based, the realm survives content edits, `/reload`, and restarting the dev
server. Editing your scene does not reshuffle who you can see.

### Things worth knowing

- **The scene must sit inside Genesis City bounds** (`-150,-150` to `163,158`). Pulse rejects parcel
  indices outside them and disconnects the peer, so player state would silently stop syncing. The
  client logs a warning naming the parcel if it detects this. (`sdk-commands` refuses to start such a
  scene in the first place.)
- **Pulse needs to reach the internet.** If it is unreachable — or the local dev server is — the
  client logs a warning, falls back to LiveKit only, and carries on. Local scene development keeps
  working exactly as it did before Pulse.
- **`--pulse false` opts out**, restoring the LiveKit-only behaviour:

```
Decentraland.exe --realm http://127.0.0.1:8000 --position 0,0 --local-scene true --debug --pulse false
```

- **Authoritative-server previews are on Pulse too.** bevy-headless gained a Pulse transport in
  server mode ([bevy-explorer #1137](https://github.com/decentraland/bevy-explorer/pull/1137) — the
  `@next` engine; `@latest` predates it), so an authoritative-server scene joins the same derived
  realm as its clients. Older engines have no Pulse in server mode
  (decentraland/sdk-multiplayer-server#132) and stay on LiveKit.

## Using your own local backend

While the realm is a loopback address (`localhost`, `127.0.0.1`), the scene can use `http://` and `ws://` addresses of your machine and local network, e.g. `http://localhost:3000`. `fetch` can also read files of your machine by a `file:///` address, e.g. `file:///C:/data/config.json`, with `GET` only. With any other realm only public `https://` and `wss://` addresses are available, as in production; images can also have a public `http://` address.

Pick a port that the client and its tools don't use: `1473`, `5147`, `8123`-`8132`, `13000` and, when `--mcp-port` is set, that port and the 9 following ones are refused.

## Local asset bundles

With the `alfa-lsd-forced-ab` feature flag on, a local scene is previewed with real asset bundles: the explorer launches an embedded
[abgen](https://github.com/decentraland/abgen) sidecar (on the first run it downloads a pinned,
checksum-verified binary — no abgen installation or `ABGEN_*` environment setup is needed), fetches
the scene's asset-bundle manifest from it (the sidecar converts the scene's GLBs just-in-time) and
downloads bundles from the same server. Wearables/emotes keep working — the sidecar answers with
the production registry's records and streams their bundles from the production abgen-cdn. See
[`abgen-sidecar.md`](abgen-sidecar.md) for the architecture.

**Every failure degrades the scene to raw GLTFs, never to a broken scene.** If the binary cannot
be downloaded, the server does not start (or its port is held by something else), the scene's
manifest cannot be fetched, or the server dies mid-session, the scene loads its raw GLTFs instead
— whole-scene when the server is unavailable, per file when a single bundle fails to convert or
load. A server that dies mid-session also leaves wearables, emotes and LODs unavailable until
relaunch. The scene dev console's AB tab opens itself and says what happened and why (the summary
starts with `RAW GLTFs — <reason>`, and per-file fallbacks show as `FAILED <file> — … loaded as raw
GLTF`); the sidebar's AB button stays lit until the tab has been looked at. The `HIGHLIGHT SOURCES`
button in the tab tints bundle-sourced objects green and raw-GLTF ones red.

The `alfa-lsd-forced-ab` feature flag is read at startup; off or unreachable means raw GLTFs and
no sidecar. There is no `--local-ab` argument or Editor checkbox any more (Creator Hub's
`local-ab=true` is still accepted and ignored). With the flag on, the opt-out is:

```
--lsd-raw-gltf
```

It skips the sidecar entirely and loads the scene's raw GLTFs, the pre-asset-bundle behaviour. To
inspect the *fallback* path instead (sidecar wanted but failing), hold its port before launching
(`python3 -m http.server 5147 --bind 127.0.0.1`).

In the Unity Editor (Initial Realm = Localhost) the same applies: the client launches its embedded
sidecar on abgen's default loopback port (5147) and wires the URL override itself.

For abgen development itself, drop a binary at `StreamingAssets/abgen` (`abgen.exe` on Windows):
it is used whenever no pinned install exists.

## Modifying the scene

You can work with the scene using an editor like VSCode as explained here: [SDK 101](https://docs.decentraland.org/creator/development-guide/sdk7/sdk-101/)

If you change the source code of the scene (subfolder `src`, `index.ts` for example) you should see how those changes are replicated in Unity after some seconds.

If you want to change other data, like the parcels of the scene, you would modify the `scene.json` file and then stop the scene in the console (press Control+C in the console), and run it again.
