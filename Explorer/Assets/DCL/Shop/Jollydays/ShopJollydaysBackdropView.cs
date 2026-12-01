using DG.Tweening;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DCL.Shop
{
    /// <summary>
    ///     The winter backdrop of the shop: a colour layer and snow layers that fade in and out together. Each snow
    ///     layer is a tiled flake texture scrolled down in a seamless loop.
    /// </summary>
    public class ShopJollydaysBackdropView : MonoBehaviour
    {
        // Whole tiles a snow layer falls in one loop; whole numbers make the end of the loop match its start
        private const int FALL_TILES_PER_LOOP = 6;

        [field: SerializeField] public CanvasGroup Layers { get; private set; } = null!;
        [field: SerializeField] public SnowLayer[] SnowLayers { get; private set; } = Array.Empty<SnowLayer>();
        [field: SerializeField] public float FadeDuration { get; private set; } = 0.4f;

        private readonly List<Tween> snowTweens = new ();

        private Tween? fadeTween;
        private bool isVisible;

        public void SetVisible(bool visible)
        {
            if (isVisible == visible)
                return;

            isVisible = visible;
            fadeTween?.Kill();

            if (visible)
            {
                Layers.gameObject.SetActive(true);
                StartSnow();
                fadeTween = Layers.DOFade(1f, FadeDuration);
            }
            else
                fadeTween = Layers.DOFade(0f, FadeDuration).OnComplete(HideLayers);
        }

        [JetBrains.Annotations.UsedImplicitly] // Unity event function
        private void OnDisable()
        {
            fadeTween?.Kill();
            fadeTween = null;
            isVisible = false;
            Layers.alpha = 0f;
            HideLayers();
        }

        [JetBrains.Annotations.UsedImplicitly] // Unity event function
        private void OnRectTransformDimensionsChange()
        {
            // The tiling of each layer depends on its size
            if (isVisible)
                StartSnow();
        }

        private void HideLayers()
        {
            StopSnow();
            Layers.gameObject.SetActive(false);
        }

        private void StartSnow()
        {
            StopSnow();

            foreach (SnowLayer layer in SnowLayers)
            {
                RawImage image = layer.Image;
                Rect area = image.rectTransform.rect;
                float tilesWide = area.width / layer.TileSize;
                float tilesHigh = area.height / layer.TileSize;
                int driftTiles = layer.DriftTiles;

                // Moving the sampled area up the texture moves the flakes down the screen
                snowTweens.Add(DOTween.To(() => 0f, progress => image.uvRect = new Rect(progress * driftTiles, progress * FALL_TILES_PER_LOOP, tilesWide, tilesHigh),
                                           1f, FALL_TILES_PER_LOOP * layer.TileSize / layer.FallSpeed)
                                      .SetEase(Ease.Linear)
                                      .SetLoops(-1));
            }
        }

        private void StopSnow()
        {
            foreach (Tween tween in snowTweens)
                tween.Kill();

            snowTweens.Clear();
        }

        [Serializable]
        public struct SnowLayer
        {
            public RawImage Image;

            /// <summary>Canvas units covered by one repetition of the flake texture.</summary>
            public float TileSize;

            /// <summary>Canvas units per second.</summary>
            public float FallSpeed;

            /// <summary>Whole tiles the layer drifts sideways during one loop, which leans the fall.</summary>
            public int DriftTiles;
        }
    }
}
