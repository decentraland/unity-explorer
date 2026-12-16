using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Data;
using DCL.Rendering.RenderGraphs.RenderFeatures.AvatarOutline;
using JetBrains.Annotations;
using Rendering;
using Services;
using SpringBones;
using UnityEngine;
using UnityEngine.Assertions;
using UnityEngine.Serialization;
using Utils;

namespace Loading
{
    public class AvatarLoader : MonoBehaviour
    {
        // The armature a social emote's clip for the other avatar animates, by the emote file's name.
        private const string OTHER_ARMATURE_NAME = "Armature_Other";

        // #c9c9c9, the Babylon preview's skin for the other avatar.
        private static readonly Color OTHER_AVATAR_SKIN = new(201f / 255f, 201f / 255f, 201f / 255f);

        [SerializeField] private Camera mainCamera;

        [FormerlySerializedAs("emoteEventReceiver")] [SerializeField]
        private EmoteAnimationController emoteAnimationController;

        [SerializeField] private Animation avatarAnimation;
        [SerializeField] private Transform avatarRootBone;
        [SerializeField] private Transform[] avatarBones;
        [SerializeField] private SpringBonesDriver springBonesDriver;

        [Header("Highlight"), SerializeField] private bool setsHighlight;
        [SerializeField] private Vector3 highlightCenter = new(0, 0.18f, 0);
        [SerializeField] private Vector2 highlightSize = new(0.57f, 2.3f);

        private BodyShape? _loadedBodyShape;

        private readonly Dictionary<string, LoadedModel> _loadedModels = new();
        private readonly Dictionary<string, LoadedFacialFeature> _loadedFacialFeatures = new();
        private LoadedEmote? _loadedEmote;

        // The social emote animation the page chose for the loaded emote, so a different one reloads it.
        private string _loadedSocialEmote;

        // A social emote's other avatar, wearing what the avatar wears, and the animation driving it.
        private GameObject _otherAvatar;
        private Animation _otherAvatarAnimation;
        private readonly List<Material> _otherAvatarMaterials = new();

        // JSBridge spring-bone overrides keyed by itemId; these take precedence over the
        // params declared in the wearable definition and are re-applied after every reload.
        private readonly Dictionary<string, Dictionary<string, SpringBoneParamsDTO>> _springBoneOverrides = new();

        private readonly Dictionary<string, (Texture2D main, Texture2D mask)> _defaultBodyFacialFeatures = new();

        private readonly HashSet<string> _hiddenCategories = new();

        // Built on first use by GetIdlePose, then never again.
        private Dictionary<string, BonePose> _idlePose;

