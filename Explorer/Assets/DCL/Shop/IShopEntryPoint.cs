namespace DCL.Shop
{
    public interface IShopEntryPoint
    {
        void RequestSection(ShopSection section);

        void RequestItem(string catalogItemId);
    }
}
