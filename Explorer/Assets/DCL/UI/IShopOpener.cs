namespace DCL.UI
{
    public interface IShopOpener
    {
        bool TryOpenItem(string itemUrn);

        void OpenShop(string fallbackUrl);

        void OpenNames();

        void OpenItem(string itemUrn, string fallbackUrl);
    }
}
