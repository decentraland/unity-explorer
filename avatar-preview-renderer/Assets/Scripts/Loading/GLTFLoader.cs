using System;
using System.Linq;
using System.Threading.Tasks;
using Data;
using DCL.GLTFast.Wrappers;
using GLTFast;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace Loading
{
    public static class GLTFLoader
    {
        public static async Task<LoadedModel> LoadModel(BodyShape bodyShape, EntityDefinition entityDefinition,
            Transform parent)
        {
            var representation = entityDefinition[bodyShape];

            var importer = new GltfImport(
                downloadProvider: new BinaryDownloadProvider(representation.Files),
                materialGenerator: new ToonMaterialGenerator()
            );

            var importSettings = new ImportSettings
            {
                NodeNameMethod = NameImportMethod.OriginalUnique,
                AnisotropicFilterLevel = 0,
                GenerateMipMaps = false,
                AnimationMethod = AnimationMethod.None,
            };

            var file = representation.Files[representation.MainFile];

            Debug.Log($"Loading GLB: {representation.MainFile} - {file}");

            var success = await importer.Load(file, importSettings);

            if (success)
            {
                var root = new GameObject(entityDefinition.Category);
                root.SetActive(false);
                root.transform.SetParent(parent, false);

                var instantiator = new GameObjectInstantiator(importer, root.transform);
                await importer.InstantiateSceneAsync(instantiator);

                Sanitize(root.transform);

                Debug.Log($"GLB loaded: {representation.MainFile}");

                return new LoadedModel(entityDefinition, root, importer, ModelMetrics.Measure(root, importer));
            }

            throw new Exception($"Failed to load GLB: {representation.MainFile}");
        }

        public static async Task<LoadedFacialFeature> LoadFacialFeature(BodyShape bodyShape,
            EntityDefinition entityDefinition)
        {
            var rep = entityDefinition[bodyShape];

            var mainTexture = await LoadTexture(rep.Files[rep.MainFile]);
            if (!mainTexture) throw new Exception($"Failed to load texture {rep.Files[rep.MainFile]}");

            var maskTexture = rep.Files.Count == 2
                ? await LoadTexture(rep.Files[rep.Files.Keys.First(x => x != rep.MainFile)])
                : null;

            return new LoadedFacialFeature(entityDefinition, mainTexture, maskTexture);

            async Awaitable<Texture2D> LoadTexture(string file)
            {
                using var webRequest = UnityWebRequestTexture.GetTexture(file, true);

                await webRequest.SendWebRequest();

                if (webRequest.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"Failed to load texture {file}: {webRequest.error}");
                    return null;
                }

                return DownloadHandlerTexture.GetContent(webRequest);
            }
        }

        /// <summary>
        /// Loads an emote's clips, prop and audio. With <paramref name="social"/>, the clips, loop and
        /// audio are that social emote animation's, including the clip for the other avatar.
        /// </summary>
        public static async Awaitable<LoadedEmote> LoadEmote(BodyShape bodyShape, EntityDefinition entityDefinition,
            Transform propParent, [CanBeNull] SocialEmoteAnimation social)
        {
            var rep = entityDefinition[bodyShape];

            var importer = new GltfImport(
                materialGenerator: new DecentralandMaterialGenerator("DCL/Scene", true),
                downloadProvider: new BinaryDownloadProvider(rep.Files)
            );

            var importSettings = new ImportSettings
            {
                NodeNameMethod = NameImportMethod.OriginalUnique,
                AnisotropicFilterLevel = 0,
                AnimationMethod = AnimationMethod.Legacy,
                GenerateMipMaps = false,
            };

            var file = rep.Files[rep.MainFile];

            Debug.Log($"Loading Emote: {rep.MainFile} - {file}");

            var success = await importer.Load(file, importSettings);

            AudioClip audioClip = null;

            // TODO: Clean this up cmon
            // A social emote animation plays the audio it names and none otherwise, as Babylon does.
            var audioFile = social != null
                ? string.IsNullOrEmpty(social.audio)
                    ? default
                    : rep.Files.FirstOrDefault(kvp =>
                        kvp.Key.Equals(social.audio, StringComparison.OrdinalIgnoreCase)
                        || kvp.Key.EndsWith("/" + social.audio, StringComparison.OrdinalIgnoreCase))
                : rep.Files.FirstOrDefault(kvp =>
                    kvp.Key.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                    kvp.Key.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
                    kvp.Key.EndsWith(".wav", StringComparison.OrdinalIgnoreCase));
            if (audioFile.Key != null)
            {
                Debug.Log($"Loading audio clip: {audioFile.Key} - {audioFile.Value}");

                var audioType = AudioType.UNKNOWN;


                if (audioFile.Key.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                    audioType = AudioType.MPEG;

                if (audioFile.Key.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    audioType = AudioType.WAV;

                if (audioFile.Key.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
#if UNITY_WEBGL && !UNITY_EDITOR
                    // WebGL refuses to stream OGGVORBIS; the MPEG path hands the bytes to the browser's decodeAudioData, which sniffs the real format.
                    audioType = AudioType.MPEG;
#else
                    audioType = AudioType.OGGVORBIS;
#endif

                using var www = UnityWebRequestMultimedia.GetAudioClip(audioFile.Value, audioType);
                await www.SendWebRequest();

                if (www.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"Failed to download audio clip {audioFile.Key}: {www.error}");
                }
                else
                {
                    audioClip = DownloadHandlerAudioClip.GetContent(www);

                    // On WebGL the browser decodes the clip after GetContent returns.
                    while (audioClip != null && audioClip.loadState == AudioDataLoadState.Loading)
                        await Awaitable.NextFrameAsync();

                    if (audioClip == null || audioClip.loadState == AudioDataLoadState.Failed)
                    {
                        Debug.LogError($"Failed to decode audio clip {audioFile.Key}");

                        if (audioClip != null)
                            Object.Destroy(audioClip);

                        audioClip = null;
                    }
                }
            }

            if (success)
            {
                var clips = importer.GetAnimationClips();
                var looping = social?.loop ?? (entityDefinition.Flags & EntityFlags.Looping) != 0;
                Debug.Log($"Loaded emote: {rep.MainFile} with clips: {clips.Length}");
                
                AnimationClip avatarClip, propClip, otherClip;

                try
                {
                    (avatarClip, propClip, otherClip) =
                        social != null ? SelectSocialClips(clips, social) : ExtractClips(clips);
                }
                catch
                {
                    // An animation the page named may match no clip; the import is released with the load.
                    importer.Dispose();
                    if (audioClip != null) Object.Destroy(audioClip);
                    throw;
                }
                GameObject prop = null;
                Animation propAnim = null;
                
                avatarClip.wrapMode = looping ? WrapMode.Loop : WrapMode.Clamp;

                if (otherClip != null)
                {
                    // Restarted with the avatar's clip, as the prop is, under the same state name.
                    otherClip.wrapMode = WrapMode.Clamp;
                    otherClip.name = entityDefinition.URN;
                }

                if (propClip != null)
                {
                    // Avatar animation controls prop clip so we don't auto loop it
                    propClip.wrapMode = WrapMode.Clamp;

                    // We have a prop we need to deal with
                    Debug.Log("Lading emote prop");
                    prop = new GameObject("emote");
                    prop.SetActive(false);
                    prop.transform.SetParent(propParent, false);
                    propAnim = prop.AddComponent<Animation>();
                    propClip.name = entityDefinition.URN;
                    propAnim.AddClip(propClip, entityDefinition.URN);
                    propAnim.clip = propClip;

                    await importer.InstantiateMainSceneAsync(prop.transform);

                    Sanitize(prop.transform);
                }

                var metrics = prop != null
                    ? ModelMetrics.Measure(prop, importer)
                    : ModelMetrics.Empty;

                return new LoadedEmote(entityDefinition, avatarClip, audioClip, prop, propAnim, importer, metrics, otherClip);
            }

            importer.Dispose();
            if (audioClip != null) Object.Destroy(audioClip);
            throw new NotSupportedException($"Failed to load emote: {rep.MainFile}");
        }

        private static (AnimationClip avatarClip, AnimationClip propClip, AnimationClip otherClip) SelectSocialClips(
            AnimationClip[] clips, SocialEmoteAnimation social)
        {
            var names = new string[clips.Length];
            for (var i = 0; i < clips.Length; i++) names[i] = clips[i].name;

            var (avatar, other, prop) = social.SelectClips(names);

            if (avatar < 0)
                throw new InvalidOperationException(
                    $"No clip for the social emote animation {social.AvatarAnimation} among: {string.Join(", ", names)}");

            return (clips[avatar], prop >= 0 ? clips[prop] : null, other >= 0 ? clips[other] : null);
        }

        private static (AnimationClip avatarClip, AnimationClip propClip, AnimationClip otherClip) ExtractClips(AnimationClip[] clips)
        {
            // Note, some GLB's just don't have an animation that ends with _Avatar, because of course they bloody don't.
            // Even though conventions say they should: https://docs.decentraland.org/creator/emotes/props-and-sounds/#naming-conventions
            // Like this one: urn:decentraland:matic:collections-v2:0xb5e24ada4096b86ce3cf7af5119f19ed6089a80b:0
            // Conventions are often not followed, so we try to figure out which clip is which
            
            // Conventions (if it's just one clip, it's the avatar clip)
            var avatarClip = clips.Length == 1 ? clips[0] : clips.FirstOrDefault(c => c.name.EndsWith("_Avatar", StringComparison.OrdinalIgnoreCase));
            var propClip = clips.Length == 1 ?
                null :
                clips.FirstOrDefault(c => c.name.EndsWith("_Prop", StringComparison.OrdinalIgnoreCase));

            // If the prop clip was found but the avatar clip was not, we can infer that the avatar clip is
            // the one that isn't the prop clip
            if (avatarClip == null && propClip != null)
            {
                avatarClip = clips.FirstOrDefault(c => c != propClip);
            }
            
            // If the avatar clip was found, but the prop clip wasn't, we can infer that the prop clip is
            // the one that isn't the avatar clip
            if (avatarClip != null && propClip == null && clips.Length == 2)
            {
                propClip = clips.FirstOrDefault(c => c != avatarClip);
            }
            
            if (avatarClip == null) throw new InvalidOperationException("Failed to determine animation clip assignment from names: " + clips.Select(c => c.name).Aggregate((a, b) => a + ", " + b));
            
            return (avatarClip, propClip, null);
        } 
        
        /// <summary>
        /// Examples of urns that need this:
        ///
        /// urn:decentraland:matic:collections-v2:0xee8ae4c668edd43b34b98934d6d2ff82e41e6488:0
        /// urn:decentraland:matic:collections-v2:0xee8ae4c668edd43b34b98934d6d2ff82e41e6488:5
        /// </summary>
        private static void Sanitize(Transform root)
        {
            // If the wearable has 2 root objects they get placed under a Scene object, and we don't want that
            if (root.childCount == 1 && root.GetChild(0).name == "Scene")
            {
                var sceneChild = root.GetChild(0);

                while (sceneChild.childCount > 0)
                {
                    var child = sceneChild.GetChild(0);
                    child.SetParent(root, true);
                }

                Object.Destroy(sceneChild.gameObject);
            }

        }
    }
}
