using DCL.EventsApi;
using DCL.MapRenderer.MapLayers.Cluster;
using DCL.PlacesAPIService;
using System;
using UnityEngine;

namespace DCL.MapRenderer.MapLayers.Categories
{
    internal interface ICategoryMarker : IDisposable, IClusterableMarker
    {
        bool IsVisible { get; }

        PlacesData.PlaceInfo? PlaceInfo { get; }

        EventDTO EventDTO { get; }

        void SetData(string title, Vector3 position, PlacesData.PlaceInfo? placesInfo, EventDTO eventDTO);

        void SetCategorySprite(Sprite sprite);

        void SetZoom(float baseScale, float baseZoom, float zoom);

        GameObject? GetGameObject();
    }
}
