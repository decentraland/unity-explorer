namespace DCL.Landscape
{
    /// <summary>
    ///     Controls when Genesis satellite tiles are created and whether they provide collision.
    /// </summary>
    public enum SatelliteFloorPolicy
    {
        Off,

        /// <summary>Build collidable tiles when the atlas completes. Rendering in Genesis requires no discovered layout.</summary>
        WithColliders,

        /// <summary>Build non-colliding tiles on first display. Show them only in Genesis with an active scenes revision.</summary>
        VisualOnly,
    }
}
