using System;
using System.Collections.Generic;
using System.Text;

namespace DCL.Shop
{
    public enum ShopStatusFilter
    {
        OnSale,
        All,
        NotForSale,
    }

    public enum ShopSortOption
    {
        Newest,
        Cheapest,
        MostExpensive,
        Name,
    }

    /// <summary>
    ///     The query state of one grid section; the item category and the optional item set are fixed per section
    ///     and survive every reset.
    /// </summary>
    public class ShopGridFilters
    {
        private static readonly Comparison<string> CANONICAL_RARITY_ORDER = static (a, b) => CanonicalRarityIndex(a).CompareTo(CanonicalRarityIndex(b));

        private readonly string fixedCategory;

        public readonly IReadOnlyList<string>? ContractAddresses;
        public readonly IReadOnlyList<string>? ItemIds;

        public string Category;
        public string? SubCategoryKey;
        public readonly List<string> Rarities = new ();
        public int? MinPriceCredits;
        public int? MaxPriceCredits;
        public ShopStatusFilter? ExplicitStatus;
        public bool Smart;
        public bool Deals;
        public ShopSortOption Sort = ShopSortOption.Newest;
        public string SearchText = string.Empty;

        public bool IsSearching => !string.IsNullOrWhiteSpace(SearchText);

        /// <summary>
        ///     Only the on-sale feed can be narrowed to an item set, so a section with one lists nothing else.
        /// </summary>
        public bool IsOnSaleOnly => ContractAddresses != null || ItemIds != null;

        public ShopStatusFilter DefaultStatus => IsSearching && !IsOnSaleOnly ? ShopStatusFilter.All : ShopStatusFilter.OnSale;

        public ShopStatusFilter EffectiveStatus => IsOnSaleOnly ? ShopStatusFilter.OnSale : ExplicitStatus ?? DefaultStatus;

        public bool UsesUnifiedFeed => EffectiveStatus == ShopStatusFilter.OnSale;

        public bool IsStatusChipVisible => ExplicitStatus != null && ExplicitStatus != DefaultStatus;

        public bool HasPriceRange => MinPriceCredits.HasValue || MaxPriceCredits.HasValue;

        public ShopGridFilters(string category = ShopCategoryTree.ALL, IReadOnlyList<string>? contractAddresses = null, IReadOnlyList<string>? itemIds = null)
        {
            fixedCategory = category;
            Category = category;
            ContractAddresses = contractAddresses;
            ItemIds = itemIds;
        }

        public void Reset()
        {
            Category = fixedCategory;
            SubCategoryKey = null;
            Rarities.Clear();
            MinPriceCredits = null;
            MaxPriceCredits = null;
            ExplicitStatus = null;
            Smart = false;
            Deals = false;
            Sort = ShopSortOption.Newest;
            SearchText = string.Empty;
        }

        public void ClearFilters()
        {
            string search = SearchText;
            Reset();
            SearchText = search;
        }

        public void ToggleRarity(string rarity)
        {
            if (Rarities.Remove(rarity))
                return;

            Rarities.Add(rarity);
            Rarities.Sort(CANONICAL_RARITY_ORDER);
        }

        public void SetSingleRarity(string? rarity)
        {
            Rarities.Clear();

            if (rarity != null)
                Rarities.Add(rarity);
        }

        private static int CanonicalRarityIndex(string rarity)
        {
            for (var i = 0; i < ShopCategoryTree.RARITIES.Count; i++)
            {
                if (ShopCategoryTree.RARITIES[i] == rarity)
                    return i;
            }

            return int.MaxValue;
        }

        public string BuildAnalyticsSignature()
        {
            var sb = new StringBuilder(96);
            sb.Append(Category).Append('|').Append(SubCategoryKey).Append('|');

            foreach (string rarity in Rarities)
                sb.Append(rarity).Append(',');

            sb.Append('|').Append(MinPriceCredits).Append('|').Append(MaxPriceCredits).Append('|')
              .Append(EffectiveStatus).Append('|').Append(Smart).Append('|').Append(Deals).Append('|').Append(Sort);

            return sb.ToString();
        }
    }
}
