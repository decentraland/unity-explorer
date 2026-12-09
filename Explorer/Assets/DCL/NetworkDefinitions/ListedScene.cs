using Unity.Mathematics;

namespace ECS
{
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
