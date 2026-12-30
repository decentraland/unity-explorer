using Cysharp.Threading.Tasks;
using DCL.Diagnostics;
using DCL.Ipfs;
using DCL.Landscape;
using DCL.RealmNavigation;
using DCL.Utilities;
using DCL.Utility.Types;
using ECS;
using ECS.SceneLifeCycle.Realm;
using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using Utility;

namespace Global.Dynamic.Landscapes
{
    public class Landscape : ILandscape
    {
        private readonly IGlobalRealmController realmController;
        private readonly TerrainGenerator genesisTerrain;
        private readonly WorldTerrainGenerator worldsTerrain;
        private readonly TerrainMode terrainMode;
        public readonly Transform Root;
        public bool TerrainEnabled => terrainMode is TerrainMode.All or TerrainMode.DiscoveredLayoutsOnly;

        public SatelliteFloorPolicy FloorPolicy => terrainMode switch
        {
            TerrainMode.All or TerrainMode.SatelliteOnly => SatelliteFloorPolicy.WithColliders,
            TerrainMode.DiscoveredLayoutsOnly => SatelliteFloorPolicy.VisualOnly,
            _ => SatelliteFloorPolicy.Off,
        };

        public event Action<ITerrain>? TerrainLoaded;
        public event Action<ITerrain>? TerrainHidden;

        public Landscape(IGlobalRealmController realmController, TerrainGenerator genesisTerrain, WorldTerrainGenerator worldsTerrain, TerrainMode terrainMode)
        {
            this.realmController = realmController;
            this.genesisTerrain = genesisTerrain;
            this.worldsTerrain = worldsTerrain;
            this.terrainMode = terrainMode;
            Root = new GameObject(nameof(Landscape)).transform;
        }

        public ITerrain CurrentTerrain => realmController.RealmData.IsGenesis() ? genesisTerrain : worldsTerrain;

        public async UniTask<EnumResult<LandscapeError>> LoadTerrainAsync(AsyncLoadProcessReport landscapeLoadReport, CancellationToken ct)
        {
            if (ct.IsCancellationRequested)
                return EnumResult<LandscapeError>.CancelledResult(LandscapeError.MessageError);

            if (!TerrainEnabled)
                return EnumResult<LandscapeError>.ErrorResult(LandscapeError.LandscapeDisabled);

            IRealmData realm = realmController.RealmData;
            WorldManifest manifest = realm.WorldManifest;
            if (terrainMode == TerrainMode.DiscoveredLayoutsOnly
                && !realm.HasDiscoveredGenesisLayout()
                && !(realm.IsWorld() && manifest.HasSceneListing))
            {
                HideGenesisTerrain();
                HideWorldTerrain();
                return EnumResult<LandscapeError>.ErrorResult(LandscapeError.LandscapeDisabled);
            }

            if (realm.IsGenesis())
            {
                if (worldsTerrain.IsTerrainShown)
                {
                    worldsTerrain.SwitchVisibility(false);
                    TerrainHidden?.Invoke(worldsTerrain);
                }

                // A failed attempt can still own the height texture and native tree data until the next generation.
                if (genesisTerrain.GeneratedRevision != manifest.ActiveScenesRevision
                    || (manifest.ActiveScenesRevision != null && !genesisTerrain.IsTerrainGenerated))
                {
                    HideGenesisTerrain();
                    genesisTerrain.ResetGeneratedTerrain();
                }

                if (manifest.IsEmpty)
                {
                    HideGenesisTerrain();
                    return EnumResult<LandscapeError>.ErrorResult(LandscapeError.LandscapeDisabled);
                }

                if (!genesisTerrain.IsTerrainGenerated)
                    await genesisTerrain.GenerateGenesisTerrainAndShowAsync(manifest, landscapeLoadReport, ct);
                else
                    await genesisTerrain.ShowAsync(landscapeLoadReport, ct);

                if (!genesisTerrain.IsTerrainShown)
                    return EnumResult<LandscapeError>.ErrorResult(LandscapeError.TerrainDataUnavailable);
            }
            else
            {
                HideGenesisTerrain();

                WorldsTerrainResult result = realm.IsLocalScene()
                    ? await GenerateStaticScenesTerrainAsync(landscapeLoadReport, ct)
                    : await GenerateFixedScenesTerrainAsync(manifest, landscapeLoadReport, ct);

                if (result != WorldsTerrainResult.Generated)
                {
                    HideWorldTerrain();
                    landscapeLoadReport.SetProgress(1f);

                    return result == WorldsTerrainResult.Disabled
                        ? EnumResult<LandscapeError>.SuccessResult()
                        : EnumResult<LandscapeError>.ErrorResult(LandscapeError.TerrainDataUnavailable);
                }
            }

            TerrainLoaded?.Invoke(CurrentTerrain);
            return EnumResult<LandscapeError>.SuccessResult();
        }

