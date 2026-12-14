using System;

namespace DCL.Shop
{
    public class ShopPendingSection
    {
        private readonly ShopSection[] unreleasedSections;
        private ShopSection section = ShopSection.All;
        private string? itemId;

        public ShopPendingSection(ShopSection[] unreleasedSections)
        {
            this.unreleasedSections = unreleasedSections;
        }

        public void Request(ShopSection requested)
        {
            if (Array.IndexOf(unreleasedSections, requested) >= 0)
                return;

            section = requested;
        }

        public void RequestItem(string catalogItemId)
        {
            itemId = catalogItemId;
        }

        public ShopSection Take()
        {
            ShopSection taken = section;
            section = ShopSection.All;
            return taken;
        }

        public string? TakeItem()
        {
            string? taken = itemId;
            itemId = null;
            return taken;
        }
    }
}
