namespace DCL.Shop
{
    public interface IShopEntryPoint
    {
        void Request(ShopSection? section, string? catalogItemId);
    }
}
