using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

// ReSharper disable once CheckNamespace
namespace ECS
{
    /// <summary>
    ///     Occupied parcels and spawn for a registry manifest or a World scene listing.
    ///     Use <see cref="Create(WorldManifestDto, bool)" /> for deserialized manifests. The manifest owns the occupied parcel set.
    /// </summary>
    [Serializable]
    public struct WorldManifest : IDisposable
    {
        private readonly Dictionary<int2, ListedScene>? scenesByParcel;
        private readonly int minX;
        private readonly int maxX;
        private readonly int minY;
        private readonly int maxY;
        private readonly bool persist;

        private NativeHashSet<int2> occupiedParcels;
        public int total;
        public SpawnCoordinateData spawn_coordinate;

        public bool IsEmpty { get; private set; }
        public string? ActiveScenesRevision { get; private set; }
        public readonly bool HasSceneListing => scenesByParcel != null;

        private WorldManifest(NativeHashSet<int2> occupied, int total, SpawnCoordinateData spawn, bool persist, Dictionary<int2, ListedScene>? scenes = null)
        {
            this.total = total;
            spawn_coordinate = spawn;
            occupiedParcels = occupied;
            (minX, maxX, minY, maxY) = CalculateBounds(occupied);
            this.persist = persist;
            scenesByParcel = scenes;
            ActiveScenesRevision = null;
            IsEmpty = false;
        }

        public static WorldManifest Create(WorldManifestDto dto, bool persist = false)
        {
            if (IsNullOrEmpty(dto.roads) && IsNullOrEmpty(dto.occupied) && IsNullOrEmpty(dto.empty))
                return Empty;

            return new WorldManifest(ParseParcelStringsToSet(dto.occupied), dto.total, dto.spawn_coordinate, persist);
        }

        public static WorldManifest Create(int2[] valueOccupiedParcels, bool persist = false) =>
            new (ParcelArraysToSet(valueOccupiedParcels), valueOccupiedParcels.Length, new SpawnCoordinateData(0, 0), persist);

        public static WorldManifest CreateFromActiveScenes(int2[] parcels, string revision)
        {
            WorldManifest manifest = Create(parcels);
            manifest.ActiveScenesRevision = revision;
            return manifest;
        }

        /// <summary>
        ///     Takes ownership of the parcel lookup and derives occupancy from its keys.
        /// </summary>
        public static WorldManifest CreateListed(Dictionary<int2, ListedScene> scenes, int2 spawn)
        {
            var occupied = new NativeHashSet<int2>(scenes.Count, Allocator.Persistent);

            foreach (int2 parcel in scenes.Keys)
                occupied.Add(parcel);

            return new WorldManifest(occupied, scenes.Count, new SpawnCoordinateData(spawn.x, spawn.y), false, scenes);
        }

        public readonly bool TryGetScene(int2 parcel, out ListedScene scene)
        {
            if (scenesByParcel != null)
                return scenesByParcel.TryGetValue(parcel, out scene);

            scene = default;
            return false;
        }

        public bool IsParcelInsideBoundaries(int x, int y) =>
            !IsEmpty && x >= minX && x <= maxX && y >= minY && y <= maxY;

        private static bool IsNullOrEmpty(string[]? a) => a == null || a.Length == 0;

        public NativeHashSet<int2> GetOccupiedParcels() => occupiedParcels;

        private static NativeHashSet<int2> ParseParcelStringsToSet(string[]? parcelStrings)
        {
            if (parcelStrings == null || parcelStrings.Length == 0)
                return new NativeHashSet<int2>(0, Allocator.Persistent);

            var hashSet = new NativeHashSet<int2>(parcelStrings.Length, Allocator.Persistent);
            foreach (string s in parcelStrings)
            {
                if (string.IsNullOrEmpty(s)) continue;
                string[] parts = s.Split(',');
                if (parts.Length >= 2 && int.TryParse(parts[0].Trim(), out int x) && int.TryParse(parts[1].Trim(), out int y))
                    hashSet.Add(new int2(x, y));
            }
            return hashSet;
        }

        private static NativeHashSet<int2> ParcelArraysToSet(int2[]? parcelArray)
        {
            if (parcelArray == null || parcelArray.Length == 0)
                return new NativeHashSet<int2>(0, Allocator.Persistent);
            var set = new NativeHashSet<int2>(parcelArray.Length, Allocator.Persistent);
            foreach (int2 p in parcelArray)
                set.Add(p);
            return set;
        }

        private static (int minX, int maxX, int minY, int maxY) CalculateBounds(NativeHashSet<int2> parcels)
        {
            int bMinX = int.MaxValue, bMaxX = int.MinValue;
            int bMinY = int.MaxValue, bMaxY = int.MinValue;

            foreach (int2 p in parcels)
            {
                if (p.x < bMinX) bMinX = p.x;
                if (p.x > bMaxX) bMaxX = p.x;
                if (p.y < bMinY) bMinY = p.y;
                if (p.y > bMaxY) bMaxY = p.y;
            }

            return (bMinX, bMaxX, bMinY, bMaxY);
        }

        public void Dispose()
        {
            if (IsEmpty) return;
            if (persist) return;
            if (occupiedParcels.IsCreated) occupiedParcels.Dispose();
        }

        private static readonly NativeHashSet<int2> EMPTY_SET = new (0, Allocator.Persistent);

        public static WorldManifest Empty => new ()
        {
            occupiedParcels = EMPTY_SET,
            IsEmpty = true,
            spawn_coordinate = new SpawnCoordinateData(0,0)
        };
    }

    [Serializable]
    public class SpawnCoordinateData
    {
        public int x;
        public int y;

        public SpawnCoordinateData(int x, int y)
        {
            this.x = x;
            this.y = y;
        }
    }

    /// <summary>
    ///     DTO for JSON deserialization of world manifest. Use <see cref="WorldManifest.Create(WorldManifestDto, bool)" /> to obtain a <see cref="WorldManifest" /> with parsed sets.
    /// </summary>
    [Serializable]
    public class WorldManifestDto
    {
        public string[]? roads;
        public string[]? occupied;
        public string[]? empty;
        public int total;

        public SpawnCoordinateData spawn_coordinate;
    }
}
