using Arch.Core;
using Arch.SystemGroups;
using Arch.SystemGroups.DefaultSystemGroups;
using DCL.Diagnostics;
using ECS.Abstract;

namespace DCL.Landscape.Systems
{
    [LogCategory(ReportCategory.LANDSCAPE)]
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial class LandscapeSatelliteSystem : BaseUnityLoopSystem
    {
        private readonly SatelliteFloor floor;

        internal LandscapeSatelliteSystem(World world, SatelliteFloor floor) : base(world)
        {
            this.floor = floor;
        }

        protected override void Update(float t) =>
            floor.Refresh();
    }
}
