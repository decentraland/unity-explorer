using DCL.Landscape;
using System;

namespace Global.Tests.EditMode
{
    internal static class TerrainGeneratorTestExtensions
    {
        // Seed the state produced by GPU-backed generation without loading the complete city in EditMode.
        internal static void SetTerrainProperty(this TerrainGenerator generator, string name, object value)
        {
            var property = typeof(TerrainGenerator).GetProperty(name) ?? throw new MissingMemberException(nameof(TerrainGenerator), name);
            property.SetValue(generator, value);
        }
    }
}
