using Unity.Mathematics;

namespace ECS
{
    /// <summary>Entity ID and base parcel shared by all parcels in a listed World scene.</summary>
    public readonly struct ListedScene
    {
        public readonly string EntityId;
        public readonly int2 BaseParcel;

        public ListedScene(string entityId, int2 baseParcel)
        {
            EntityId = entityId;
            BaseParcel = baseParcel;
        }
    }
}
