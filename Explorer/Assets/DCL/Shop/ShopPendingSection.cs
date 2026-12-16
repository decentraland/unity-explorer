using System;

namespace DCL.Shop
{
    public class ShopPendingSection
    {
        private readonly ShopSection[] unreleasedSections;
        private ShopSection section = ShopSection.All;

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

        public ShopSection Take()
        {
            ShopSection taken = section;
            section = ShopSection.All;
            return taken;
        }
    }
}
