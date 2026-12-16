namespace DCL.Shop
{
    /// <summary>
    ///     Lets a host other than the explore panel ask the shop for a section or an item.
    /// </summary>
    public interface IShopEntryPoint
    {
        void RequestSection(ShopSection section);

        void RequestItem(string catalogItemId);
    }
}
