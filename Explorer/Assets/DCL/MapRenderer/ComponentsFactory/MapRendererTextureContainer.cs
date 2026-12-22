using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.MapRenderer.ComponentsFactory
{
    public class MapRendererTextureContainer
    {
        private readonly Dictionary<Vector2Int, Texture2D> chunks = new ();

        public event Action? Completed;

        public void AddChunk(Vector2Int position, Texture2D texture2D)
        {
            bool wasComplete = IsComplete();
            chunks[position] = texture2D;

            if (!wasComplete && IsComplete())
                Completed?.Invoke();
        }

        public Texture2D GetChunk(Vector2Int position) =>
            chunks[position];

        public bool IsComplete() =>
            chunks.Count >= 64;
    }
}
