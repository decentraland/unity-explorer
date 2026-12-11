using DCL.Diagnostics;
using DCL.Landscape.Settings;
using DCL.MapRenderer.ComponentsFactory;
using ECS;
using System;
using UnityEngine;
using Utility;
using Object = UnityEngine.Object;

namespace DCL.Landscape
{
    /// <summary>
    ///     Displays the bundled Genesis atlas and applies the tile collision policy.
    ///     All calls, including realm and atlas completion callbacks, must run on the Unity main thread.
    /// </summary>
    public sealed class SatelliteFloor : IDisposable
    {
        private enum State
        {
            WaitingForTextures,
            OutsideGenesis,
            MissingLayout,
            HiddenBySetting,
            Visible,
        }

        private const int PARCEL_SIZE = ParcelMathHelper.PARCEL_SIZE;

        private const int CHUNK_SIZE = 40;
        private const int GENESIS_HALF_PARCEL_WIDTH = 150;
        private const int SATELLITE_MAP_RESOLUTION = 8;
        private const float Z_FIGHT_THRESHOLD = 0.005f;

        private static readonly int BASE_MAP = Shader.PropertyToID("_BaseMap");

        private readonly IRealmData realmData;
        private readonly LandscapeData landscapeData;
        private readonly MapRendererTextureContainer textures;
        private readonly SatelliteFloorPolicy policy;
        private readonly Renderer[] satelliteRenderers = new Renderer[SATELLITE_MAP_RESOLUTION * SATELLITE_MAP_RESOLUTION];

        private GameObject? root;
        private State? state;
        private bool disposed;
        private bool debugSettingEnabled;

        public SatelliteFloor(IRealmData realmData, LandscapeData config, MapRendererTextureContainer textures, SatelliteFloorPolicy policy)
        {
            this.realmData = realmData;
            this.textures = textures;
            this.policy = policy;
            landscapeData = config;
            debugSettingEnabled = config.ShowSatelliteFloor;
            realmData.RealmType.OnUpdate += OnRealmChanged;
            textures.Completed += Refresh;
            Refresh();
        }

        public void Dispose()
        {
            if (disposed) return;

            disposed = true;
            realmData.RealmType.OnUpdate -= OnRealmChanged;
            textures.Completed -= Refresh;

            if (root == null) return;

            root.SetActive(false);
            UnityObjectUtils.SafeDestroy(root);
            root = null;
        }

        public void SwitchVisibilitySetting(bool newValue)
        {
            debugSettingEnabled = newValue;
            Refresh();
        }

        private void Refresh()
        {
            if (disposed) return;

            State next = GetState();
            if (next == state) return;

            bool visible = next == State.Visible;
            bool visualOnly = policy == SatelliteFloorPolicy.VisualOnly;

            if (root == null && (visible || (!visualOnly && next != State.WaitingForTextures)))
            {
                var newRoot = new GameObject("Satellite View");
                newRoot.SetActive(false);

                try { CreateTiles(newRoot.transform, visualOnly); }
                catch (Exception e)
                {
                    UnityObjectUtils.SafeDestroy(newRoot);
                    Array.Clear(satelliteRenderers, 0, satelliteRenderers.Length);
                    ReportHub.LogException(e, ReportCategory.LANDSCAPE);
                    return;
                }

                root = newRoot;
            }

            if (visualOnly)
            {
                if (root != null) root.SetActive(visible);
                ReportHub.Log(ReportCategory.LANDSCAPE, $"Genesis satellite floor (VisualOnly): {next}");
            }
            else if (root != null)
            {
                foreach (Renderer renderer in satelliteRenderers)
                    renderer.forceRenderingOff = !visible;

                root.SetActive(true);
            }

            state = next;
        }

        private State GetState()
        {
            if (!textures.IsComplete()) return State.WaitingForTextures;
            if (!realmData.IsGenesis()) return State.OutsideGenesis;
            if (policy == SatelliteFloorPolicy.VisualOnly && !realmData.HasDiscoveredGenesisLayout())
                return State.MissingLayout;

            return debugSettingEnabled ? State.Visible : State.HiddenBySetting;
        }

        private void OnRealmChanged(RealmKind _) =>
            Refresh();

        private void CreateTiles(Transform parent, bool visualOnly)
        {
            var materialPropertyBlock = new MaterialPropertyBlock();
            int textureSize = CHUNK_SIZE * PARCEL_SIZE;
            var genesisCityOffset = new Vector3(GENESIS_HALF_PARCEL_WIDTH * PARCEL_SIZE, 0.2f, GENESIS_HALF_PARCEL_WIDTH * PARCEL_SIZE);

            // the map has some black weird margins, this is an approximation to fit the satellite view in place
            var mapTextureMargins = new Vector3(-2 * PARCEL_SIZE, 0, -(20 * PARCEL_SIZE) + 50 - 1.7f);

            var quadCenter = new Vector3(textureSize * 0.5f, 0, textureSize * 0.5f);
            Vector3 zFightPrevention = Vector3.down * Z_FIGHT_THRESHOLD;

            for (var x = 0; x < SATELLITE_MAP_RESOLUTION; x++)
            for (var y = 0; y < SATELLITE_MAP_RESOLUTION; y++)
            {
                int posX = x * textureSize;
                int posZ = y * textureSize;

                Vector3 coord = new Vector3(posX, 0, posZ) - genesisCityOffset + quadCenter + mapTextureMargins + zFightPrevention;

                Transform groundTile = Object.Instantiate(landscapeData.mapChunk, parent, true);
                if (visualOnly && groundTile.TryGetComponent(out MeshCollider collider))
                    collider.enabled = false;

                groundTile.name = $"SatelliteView {x},{y}";
                groundTile.SetPositionAndRotation(coord, Quaternion.Euler(90, 0, 0));

                materialPropertyBlock.SetTexture(BASE_MAP, textures.GetChunk(new Vector2Int(x, SATELLITE_MAP_RESOLUTION - 1 - y)));

                Renderer satelliteRenderer = groundTile.GetComponent<Renderer>();
                satelliteRenderer.SetPropertyBlock(materialPropertyBlock);

                satelliteRenderers[x + (y * SATELLITE_MAP_RESOLUTION)] = satelliteRenderer;
            }
        }
    }
}