        public async Awaitable LoadAvatar(BodyShape bodyShape, IEnumerable<EntityDefinition> wearableDefinitions,
            [CanBeNull] EntityDefinition emoteDefinition, string[] forceRenderCategories, AvatarColors colors)
        {
            var bodyEntity = EntityService.GetBodyEntity(bodyShape);
            var definitions = wearableDefinitions.Prepend(bodyEntity).ToList();

            var hiddenCategories = AvatarUtils.HideWearables(bodyShape, definitions, forceRenderCategories);

            var hasBodyShapeChanged = bodyShape != _loadedBodyShape;
            var reusedURNs = hasBodyShapeChanged
                ? new HashSet<string>()
                : definitions.Where(IsLoadedWithSameContent).Select(ed => ed.URN).ToHashSet();
            var definitionsToLoad = definitions.Where(ed => !reusedURNs.Contains(ed.URN));

            var modelLoadTasks = new List<Task<LoadedModel>>();
            var facialFeaturesLoadTasks = new List<Task<LoadedFacialFeature>>();

            foreach (var def in definitionsToLoad)
            {
                if (def.Type is EntityType.Body or EntityType.Wearable)
                {
                    var task = GLTFLoader.LoadModel(bodyShape, def, transform);
                    modelLoadTasks.Add(task);
                    if (!PreviewConfiguration.Instance.ConcurrentLoad) await task;
                }
                else if (def.Type is EntityType.FacialFeature)
                {
                    var task = GLTFLoader.LoadFacialFeature(bodyShape, def);
                    facialFeaturesLoadTasks.Add(task);
                    if (!PreviewConfiguration.Instance.ConcurrentLoad) await task;
                }
                else
                {
                    throw new NotSupportedException("Trying to load entity type " + def.Type);
                }
            }

            var modelLoadResults = await Task.WhenAll(modelLoadTasks);
            var facialFeaturesLoadResults = await Task.WhenAll(facialFeaturesLoadTasks);
            // Only a social emote takes the option, so only there does a change of it reload the emote.
            var socialEmote = emoteDefinition?.SocialOutcomes is { Length: > 0 }
                ? PreviewConfiguration.Instance.SocialEmote?.ToJson()
                : null;
            var emoteChanged = _loadedEmote?.Entity.URN != emoteDefinition?.URN || socialEmote != _loadedSocialEmote;

            LoadedEmote? emoteLoadResult = null;

            if (emoteChanged && emoteDefinition != null)
            {
                try
                {
                    emoteLoadResult = await GLTFLoader.LoadEmote(bodyShape, emoteDefinition, transform,
                        SocialEmoteFor(emoteDefinition));
                }
                catch
                {
                    // The models and features loaded above are not tracked yet, so a failed emote would
                    // leave them behind.
                    foreach (var model in modelLoadResults)
                    {
                        model.Disposable?.Dispose();
                        Destroy(model.Root);
                    }

                    foreach (var feature in facialFeaturesLoadResults)
                    {
                        Destroy(feature.Main);
                        Destroy(feature.Mask);
                    }

                    throw;
                }
            }

            // Clean up previous emote prop / audio
            if (emoteChanged && _loadedEmote != null)
            {
                _loadedEmote.Value.Disposable.Dispose();
                Destroy(_loadedEmote.Value.Prop);
            }

            if (emoteChanged)
            {
                _loadedEmote = emoteLoadResult;
                _loadedSocialEmote = socialEmote;
            }

            var newModels = modelLoadResults.ToList();
            var newFacialFeatures = facialFeaturesLoadResults.ToList();

            // Remove already loaded models
            foreach (var urn in _loadedModels.Keys.ToList())
            {
                if (reusedURNs.Contains(urn)) continue;

                _loadedModels.Remove(urn, out var value);
                value.Disposable?.Dispose();
                Destroy(value.Root);
            }

            // A reused model or feature takes the definition just requested, so what is read from it on every
            // load (the outline flag, the spring-bone params) follows an edit that kept the files.
            foreach (var definition in definitions)
            {
                if (!reusedURNs.Contains(definition.URN)) continue;

                if (_loadedModels.TryGetValue(definition.URN, out var model))
                    _loadedModels[definition.URN] = new LoadedModel(definition, model.Root, model.Disposable, model.Metrics);
                else if (_loadedFacialFeatures.TryGetValue(definition.URN, out var feature))
                    _loadedFacialFeatures[definition.URN] = new LoadedFacialFeature(definition, feature.Main, feature.Mask);
            }

            // Add new ones
            foreach (var loadedModel in newModels)
            {
                _loadedModels.Add(loadedModel.Entity.URN, loadedModel);
            }

            // Remove already loaded facial features
            foreach (var urn in _loadedFacialFeatures.Keys.ToList())
            {
                if (reusedURNs.Contains(urn)) continue;

                _loadedFacialFeatures.Remove(urn, out var value);

                Destroy(value.Main);
                Destroy(value.Mask);
            }

            // Add new ones
            foreach (var loadedFacialFeature in newFacialFeatures)
            {
                _loadedFacialFeatures.Add(loadedFacialFeature.Entity.URN, loadedFacialFeature);
            }

            // If body was changed we need to clear the default facial features
            if (hasBodyShapeChanged)
            {
                _defaultBodyFacialFeatures.Clear();
            }

            // Hide stuff on body shape if applicable and setup facial features
            var loadedCategories = _loadedModels.Values.Select(v => v.Entity.Category).ToHashSet();
            Assert.AreEqual(_loadedModels.Count, loadedCategories.Count, "We loaded a category twice");
            var bodyGO = _loadedModels.Values.FirstOrDefault(er => er.Entity.Type == EntityType.Body).Root;
            if (bodyGO != null)
            {
                AvatarUtils.HideBodyShape(bodyGO, hiddenCategories, loadedCategories);
                AvatarUtils.SetupFacialFeatures(bodyGO, colors, _loadedFacialFeatures, _defaultBodyFacialFeatures);
            }

            // Activate all models, setup colors, change root bone for animation
            RendererFeature_AvatarOutline.m_AvatarOutlineRenderers.Clear();
            foreach (var (ed, go, _, outlineRenderers) in _loadedModels.Values)
            {
                go.SetActive(true);
                outlineRenderers.Clear();

                AvatarUtils.SetupWearable(go, colors, outlineRenderers, avatarRootBone, avatarBones,
                    outlineCompatible: ed.OutlineCompatible, useVertexColor: ed.UseVertexColor);

                if (hiddenCategories.Contains(ed.Category))
                {
                    go.SetActive(false);
                }
            }

            // Spring bones: scan after SetupWearable so chain roots are already reparented
            // under live avatar bones (parent-driven animation propagation works automatically).
            // JSBridge overrides win over wearable definition params.
            if (springBonesDriver != null)
            {
                var liveBoneMap = new Dictionary<string, Transform>(avatarBones.Length);
                foreach (var b in avatarBones)
                    if (b != null) liveBoneMap[b.name] = b;
                springBonesDriver.AvatarBoneMap = liveBoneMap;

                springBonesDriver.UnregisterAll();

                // Prune overrides whose wearable is no longer loaded so the dict cannot grow unbounded
                foreach (var itemId in _springBoneOverrides.Keys.ToList())
                {
                    if (!TryFindWearableByItemId(itemId, out _))
                        _springBoneOverrides.Remove(itemId);
                }

                var ownersWithOverride = new HashSet<GameObject>();
                foreach (var (itemId, paramsByBone) in _springBoneOverrides)
                {
                    if (TryFindWearableByItemId(itemId, out var owner))
                    {
                        springBonesDriver.SetSpringChainsForWearable(owner, paramsByBone);
                        ownersWithOverride.Add(owner);
                    }
                }

                foreach (var loaded in _loadedModels.Values.Where(m => m.Root.activeSelf))
                {
                    if (ownersWithOverride.Contains(loaded.Root)) continue;
                    var meta = ConvertMetadataParams(loaded.Entity.GetSpringBoneParams(bodyShape));
                    if (meta != null && meta.Count > 0)
                        springBonesDriver.SetSpringChainsForWearable(loaded.Root, meta);
                }
            }
            else
            {
                Debug.LogError("[SpringBones] springBonesDriver not wired on AvatarLoader");
            }

            // The other avatar wears what the avatar wears, so it is built again with every load; an
            // unchanged emote hands its playback over to the new one.
            DestroyOtherAvatar();

            if (_loadedEmote?.OtherClip != null)
            {
                BuildOtherAvatar(_loadedEmote.Value, colors);
            }

            // If there is a new emote to be played
            if (emoteChanged)
            {
                if (_loadedEmote != null)
                {
                    emoteAnimationController.PlayEmote(_loadedEmote.Value, _otherAvatar, _otherAvatarAnimation);
                }
                else
                {
                    // Forgotten, not only left: its importer is already disposed above.
                    emoteAnimationController.ClearEmote();
                }
            }
            else if (_otherAvatar != null)
            {
                // The same emote keeps its playback; only the other avatar is new.
                emoteAnimationController.ReplacePartner(_otherAvatar, _otherAvatarAnimation);
            }

            _loadedBodyShape = bodyShape;

            // Update character bounds for background highlight
            UpdateHighlight();
        }

