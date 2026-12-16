using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Services;
using UnityEngine;
using UnityEngine.Networking;

namespace OutfitStudio
{
    /// <summary>
    /// Looks up what the web shop (decentraland.org/shop) charges for items, in Credits.
    ///
    /// The shop prices in Credits, not MANA, and the Credit price is set per item rather than
    /// derived from the MANA price (verified: 7.5 MANA sells for 75 Credits, 125 MANA for 60, 5 MANA
    /// for 25), so it can't be computed from /v2/catalog's <c>price</c>. Only the endpoint the shop
    /// browses, GET /v3/catalog/unified, carries it (<c>priceCredits</c>). That endpoint lists
    /// primary sales only: an item that is sold out or only resold has no Credit price at all.
    ///
    /// Repeating <c>contractAddress</c> ORs the collections, so one request covers a whole outfit.
    /// Callback-based for the same reason <see cref="CatalogService"/> is: it runs in the editor.
    /// </summary>
    public static class ShopPriceService
    {
        /// <summary>USD per Credit, from the shop's entry Credit pack (40 Credits for $5.99) - what
        /// a user buying Credits to get the outfit actually pays. Bigger packs are cheaper per Credit
        /// (down to ~$0.111 with 540 for $59.99).</summary>
        public const float USD_PER_CREDIT = 5.99f / 40f;

        // A collection holds at most a few hundred items; this keeps every item of every requested
        // collection in one page.
        private const int PAGE_SIZE = 1000;

        private static string Endpoint =>
            $"https://marketplace-api.decentraland.{APIService.Environment}/v3/catalog/unified";

        /// <summary>The lookup key for an item: "{contractAddress}-{itemId}", lowercase - the same
        /// shape as /v2/catalog's <c>id</c>.</summary>
        public static string Key(string contractAddress, string itemId) =>
            $"{contractAddress}-{itemId}".ToLowerInvariant();

        /// <summary>
        /// Fetches the Credit price of every primary-sale item in the given collections, keyed by
        /// <see cref="Key"/>. Items missing from the result aren't for sale in the shop.
        /// </summary>
        public static void FetchCredits(IEnumerable<string> contractAddresses,
            Action<Dictionary<string, int>> onSuccess, Action<string> onError)
        {
            var contracts = contractAddresses.Where(c => !string.IsNullOrEmpty(c))
                .Select(c => c.ToLowerInvariant()).Distinct().ToArray();

            if (contracts.Length == 0)
            {
                onSuccess?.Invoke(new Dictionary<string, int>());
                return;
            }

            var sb = new StringBuilder(Endpoint);
            sb.AppendFormat("?first={0}&skip=0&listingType=primary&onSale=true&groupBy=item", PAGE_SIZE);
            foreach (var contract in contracts)
                sb.AppendFormat("&contractAddress={0}", contract);

            var url = sb.ToString();
            var request = UnityWebRequest.Get(url);
            var operation = request.SendWebRequest();

            operation.completed += _ =>
            {
                try
                {
                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        onError?.Invoke($"{request.error} ({url})");
                        return;
                    }

                    var page = JsonUtility.FromJson<Page>(request.downloadHandler.text);

                    if (page?.data == null)
                    {
                        onError?.Invoke($"Unexpected shop response ({url})");
                        return;
                    }

                    var prices = new Dictionary<string, int>();
                    foreach (var item in page.data)
                        prices[Key(item.contractAddress, item.itemId)] = item.priceCredits;

                    onSuccess?.Invoke(prices);
                }
                catch (Exception e)
                {
                    onError?.Invoke(e.Message);
                }
                finally
                {
                    request.Dispose();
                }
            };
        }

        // Only the fields read; JsonUtility ignores the rest of the payload.
        [Serializable]
        private class Page
        {
            public Item[] data;
        }

        [Serializable]
        private class Item
        {
            public string contractAddress;
            public string itemId;
            public int priceCredits;
        }
    }
}
