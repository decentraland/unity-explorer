using Cysharp.Threading.Tasks;
using DCL.CharacterPreview;
using DCL.ExplorePanel;
using DCL.UI;
using DCL.UI.Credits;
using DCL.UI.ProfileElements;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utility;

namespace DCL.Shop
{
    public class ShopView : MonoBehaviour
    {
        private const string BADGE_OVERFLOW = "99+";
        private const int BADGE_MAX = 99;
        private const int SEARCH_DEBOUNCE_MS = 500;
        private const float CART_BUMP_SCALE = 0.25f;
        private const float CART_BUMP_DURATION = 0.3f;
        private const float JOLLYDAYS_HOLD_SHARE = 0.4f;
        private const float JOLLYDAYS_BLEND_SHARE = 0.1f;

        private static readonly Vector3[] CORNERS = new Vector3[4];

        [field: Header("Header")]
        [field: SerializeField] public RectTransform HeaderControls { get; private set; } = null!;
        [field: SerializeField] public SectionTab[] SectionTabs { get; private set; } = Array.Empty<SectionTab>();
        [field: SerializeField] public SearchBarView SearchBar { get; private set; } = null!;
        [field: SerializeField] public DropdownView SortDropdown { get; private set; } = null!;
        [field: SerializeField] public ShopFiltersPanelView Filters { get; private set; } = null!;
        [field: SerializeField] public GameObject ManaPanel { get; private set; } = null!;
        [field: SerializeField] public TMP_Text ManaBalanceText { get; private set; } = null!;
        [field: SerializeField] public CreditsPanelView CreditsPanel { get; private set; } = null!;
        [field: SerializeField] public Button CartButton { get; private set; } = null!;
        [field: SerializeField] public GameObject CartBadge { get; private set; } = null!;
        [field: SerializeField] public TMP_Text CartBadgeText { get; private set; } = null!;

        [field: Header("Columns")]
        [field: SerializeField] public CharacterPreviewView CharacterPreview { get; private set; } = null!;
        [field: SerializeField] public GameObject PreviewNametagRoot { get; private set; } = null!;
        [field: SerializeField] public SimpleUserNameElement PreviewNametag { get; private set; } = null!;
        [field: SerializeField] public RectTransform Main { get; private set; } = null!;
        [field: SerializeField] public ShopItemPanelView ItemPanel { get; private set; } = null!;
        [field: SerializeField] public float ItemPanelInset { get; private set; } = 398f;

        [field: Header("Sections")]
        [field: SerializeField] public ShopOverviewView OverviewView { get; private set; } = null!;
        [field: SerializeField] public ShopGridSectionView WearablesView { get; private set; } = null!;
        [field: SerializeField] public ShopGridSectionView EmotesView { get; private set; } = null!;
        [field: SerializeField] public ShopNamesSectionView NamesView { get; private set; } = null!;
        [field: SerializeField] public GameObject LandsRoot { get; private set; } = null!;
        [field: SerializeField] public ShopGridSectionView FavoritesView { get; private set; } = null!;

        [field: Header("Jollydays")]
        [field: SerializeField] public ShopJollydaysBackdropView JollydaysBackdrop { get; private set; } = null!;
        [field: SerializeField] public GameObject JollydaysToggleRoot { get; private set; } = null!;
        [field: SerializeField] public ToggleView JollydaysToggle { get; private set; } = null!;
        [field: SerializeField] public TMP_Text JollydaysLabel { get; private set; } = null!;
        [field: SerializeField] public Color JollydaysFirstColor { get; private set; } = new (1f, 0.302f, 0.369f);
        [field: SerializeField] public Color JollydaysSecondColor { get; private set; } = new (0.239f, 0.863f, 0.518f);
        [field: SerializeField] public float JollydaysCycleDuration { get; private set; } = 5f;

        [field: Header("Animators")]
        [field: SerializeField] public Animator PanelAnimator { get; private set; } = null!;
        [field: SerializeField] public Animator HeaderAnimator { get; private set; } = null!;

        private CancellationTokenSource? searchCts;
        private Tweener? cartBumpTween;
        private Sequence? jollydaysTween;
        private float mainRightInset;
        private bool isCompact;
        private List<TMP_Dropdown.OptionData>? allSortOptions;

        public bool IsSearchBarFocused => SearchBar.inputField.isFocused;

        public event Action<ShopSection>? SectionTabClicked;
        public event Action? CartButtonClicked;
        public event Action? SearchBarSelected;
        public event Action? SearchBarDeselected;
        public event Action<string>? SearchChanged;
        public event Action<ShopSortOption>? SortChanged;
        public event Action<bool>? JollydaysToggleChanged;

