using DCL.DebugUtilities;
using DCL.Landscape;
using DCL.PluginSystem.Global;
using DCL.RealmNavigation;
using Global.Dynamic.Landscapes;

namespace Global.Dynamic
{
    public class TerrainContainer
    {
        public Landscape Landscape { get; }

        public TerrainGenerator GenesisTerrain { get; }

        public WorldTerrainGenerator WorldsTerrain { get; }

        public LandscapePlugin CreatePlugin(StaticContainer staticContainer, BootstrapContainer bootstrapContainer, MapRendererContainer mapRendererContainer,
            IDebugContainerBuilder debugBuilder) =>
            new (staticContainer.RealmData, GenesisTerrain, WorldsTerrain, bootstrapContainer.AssetsProvisioner,
                debugBuilder, mapRendererContainer.TextureContainer, Landscape);

        public TerrainContainer(StaticContainer staticContainer, RealmContainer realmContainer, TerrainMode terrainMode)
        {
            GenesisTerrain = new TerrainGenerator(staticContainer.Profiler);
            WorldsTerrain = new WorldTerrainGenerator();
            Landscape = new Landscape(realmContainer.RealmController, GenesisTerrain, WorldsTerrain, terrainMode);
        }
    }
}