        private bool IsLoadedWithSameContent(EntityDefinition definition) =>
            _loadedModels.TryGetValue(definition.URN, out var model)
                ? model.Entity.HasSameContent(definition)
                : _loadedFacialFeatures.TryGetValue(definition.URN, out var feature) &&
                  feature.Entity.HasSameContent(definition);

        /// <summary>
        /// The rig's Idle clip at a fixed time, as bone-local TRS keyed by bone name. The item view
        /// blends towards this so a solo upper-body wearable is not stuck in the bind pose.
        /// </summary>
        /// <remarks>
        /// Keyed by NAME, not sampled onto the item directly: a clip binds curves by transform PATH and
        /// the item's hierarchy carries wrapper nodes the rig does not, so paths would not line up.
        /// Captured once - clip and rig are fixed for the scene's lifetime, and sampling has to briefly
        /// overwrite the live rig to read it.
        /// </remarks>
        public IReadOnlyDictionary<string, BonePose> GetIdlePose()
        {
            if (_idlePose != null) return _idlePose;

            _idlePose = new Dictionary<string, BonePose>(avatarBones.Length);

            var clip = avatarAnimation.GetClip(EmoteAnimationController.IDLE_CLIP_NAME);

            if (clip == null)
            {
                Debug.LogError(
                    $"[AvatarLoader] No '{EmoteAnimationController.IDLE_CLIP_NAME}' clip on the rig; " +
                    "the item view will fall back to the bind pose");
                return _idlePose;
            }

            // SampleAnimation writes into the live rig, which may be mid-emote, so restore every bone
            // afterwards rather than trusting the Animation component to re-assert itself.
            var restore = new BonePose[avatarBones.Length];
            for (var i = 0; i < avatarBones.Length; i++)
                if (avatarBones[i] != null)
                    restore[i] = BonePose.From(avatarBones[i]);

            // Time 0 so a reloaded preview poses the item identically twice.
            clip.SampleAnimation(avatarAnimation.gameObject, 0f);

            foreach (var bone in avatarBones)
                if (bone != null)
                    _idlePose[bone.name] = BonePose.From(bone);

            for (var i = 0; i < avatarBones.Length; i++)
                if (avatarBones[i] != null)
                    restore[i].ApplyTo(avatarBones[i]);

            return _idlePose;
        }

