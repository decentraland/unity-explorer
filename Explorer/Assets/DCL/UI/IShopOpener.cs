namespace DCL.UI
{
    public interface IShopOpener
    {
        bool TryOpenShop();

        bool TryOpenItem(string itemUrn);

        void OpenNames();

        void OpenItem(string itemUrn, string fallbackUrl);
    }
}
