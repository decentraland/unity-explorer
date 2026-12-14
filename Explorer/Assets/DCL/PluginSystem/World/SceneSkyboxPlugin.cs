using Arch.SystemGroups;
using DCL.ECSComponents;
using DCL.PluginSystem.World.Dependencies;
using DCL.SDKComponents.Skybox.Systems;
using DCL.WebRequests;
using ECS;
using ECS.LifeCycle;
using ECS.LifeCycle.Systems;
using System.Collections.Generic;

namespace DCL.PluginSystem.World
{
    /// <summary>
    ///     Scene-world side of the PBSkybox, PBSun and PBEnvironmentFog components; the global side lives in <see cref="DCL.SkyBox.SkyboxPlugin" />.
    /// </summary>
    public class SceneSkyboxPlugin : IDCLWorldPluginWithoutSettings
    {
        private readonly Arch.Core.World globalWorld;
        private readonly IRealmData realmData;

        public SceneSkyboxPlugin(Arch.Core.World globalWorld, IRealmData realmData)
        {
            this.globalWorld = globalWorld;
            this.realmData = realmData;
        }

        public void InjectToWorld(ref ArchSystemsWorldBuilder<Arch.Core.World> builder,
            in ECSWorldInstanceSharedDependencies sharedDependencies,
            in SystemsDependencies systemsDependencies,
            in PersistentEntities persistentEntities,
            List<IFinalizeWorldSystem> finalizeWorldSystems,
            List<ISceneIsCurrentListener> sceneIsCurrentListeners)
        {
            // Portable experiences are always current, so they would contend with the parcel scene for the global environment
            if (sharedDependencies.SceneData.IsPortableExperience())
                return;

            ResetDirtyFlagSystem<PBSkybox>.InjectToWorld(ref builder);
            ResetDirtyFlagSystem<PBSun>.InjectToWorld(ref builder);
            ResetDirtyFlagSystem<PBEnvironmentFog>.InjectToWorld(ref builder);

            SceneSkyboxHandlerSystem handler = SceneSkyboxHandlerSystem.InjectToWorld(ref builder,
                globalWorld,
                persistentEntities.SceneRoot,
                sharedDependencies.SceneData,
                sharedDependencies.ScenePartition,
                sharedDependencies.SceneStateProvider,
                SkyTextureType(realmData.RealmType.Value));

            finalizeWorldSystems.Add(handler);
            sceneIsCurrentListeners.Add(handler);
        }

        /// <summary>
        ///     The larger sky size is requested in worlds only. Elsewhere the sky image is converted like any other texture.
        /// </summary>
        internal static TextureType SkyTextureType(RealmKind realmKind) =>
            realmKind == RealmKind.World ? TextureType.Skybox : TextureType.Albedo;
    }
}