        [JetBrains.Annotations.UsedImplicitly] // Unity event function
        private void Awake()
        {
            foreach (SectionTab tab in SectionTabs)
            {
                ShopSection section = tab.Section;
                tab.Tab.Button.onClick.AddListener(() => SectionTabClicked?.Invoke(section));
            }

            CartButton.onClick.AddListener(() => CartButtonClicked?.Invoke());
            SearchBar.inputField.onValueChanged.AddListener(OnSearchValueChanged);
            SearchBar.inputField.onSubmit.AddListener(OnSearchSubmitted);
            SearchBar.clearSearchButton.onClick.AddListener(OnSearchCleared);
            SearchBar.inputField.onSelect.AddListener(_ => SearchBarSelected?.Invoke());
            SearchBar.inputField.onDeselect.AddListener(_ => SearchBarDeselected?.Invoke());
            SortDropdown.Dropdown.onValueChanged.AddListener(index => SortChanged?.Invoke((ShopSortOption)index));
            JollydaysToggle.Toggle.onValueChanged.AddListener(isOn => JollydaysToggleChanged?.Invoke(isOn));
            mainRightInset = -Main.offsetMax.x;
        }

        [JetBrains.Annotations.UsedImplicitly] // Unity event function
        private void OnDisable()
        {
            ResetCartBump();
            StopJollydaysCycle();
        }

        [JetBrains.Annotations.UsedImplicitly] // Unity event function
        private void OnDestroy() =>
            searchCts.SafeCancelAndDispose();

        public void SetViewActive(bool isActive) =>
            gameObject.SetActive(isActive);

        public void PlayAnimator(int triggerId)
        {
            PanelAnimator.SetTrigger(triggerId);
            HeaderAnimator.SetTrigger(triggerId);
        }

        public void ResetAnimator()
        {
            PanelAnimator.Rebind();
            HeaderAnimator.Rebind();
            PanelAnimator.Update(0);
            HeaderAnimator.Update(0);
        }

        /// <summary>
        ///     Selects the tab and shows the empty roots; the other sections are shown by their controllers.
        /// </summary>
        public void ShowSection(ShopSection section)
        {
            foreach (SectionTab tab in SectionTabs)
                tab.Tab.SetSelected(tab.Section == section);

            LandsRoot.SetActive(section == ShopSection.Lands);
        }

        public void SetSectionTabVisible(ShopSection section, bool visible)
        {
            foreach (SectionTab tab in SectionTabs)
            {
                if (tab.Section == section)
                    tab.Tab.gameObject.SetActive(visible);
            }
        }

        public void SetCompactLayout(bool compact)
        {
            if (isCompact == compact) return;

            isCompact = compact;
            HeaderControls.anchoredPosition += new Vector2(compact ? -ExploreSectionModalView.CLOSE_BUTTON_SLOT_WIDTH : ExploreSectionModalView.CLOSE_BUTTON_SLOT_WIDTH, 0f);
        }

        public void SetItemPanelOpen(bool open)
        {
            ItemPanel.gameObject.SetActive(open);
            Main.offsetMax = new Vector2(-(mainRightInset + (open ? ItemPanelInset : 0f)), Main.offsetMax.y);

            // The item panel starts below the pills row, so the row keeps the width the panel takes from the grid
            if (WearablesView.CategoryPills != null)
                WearablesView.CategoryPills.SetRightOverflow(open ? ItemPanelInset : 0f);
        }

        /// <summary>
        ///     Puts the top edge of the item panel on the first row of the given section.
        /// </summary>
        public void AlignItemPanelTop(ShopSection section)
        {
            ShopGridSectionView? grid = GridViewOf(section);

            // A grid starts its first row below its top padding; the overview rows start at the top of their scroll area
            RectTransform scrollArea = grid != null ? (RectTransform)grid.Grid.transform : (RectTransform)OverviewView.Scroll.transform;
            float firstRowInset = grid != null ? grid.Grid.Padding.top : 0f;

            var panel = (RectTransform)ItemPanel.transform;
            var panelParent = (RectTransform)panel.parent;
            scrollArea.GetWorldCorners(CORNERS);
            float top = panelParent.InverseTransformPoint(CORNERS[1]).y - panelParent.rect.yMax - firstRowInset;
            panel.offsetMax = new Vector2(panel.offsetMax.x, top);
        }

        public void SetSearchAndSortVisible(bool visible)
        {
            SearchBar.gameObject.SetActive(visible);
            SortDropdown.gameObject.SetActive(visible);
        }

        public void SetFiltersVisible(bool visible) =>
            Filters.gameObject.SetActive(visible);

