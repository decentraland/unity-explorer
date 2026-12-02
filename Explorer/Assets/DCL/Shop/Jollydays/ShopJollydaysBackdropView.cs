using DG.Tweening;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DCL.Shop
{
    public class ShopJollydaysBackdropView : MonoBehaviour
    {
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
                float tileSize = layer.TileSize;
                int driftTiles = layer.DriftTiles;

                snowTweens.Add(DOTween.To(() => 0f, progress =>
                                           {
                                               Rect area = image.rectTransform.rect;
                                               image.uvRect = new Rect(progress * driftTiles, progress * FALL_TILES_PER_LOOP, area.width / tileSize, area.height / tileSize);
                                           },
                                           1f, FALL_TILES_PER_LOOP * tileSize / layer.FallSpeed)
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
            public float TileSize;
            public float FallSpeed;
            public int DriftTiles;
        }
    }
}
