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
        public bool TerrainEnabled => terrainMode is TerrainMode.All or TerrainMode.WorldsOnly;
        public bool GenesisTerrainEnabled => terrainMode == TerrainMode.All;
        public bool SatelliteFloorEnabled => terrainMode is TerrainMode.All or TerrainMode.SatelliteOnly;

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

            if (terrainMode == TerrainMode.WorldsOnly && (!realmController.RealmData.IsWorld() || !realmController.RealmData.WorldManifest.HasSceneListing))
            {
                HideWorldTerrain();
                return EnumResult<LandscapeError>.ErrorResult(LandscapeError.LandscapeDisabled);
            }

            if (realmController.RealmData.IsGenesis())
            {
                //TODO (Juani): The globalWorld terrain would be hidden. We need to implement the re-usage when going back
                if (worldsTerrain.IsTerrainShown)
                {
                    worldsTerrain.SwitchVisibility(false);
                    TerrainHidden?.Invoke(worldsTerrain);
                }

                if (!genesisTerrain.IsTerrainGenerated)
                    await genesisTerrain.GenerateGenesisTerrainAndShowAsync(
                        realmController.RealmData.WorldManifest,
                        processReport: landscapeLoadReport,
                        cancellationToken: ct);
                else
                    await genesisTerrain.ShowAsync(landscapeLoadReport, ct);
            }
            else
            {
                bool genesisWasShown = genesisTerrain.IsTerrainShown;
                genesisTerrain.Hide();

                if (genesisWasShown)
                    TerrainHidden?.Invoke(genesisTerrain);

                WorldsTerrainResult result = realmController.RealmData.IsLocalScene()
                    ? await GenerateStaticScenesTerrainAsync(landscapeLoadReport, ct)
                    : await GenerateFixedScenesTerrainAsync(realmController.RealmData.WorldManifest, landscapeLoadReport, ct);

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

            if (terrain is WorldTerrainGenerator && !terrain.IsTerrainShown)
                return 0f;

            return TerrainGenerator.GetParcelNoiseHeight(x, z, terrain.OccupancyMapData,
                terrain.OccupancyMapSize, terrain.ParcelSize, terrain.OccupancyFloor,
                terrain.MaxHeight);
        }

        public Result IsParcelInsideTerrain(Vector2Int parcel, bool isLocal)
        {
            bool useWorldsTerrain = isLocal && !realmController.RealmData.IsGenesis();
            if (useWorldsTerrain && !worldsTerrain.IsTerrainShown)
                return Result.SuccessResult();

            ITerrain terrain = useWorldsTerrain ? worldsTerrain : genesisTerrain;

            return terrain.TerrainModel != null && !terrain.TerrainModel.IsInsideBounds(parcel)
                ? Result.ErrorResult($"Parcel {parcel} is outside of the bounds.")
                : Result.SuccessResult();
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