        public void SetSpringBonesParams(SpringBones.SpringBonesParamsPayload payload)
        {
            if (payload == null || string.IsNullOrEmpty(payload.itemId)) return;
            if (springBonesDriver == null)
            {
                Debug.LogError("[SpringBones] springBonesDriver not wired on AvatarLoader");
                return;
            }

            // Cache so the override is re-applied after every reload (wins over wearable definition).
            _springBoneOverrides[payload.itemId] = payload.parameters;

            if (!TryFindWearableByItemId(payload.itemId, out var owner)) return;

            springBonesDriver.SetSpringChainsForWearable(owner, payload.parameters);
        }

        private static Dictionary<string, SpringBoneParamsDTO> ConvertMetadataParams(
            IReadOnlyDictionary<string, SpringBoneParamsDto> source)
        {
            if (source == null || source.Count == 0) return null;
            var result = new Dictionary<string, SpringBoneParamsDTO>(source.Count);
            foreach (var (boneName, m) in source)
            {
                result[boneName] = new SpringBoneParamsDTO
                {
                    stiffness = m.stiffness,
                    drag = m.drag,
                    gravityPower = m.gravityPower,
                    gravityDir = new[] { m.gravityDir.x, m.gravityDir.y, m.gravityDir.z },
                    isRoot = m.isRoot,
                };
            }
            return result;
        }

        private bool TryFindWearableByItemId(string itemId, out GameObject owner)
        {
            if (_loadedModels.TryGetValue(itemId, out var exact))
            {
                owner = exact.Root;
                return true;
            }
            foreach (var m in _loadedModels.Values)
            {
                if (m.Entity.URN != null && m.Entity.URN.EndsWith(itemId, StringComparison.Ordinal))
                {
                    owner = m.Root;
                    return true;
                }
            }
            foreach (var m in _loadedModels.Values)
            {
                if (m.Entity.URN != null && m.Entity.URN.Contains(itemId))
                {
                    owner = m.Root;
                    return true;
                }
            }
            owner = null;
            return false;
        }

