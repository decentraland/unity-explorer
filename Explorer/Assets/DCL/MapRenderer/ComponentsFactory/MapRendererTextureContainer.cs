using System.Collections.Generic;
using UnityEngine;

namespace DCL.MapRenderer.ComponentsFactory
{
    public class MapRendererTextureContainer
    {
        private readonly Dictionary<Vector2Int, Texture2D> chunks = new ();

        public int ReadyCount => chunks.Count;

        public void AddChunk(Vector2Int position, Texture2D texture2D)
        {
            chunks[position] = texture2D;
        }

        public Texture2D GetChunk(Vector2Int position) =>
            chunks[position];

        public bool IsComplete() =>
            chunks.Count >= 64;
    }
}
