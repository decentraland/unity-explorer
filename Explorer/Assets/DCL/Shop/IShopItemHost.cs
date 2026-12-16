using DCL.MarketplaceCredits.Purchase.Cart;

namespace DCL.Shop
{
    public interface IShopItemHost
    {
        ShopSection CurrentSection { get; }

        ShopItemCardModel? OpenedItem { get; }

        void ShowSection(ShopSection section);

        void OpenItem(ShopItemCardModel model, ShopCartSource source);
    }
}
