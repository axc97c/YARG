using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Helpers.Extensions;

namespace YARG.Menu.BaseGame
{
    /// <summary>
    /// A full-screen, darkened image drawn behind a menu (and over the animated 3D backdrop),
    /// used to show a base game's artwork.
    /// </summary>
    public class BaseGameBackground : MonoBehaviour
    {
        private GameObject _content;
        private RawImage _image;
        private AspectRatioFitter _fitter;
        private Texture2D _texture;
        private string _path;
        private CancellationTokenSource _cts;

        /// <summary>Adds a background as the first child of <paramref name="parent"/>, which must be on a canvas.</summary>
        public static BaseGameBackground Create(Transform parent, float shade = 0.55f)
        {
            var root = new GameObject("Base Game Background", typeof(RectTransform), typeof(Canvas));
            var rootRect = (RectTransform) root.transform;
            rootRect.SetParent(parent, false);
            rootRect.SetAsFirstSibling();
            Stretch(rootRect);

            // Its own canvas, sorted below the menu, so the menu stays on top.
            var canvas = root.GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = -1;

            var background = root.AddComponent<BaseGameBackground>();
            background._content = new GameObject("Content", typeof(RectTransform));
            var contentRect = (RectTransform) background._content.transform;
            contentRect.SetParent(rootRect, false);
            Stretch(contentRect);

            var image = new GameObject("Image", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            image.transform.SetParent(contentRect, false);
            background._image = image.GetComponent<RawImage>();
            background._image.raycastTarget = false;
            background._fitter = image.GetComponent<AspectRatioFitter>();
            background._fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;

            // Darken the art so the menu text stays readable.
            var shadeObject = new GameObject("Shade", typeof(RectTransform), typeof(RawImage));
            var shadeRect = (RectTransform) shadeObject.transform;
            shadeRect.SetParent(contentRect, false);
            Stretch(shadeRect);
            var shadeImage = shadeObject.GetComponent<RawImage>();
            shadeImage.color = new Color(0f, 0f, 0f, shade);
            shadeImage.raycastTarget = false;

            background._content.SetActive(false);
            return background;
        }

        /// <summary>Shows the image at <paramref name="path"/>, or nothing when it is null.</summary>
        public void Show(string path)
        {
            if (path == _path)
                return;

            _path = path;
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            Load(path, _cts.Token).Forget();
        }

        private async UniTaskVoid Load(string path, CancellationToken token)
        {
            Texture2D texture = null;
            if (path != null)
            {
                try
                {
                    // Decoding goes through the native image library, so keep it off the main thread.
                    using var image = await UniTask.RunOnThreadPool(() => YARGImage.Load(path));
                    texture = image?.LoadTexture(true);
                }
                catch (System.Exception e)
                {
                    YargLogger.LogException(e, $"Failed to load background {path}!");
                }
            }

            if (token.IsCancellationRequested || this == null)
            {
                if (texture != null)
                    Destroy(texture);
                return;
            }

            if (_texture != null)
                Destroy(_texture);
            _texture = texture;

            _image.texture = texture;
            if (texture != null)
            {
                // Decoded textures come out flipped.
                _image.uvRect = new Rect(0, 0, 1, -1);
                _fitter.aspectRatio = (float) texture.width / texture.height;
            }

            _content.SetActive(texture != null);
        }

        private void OnDestroy()
        {
            _cts?.Cancel();
            if (_texture != null)
                Destroy(_texture);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