        public float GetHeight(float x, float z)
        {
            ITerrain terrain = CurrentTerrain;

            if (!terrain.IsTerrainShown && (terrain is WorldTerrainGenerator || terrainMode == TerrainMode.DiscoveredLayoutsOnly))
                return 0f;

            return TerrainGenerator.GetParcelNoiseHeight(x, z, terrain.OccupancyMapData,
                terrain.OccupancyMapSize, terrain.ParcelSize, terrain.OccupancyFloor,
                terrain.MaxHeight);
        }

        public Result IsParcelInsideTerrain(Vector2Int parcel, bool isLocal)
        {
            bool useWorldsTerrain = isLocal && !realmController.RealmData.IsGenesis();
            ITerrain terrain = useWorldsTerrain ? worldsTerrain : genesisTerrain;

            if (!terrain.IsTerrainShown && (useWorldsTerrain || realmController.RealmData.IsGenesis()))
                return Result.SuccessResult();

            return terrain.TerrainModel != null && !terrain.TerrainModel.IsInsideBounds(parcel)
                ? Result.ErrorResult($"Parcel {parcel} is outside of the bounds.")
                : Result.SuccessResult();
        }

        private void HideGenesisTerrain()
        {
            bool wasShown = genesisTerrain.IsTerrainShown;
            genesisTerrain.Hide();

            if (wasShown)
                TerrainHidden?.Invoke(genesisTerrain);
        }

        private void HideWorldTerrain()
        {
            bool wasShown = worldsTerrain.IsTerrainShown;
            worldsTerrain.Hide();

            if (wasShown)
                TerrainHidden?.Invoke(worldsTerrain);
        }

        private async UniTask<WorldsTerrainResult> GenerateStaticScenesTerrainAsync(AsyncLoadProcessReport landscapeLoadReport, CancellationToken ct)
        {
            if (!worldsTerrain.IsInitialized)
                return WorldsTerrainResult.Disabled;

            SceneDefinitions? staticScenesEntityDefinitions = await realmController.WaitForStaticScenesEntityDefinitionsAsync(ct);

            if (!staticScenesEntityDefinitions.HasValue)
            {
                ReportHub.LogWarning(ReportCategory.LANDSCAPE, "Static scenes definitions are unavailable, worlds terrain generation skipped");
                return WorldsTerrainResult.Unavailable;
            }

            List<SceneEntityDefinition> sceneDefinitions = staticScenesEntityDefinitions.Value.Value;

            if (IsLandscapeTerrainDisabledByScene(sceneDefinitions))
                return WorldsTerrainResult.Disabled;

            int parcelsAmount = sceneDefinitions.Count;

            using (var parcels = new NativeHashSet<int2>(parcelsAmount, AllocatorManager.Persistent))
            {
                foreach (SceneEntityDefinition staticScene in sceneDefinitions)
                {
                    foreach (Vector2Int parcel in staticScene.metadata.scene.DecodedParcels) { parcels.Add(parcel.ToInt2()); }
                }

                worldsTerrain.GenerateTerrain(parcels, landscapeLoadReport);
            }

            return WorldsTerrainResult.Generated;
        }

        private async UniTask<WorldsTerrainResult> GenerateFixedScenesTerrainAsync(WorldManifest worldManifest, AsyncLoadProcessReport landscapeLoadReport, CancellationToken ct)
        {
            if (!worldsTerrain.IsInitialized)
                return WorldsTerrainResult.Disabled;

            List<SceneEntityDefinition> sceneEntityDefinitions = await realmController.WaitForFixedScenePromisesAsync(ct);
            if (IsLandscapeTerrainDisabledByScene(sceneEntityDefinitions))
                return WorldsTerrainResult.Disabled;

            if (!worldManifest.IsEmpty)
            {
                worldsTerrain.GenerateTerrain(worldManifest.GetOccupiedParcels(), landscapeLoadReport);
                return WorldsTerrainResult.Generated;
            }

            var parcelsAmount = 0;

            foreach (SceneEntityDefinition sceneEntity in sceneEntityDefinitions)
                parcelsAmount += sceneEntity.metadata.scene.DecodedParcels.Count;

            using (var parcels = new NativeHashSet<int2>(parcelsAmount, AllocatorManager.Persistent))
            {
                foreach (SceneEntityDefinition sceneEntity in sceneEntityDefinitions)
                {
                    foreach (Vector2Int parcel in sceneEntity.metadata.scene.DecodedParcels)
                        parcels.Add(parcel.ToInt2());
                }

                worldsTerrain.GenerateTerrain(parcels, landscapeLoadReport);
            }

            return WorldsTerrainResult.Generated;
        }

        private static bool IsLandscapeTerrainDisabledByScene(IReadOnlyList<SceneEntityDefinition> sceneDefinitions) =>
            sceneDefinitions.Count == 1 && sceneDefinitions[0].metadata.landscapeTerrain == false;

        private enum WorldsTerrainResult
        {
            /// <summary>Terrain was generated and is shown.</summary>
            Generated,

            /// <summary>Terrain is intentionally off: generator not initialized or the scene opted out via scene.json.</summary>
            Disabled,

            /// <summary>Scene definitions required to build the terrain could not be loaded.</summary>
            Unavailable,
        }
    }
}