        /// <summary>
        /// Metrics of one loaded entity by its URN: a worn model, a facial feature (its textures only) or
        /// the emote (its prop, if any).
        /// </summary>
        public bool TryGetMetrics(string urn, out ModelMetrics metrics)
        {
            if (_loadedModels.TryGetValue(urn, out var model))
            {
                metrics = model.Metrics;
                return true;
            }

            if (_loadedFacialFeatures.TryGetValue(urn, out var facialFeature))
            {
                metrics = ModelMetrics.FromTextures(facialFeature.Main, facialFeature.Mask);
                return true;
            }

            if (_loadedEmote.HasValue && _loadedEmote.Value.Entity.URN == urn)
            {
                metrics = _loadedEmote.Value.Metrics;
                return true;
            }

            metrics = default;
            return false;
        }

        /// <summary>
        /// Appends the renderers of every active model to <paramref name="target"/>, the outline
        /// feature's list for the next camera render.
        /// </summary>
        public void AddOutlineRenderers(List<Renderer> target)
        {
            foreach (var (_, root, _, outlineRenderers) in _loadedModels.Values)
            {
                if (root.activeInHierarchy)
                {
                    target.AddRange(outlineRenderers);
                }
            }
        }

        public void HideFacialFeatures()
        {
            var bodyGO = _loadedModels.Values.FirstOrDefault(er => er.Entity.Type == EntityType.Body).Root;
            if (bodyGO != null)
            {
                AvatarUtils.HideBodyShapeFacialFeatures(bodyGO, true, true, true);
            }
        }

        public void ClearEmote()
        {
            DestroyOtherAvatar();

            if (_loadedEmote != null)
            {
                _loadedEmote.Value.Disposable?.Dispose();
                Destroy(_loadedEmote.Value.Prop);
                _loadedEmote = null;
                _loadedSocialEmote = null;
            }
        }

        // The page's choice, or for a social emote one of its outcomes at random, as the Babylon preview
        // picks it. The rig's own emotes are never social.
        [CanBeNull]
        private static SocialEmoteAnimation SocialEmoteFor(EntityDefinition emote)
        {
            if (emote.URN.StartsWith("embedded:", StringComparison.Ordinal)) return null;

            var outcomes = emote.SocialOutcomes;
            var randomIndex = outcomes is { Length: > 0 } ? UnityEngine.Random.Range(0, outcomes.Length) : 0;

            return SocialEmoteAnimation.Resolve(outcomes, PreviewConfiguration.Instance.SocialEmote, randomIndex);
        }

