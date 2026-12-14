namespace DCL.UI
{
    public interface IShopOpener
    {
        bool TryOpenShop();

        bool TryOpenNames();

        bool TryOpenItem(string itemUrn);
    }
}
