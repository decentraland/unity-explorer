using Arch.SystemGroups;
using Cysharp.Threading.Tasks;
using DCL.AssetsProvision;
using DCL.DebugUtilities;
using DCL.Landscape;
using DCL.Landscape.Config;
using DCL.Landscape.Settings;
using DCL.Landscape.Systems;
using DCL.MapRenderer.ComponentsFactory;
using DCL.Utilities.Extensions;
using ECS;
using ECS.Prioritization;
using GPUInstancerPro;
using System.Threading;
using DCL.Diagnostics;
using Unity.Collections;
using Unity.Mathematics;
using LandscapeDebugSystem = DCL.Landscape.Systems.LandscapeDebugSystem;

namespace DCL.PluginSystem.Global
{
    using Landscape = global::Global.Dynamic.Landscapes.Landscape;

    public class LandscapePlugin : IDCLGlobalPlugin<LandscapeSettings>
    {
        private readonly TerrainGenerator terrainGenerator;
        private readonly WorldTerrainGenerator worldTerrainGenerator;
        private readonly Landscape landscape;
        private readonly IRealmData realmData;
        private readonly IAssetsProvisioner assetsProvisioner;
        private readonly IDebugContainerBuilder debugContainerBuilder;
        private readonly MapRendererTextureContainer textureContainer;

        private RealmPartitionSettingsAsset? realmPartitionSettings;
        private ProvidedAsset<LandscapeData> landscapeData;
        private ProvidedAsset<GPUIShaderBindings> gpuiShaderBindings;
        private NativeParallelHashSet<int2> emptyParcels;
        private NativeParallelHashSet<int2> ownedParcels;
        private SatelliteFloor? floor;

        // private IGPUIWrapper gpuiWrapper;

        public LandscapePlugin(IRealmData realmData,
            TerrainGenerator terrainGenerator,
            WorldTerrainGenerator worldTerrainGenerator,
            IAssetsProvisioner assetsProvisioner,
            IDebugContainerBuilder debugContainerBuilder,
            MapRendererTextureContainer textureContainer,
            Landscape landscape)
        {
            this.realmData = realmData;
            this.assetsProvisioner = assetsProvisioner;
            this.debugContainerBuilder = debugContainerBuilder;
            this.textureContainer = textureContainer;
            this.terrainGenerator = terrainGenerator;
            this.worldTerrainGenerator = worldTerrainGenerator;
            this.landscape = landscape;

            // gpuiWrapper = new GPUIWrapper();
        }

        public void Dispose()
        {
            floor?.Dispose();

            if (landscape.TerrainEnabled)
            {
                terrainGenerator.Dispose();
                worldTerrainGenerator.Dispose();
            }
        }

        public async UniTask InitializeAsync(LandscapeSettings settings, CancellationToken ct)
        {
            landscapeData = await assetsProvisioner.ProvideMainAssetAsync(settings.landscapeData, ct);

            SatelliteFloorPolicy policy = landscape.FloorPolicy;
            if (policy != SatelliteFloorPolicy.Off)
                floor = new SatelliteFloor(realmData, landscapeData.Value, textureContainer, policy);

            if (!landscape.TerrainEnabled) return;

            realmPartitionSettings = settings.realmPartitionSettings;

            // Fix ANR: creating the GPUI rendering system loads the shader bindings with Addressables
            // WaitForCompletion(), which blocks the main thread until Unity's PreloadManager has finished
            // every async load already in flight, not just this one.
            gpuiShaderBindings = await assetsProvisioner.ProvideMainAssetAsync(settings.gpuiShaderBindings, ct);
            GPUIShaderBindings.Instance = gpuiShaderBindings.Value;

            GPUIProfile treesProfile = landscapeData.Value.TreesProfile;
            LandscapeAsset[] treePrototypes = landscapeData.Value.terrainData.treeAssets;
            int[] treeRendererKeys = new int[treePrototypes.Length];

            for (int prototypeIndex = 0; prototypeIndex < treePrototypes.Length; prototypeIndex++)
            {
                await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, ct);

                var result = await GPUICoreAPI.RegisterRenderer(landscape.Root,
                    treePrototypes[prototypeIndex].asset, treesProfile);
                treeRendererKeys[prototypeIndex] = result.rendererKey;

                ReportHub.Log(ReportCategory.LANDSCAPE, $"LandscapePlugin: Registered Renderer Key {treeRendererKeys[prototypeIndex]} for prototype {prototypeIndex} ({treePrototypes[prototypeIndex].asset.name})");
            }

            terrainGenerator.Initialize(landscapeData.Value.terrainData, treeRendererKeys, landscapeData.Value);

            await worldTerrainGenerator.InitializeAsync(landscapeData.Value.worldsTerrainData,
                treeRendererKeys, landscapeData.Value);
        }

        public void InjectToWorld(ref ArchSystemsWorldBuilder<Arch.Core.World> builder, in GlobalPluginArguments arguments)
        {
            if (!landscape.TerrainEnabled) return;

            if (floor is { } satelliteFloor)
            {
                DebugWidgetBuilder? widget = debugContainerBuilder.TryAddWidget("Landscape");

                if (landscape.FloorPolicy == SatelliteFloorPolicy.WithColliders)
                    LandscapeDebugSystem.InjectToWorld(ref builder, widget, realmPartitionSettings.EnsureNotNull(), landscape, landscapeData.Value);

                widget?.AddToggleField("Satellite", evt => satelliteFloor.SwitchVisibilitySetting(evt.newValue), landscapeData.Value.ShowSatelliteFloor);
            }

            LandscapeMiscCullingSystem.InjectToWorld(ref builder, landscapeData.Value, terrainGenerator);

            //LandscapeCollidersCullingSystem.InjectToWorld(ref builder, terrainGenerator, scenesCache, loadingStatus);
            RenderGroundSystem.InjectToWorld(ref builder, landscape, landscapeData.Value);
            CollideTerrainSystem.InjectToWorld(ref builder, landscape, landscapeData.Value);

            // gpuiWrapper.InjectDebugSystem(ref builder, debugContainerBuilder);
        }
    }
}