        public void SetJollydaysToggleVisible(bool visible)
        {
            JollydaysToggleRoot.SetActive(visible);

            if (!visible)
                StopJollydaysCycle();
            else if (jollydaysTween == null)
                StartJollydaysCycle();
        }

        public void SetJollydaysToggle(bool isOn)
        {
            JollydaysToggle.Toggle.SetIsOnWithoutNotify(isOn);
            JollydaysToggle.SetToggleGraphics(isOn);
        }

        /// <summary>
        ///     Offers only the first sort options of the dropdown, or all of them when no limit is given.
        /// </summary>
        public void LimitSortOptions(int? count)
        {
            allSortOptions ??= SortDropdown.Dropdown.options;

            int shown = count.HasValue ? Math.Min(count.Value, allSortOptions.Count) : allSortOptions.Count;

            if (SortDropdown.Dropdown.options.Count == shown)
                return;

            SortDropdown.Dropdown.options = shown == allSortOptions.Count ? allSortOptions : allSortOptions.GetRange(0, shown);
        }

        public void SetSort(ShopSortOption sort) =>
            SortDropdown.Dropdown.SetValueWithoutNotify((int)sort);

        /// <summary>Sets the search text without raising SearchChanged.</summary>
        public void SetSearchText(string text)
        {
            searchCts.SafeCancelAndDispose();
            searchCts = null;
            SearchBar.inputField.SetTextWithoutNotify(text);
            SearchBar.clearSearchButton.gameObject.SetActive(!string.IsNullOrEmpty(text));
        }

        public void ShowManaBalance(string balance)
        {
            ManaBalanceText.text = balance;
            ManaPanel.SetActive(true);
        }

        public void HideManaBalance() =>
            ManaPanel.SetActive(false);

        public void SetCartBadge(int units)
        {
            CartBadge.SetActive(units > 0);
            CartBadgeText.text = units > BADGE_MAX ? BADGE_OVERFLOW : units.ToString();
        }

        public void PlayCartBump()
        {
            ResetCartBump();
            cartBumpTween = CartButton.transform.DOPunchScale(new Vector3(CART_BUMP_SCALE, CART_BUMP_SCALE, 0f), CART_BUMP_DURATION);
        }

        public void SetCartButtonVisible(bool visible) =>
            CartButton.gameObject.SetActive(visible);

        private ShopGridSectionView? GridViewOf(ShopSection section) =>
            section switch
            {
                ShopSection.Wearables => WearablesView,
                ShopSection.Emotes => EmotesView,
                ShopSection.Favorites => FavoritesView,
                _ => null,
            };

        private void StartJollydaysCycle()
        {
            float hold = JollydaysCycleDuration * JOLLYDAYS_HOLD_SHARE;
            float blend = JollydaysCycleDuration * JOLLYDAYS_BLEND_SHARE;

            JollydaysLabel.color = JollydaysFirstColor;

            jollydaysTween = DOTween.Sequence()
                                    .AppendInterval(hold)
                                    .Append(DOTween.To(() => JollydaysLabel.color, color => JollydaysLabel.color = color, JollydaysSecondColor, blend))
                                    .AppendInterval(hold)
                                    .Append(DOTween.To(() => JollydaysLabel.color, color => JollydaysLabel.color = color, JollydaysFirstColor, blend))
                                    .SetLoops(-1);
        }

        private void StopJollydaysCycle()
        {
            jollydaysTween?.Kill();
            jollydaysTween = null;
        }

        private void ResetCartBump()
        {
            cartBumpTween?.Kill();
            CartButton.transform.localScale = Vector3.one;
        }

        private void OnSearchValueChanged(string text)
        {
            SearchBar.clearSearchButton.gameObject.SetActive(!string.IsNullOrEmpty(text));
            searchCts = searchCts.SafeRestart();
            DebounceSearchAsync(text, searchCts.Token).Forget();
        }

        private void OnSearchSubmitted(string text)
        {
            searchCts.SafeCancelAndDispose();
            searchCts = null;
            SearchChanged?.Invoke(text);
        }

        private void OnSearchCleared()
        {
            SetSearchText(string.Empty);
            SearchChanged?.Invoke(string.Empty);
        }

        private async UniTaskVoid DebounceSearchAsync(string text, CancellationToken ct)
        {
            if (await UniTask.Delay(SEARCH_DEBOUNCE_MS, cancellationToken: ct).SuppressCancellationThrow())
                return;

            SearchChanged?.Invoke(text);
        }

        [Serializable]
        public struct SectionTab
        {
            public ShopSection Section;
            public ButtonWithSelectableStateView Tab;
        }
    }
}