        /// <summary>
        /// A copy of the rig with its armature renamed to the one the other avatar's clip animates,
        /// wearing copies of every shown item with a grey skin, as the Babylon preview draws the other
        /// avatar. It sits under this loader, so the camera fit frames both avatars.
        /// </summary>
        private void BuildOtherAvatar(LoadedEmote emote, AvatarColors colors)
        {
            var rig = avatarAnimation.transform;

            var armature = avatarRootBone;
            while (armature != null && armature.parent != rig) armature = armature.parent;

            if (armature == null)
            {
                Debug.LogWarning("[AvatarLoader] The root bone is not under the rig, so the other avatar is not shown");
                return;
            }

            // Built inactive, so nothing on the copies wakes before it is stripped; the emote shows it.
            _otherAvatar = new GameObject("Other Avatar");
            _otherAvatar.SetActive(false);
            _otherAvatar.transform.SetParent(transform, false);

            var otherRig = Instantiate(rig.gameObject, rig.position, rig.rotation, _otherAvatar.transform);
            var holderScale = _otherAvatar.transform.lossyScale;
            otherRig.transform.localScale = new Vector3(rig.lossyScale.x / holderScale.x,
                rig.lossyScale.y / holderScale.y, rig.lossyScale.z / holderScale.z);

            // A bare skeleton: the rig's scripts belong to the avatar, and its own meshes are not worn.
            foreach (var behaviour in otherRig.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(behaviour);
            foreach (var rigRenderer in otherRig.GetComponentsInChildren<Renderer>(true)) rigRenderer.enabled = false;

            // Every transform of the copy, not only the skeleton's: the items' spring-bone chains hang
            // under the rig's bones, so the copy carries copies of them for the items' copies to bind to.
            var otherBones = otherRig.GetComponentsInChildren<Transform>(true);
            var otherRootBone = Array.Find(otherBones, bone => bone.name == avatarRootBone.name);
            Array.Find(otherBones, bone => bone.name == armature.name).name = OTHER_ARMATURE_NAME;

            // The copy took the avatar's own emote state along; the other avatar plays its own clip.
            _otherAvatarAnimation = otherRig.GetComponent<Animation>();
            _otherAvatarAnimation.Stop();
            _otherAvatarAnimation.playAutomatically = false;
            _otherAvatarAnimation.RemoveClip(emote.Entity.URN);
            _otherAvatarAnimation.AddClip(emote.OtherClip, emote.Entity.URN);
            _otherAvatarAnimation.clip = emote.OtherClip;

            var otherColors = new AvatarColors(colors.Eyes, colors.Hair, OTHER_AVATAR_SKIN);
            var unusedOutlineRenderers = new List<Renderer>();

            foreach (var model in _loadedModels.Values)
            {
                if (!model.Root.activeSelf) continue;

                // Inactive like its holder, so the setup has to include inactive renderers.
                var copy = Instantiate(model.Root, _otherAvatar.transform);
                AvatarUtils.SetupWearable(copy, otherColors, unusedOutlineRenderers, otherRootBone, otherBones,
                    includeInactive: true, useVertexColor: model.Entity.UseVertexColor);

                // Copied before the load hides the avatar's face, so the copy hides its own.
                if (model.Entity.Type == EntityType.Body && PreviewConfiguration.Instance.DisableFace)
                    AvatarUtils.HideBodyShapeFacialFeatures(copy, true, true, true);

                // The setup gave the copy's renderers their own materials, which outlive the copy.
                foreach (var copyRenderer in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    _otherAvatarMaterials.AddRange(copyRenderer.sharedMaterials);
            }
        }

        private void DestroyOtherAvatar()
        {
            if (_otherAvatar == null) return;

            foreach (var material in _otherAvatarMaterials) Destroy(material);
            _otherAvatarMaterials.Clear();

            Destroy(_otherAvatar);
            _otherAvatar = null;
            _otherAvatarAnimation = null;
        }

        public void TryHideCategory(string category, bool hidden)
        {
            var categoryGO = _loadedModels.Values.FirstOrDefault(c => c.Entity.Category == category).Root;
            categoryGO?.SetActive(!hidden);

            if (hidden)
            {
                _hiddenCategories.Add(category);
            }
            else
            {
                _hiddenCategories.Remove(category);
            }
        }

        private void Update()
        {
            AddOutlineRenderers(RendererFeature_AvatarOutline.m_AvatarOutlineRenderers);

            // Update character bounds every frame for dynamic positioning
            if (setsHighlight && _loadedModels.Count > 0)
            {
                UpdateHighlight();
            }
        }

        private void UpdateHighlight()
        {
            var worldCenter = transform.TransformPoint(highlightCenter);
            var worldSize = Vector2.Scale(highlightSize, transform.lossyScale);

            // TODO: Optimize, this can be done in 2 calls
            var leftSide = mainCamera.WorldToViewportPoint(worldCenter + mainCamera.transform.right * (worldSize.x / 2f));
            var rightSide = mainCamera.WorldToViewportPoint(worldCenter - mainCamera.transform.right * (worldSize.x / 2f));
            var topSide = mainCamera.WorldToViewportPoint(worldCenter + mainCamera.transform.up * (worldSize.y / 2f));
            var bottomSide = mainCamera.WorldToViewportPoint(worldCenter - mainCamera.transform.up * (worldSize.y / 2f));

            var vpCenter = mainCamera.WorldToViewportPoint(worldCenter);

            var viewportWidth = rightSide.x - leftSide.x;
            var viewportHeight = topSide.y - bottomSide.y;

            BackgroundRendererFeature.HighlightBounds = new Bounds(
                new Vector3(vpCenter.x, vpCenter.y),
                new Vector2(viewportWidth, viewportHeight));
        }
    }

    /// <summary>
    /// One bone's local transform, as a value. Local rather than world so it can be lifted off the rig
    /// and dropped onto a wearable's own skeleton copy, which sits elsewhere.
    /// </summary>
    public readonly struct BonePose
    {
        public readonly Vector3 LocalPosition;
        public readonly Quaternion LocalRotation;
        public readonly Vector3 LocalScale;

        public BonePose(Vector3 localPosition, Quaternion localRotation, Vector3 localScale)
        {
            LocalPosition = localPosition;
            LocalRotation = localRotation;
            LocalScale = localScale;
        }

        public static BonePose From(Transform bone) =>
            new(bone.localPosition, bone.localRotation, bone.localScale);

        public void ApplyTo(Transform bone)
        {
            bone.localPosition = LocalPosition;
            bone.localRotation = LocalRotation;
            bone.localScale = LocalScale;
        }

        /// <summary>
        /// Moves <paramref name="bone" /> a fraction of the way to this pose. 0 leaves it, 1 lands on it.
        /// </summary>
        public void BlendOnto(Transform bone, float weight)
        {
            bone.localPosition = Vector3.Lerp(bone.localPosition, LocalPosition, weight);
            bone.localRotation = Quaternion.Slerp(bone.localRotation, LocalRotation, weight);
            bone.localScale = Vector3.Lerp(bone.localScale, LocalScale, weight);
        }
    }

    public readonly struct LoadedModel
    {
        public readonly EntityDefinition Entity;
        public readonly GameObject Root;
        public readonly IDisposable Disposable;
        public readonly List<Renderer> OutlineRenderers;
        public readonly ModelMetrics Metrics;

        public LoadedModel(EntityDefinition entity, GameObject root, IDisposable disposable, ModelMetrics metrics)
        {
            Entity = entity;
            Root = root;
            Disposable = disposable;
            OutlineRenderers = new List<Renderer>();
            Metrics = metrics;
        }

        public void Deconstruct(out EntityDefinition entity, out GameObject root, out IDisposable disposable,
            out List<Renderer> outlineRenderers)
        {
            entity = Entity;
            root = Root;
            disposable = Disposable;
            outlineRenderers = OutlineRenderers;
        }
    }

    public readonly struct LoadedFacialFeature
    {
        public readonly EntityDefinition Entity;
        public readonly Texture2D Main;
        public readonly Texture2D Mask;

        public LoadedFacialFeature(EntityDefinition entity, Texture2D main, Texture2D mask)
        {
            Entity = entity;
            Main = main;
            Mask = mask;
        }
    }

    public readonly struct LoadedEmote
    {
        public readonly EntityDefinition Entity;
        public readonly AnimationClip Clip;
        [CanBeNull] public readonly AudioClip Audio;
        [CanBeNull] public readonly GameObject Prop;
        [CanBeNull] public readonly Animation PropAnim;

        // A social emote's clip for the other avatar.
        [CanBeNull] public readonly AnimationClip OtherClip;
        public readonly IDisposable Disposable;
        public readonly ModelMetrics Metrics;

        public LoadedEmote(EntityDefinition entity, AnimationClip clip, AudioClip audio, GameObject prop,
            Animation propAnim, IDisposable disposable, ModelMetrics metrics, AnimationClip otherClip = null)
        {
            OtherClip = otherClip;
            Entity = entity;
            Clip = clip;
            Audio = audio;
            Prop = prop;
            PropAnim = propAnim;
            Disposable = disposable;
            Metrics = metrics;
        }
    }
}