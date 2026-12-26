using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.BaseGames;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Input;
using YARG.Integration;
using YARG.Localization;
using YARG.Menu.BaseGame;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Song;

namespace YARG
{
    public class LoadingScreen : MonoSingleton<LoadingScreen>
    {
        public TextMeshProUGUI LoadingPhrase;
        public TextMeshProUGUI SubPhrase;

        [SerializeField]
        private RectTransform _logo;

        // A dark band at the bottom of the set's picture with the logo and the text in it
        private BaseGameBackground _picture;
        private RawImage _band;
        private bool _isLanguageLoaded;

        public static bool IsActive => Instance.gameObject.activeSelf;

        protected override void SingletonAwake()
        {
            // This object owns an override-sorting canvas, so the raycaster on the
            // parent canvas cannot use its full-screen image as an input blocker.
            if (GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }

            _picture = BaseGameBackground.Create(transform, 0f, null);
            _band = CreateBand();
        }

        private void OnEnable()
        {
            // The sets have names, which need a language
            if (_isLanguageLoaded)
                ShowPicture();
        }

        private void OnDisable()
        {
            _picture.Show(null);
        }

        /// <summary>Shows one of the set's pictures with the logo and text at the bottom, or the normal screen without one.</summary>
        private void ShowPicture()
        {
            var picture = SetArtwork.GetLoadingPicture();
            _picture.Show(picture);

            bool hasPicture = picture != null;
            _band.enabled = hasPicture;
            if (hasPicture)
            {
                // The logo has a wide margin in its image
                Place(_logo, Vector2.zero, Vector2.zero, new Rect(-54, -111, 614, 346));
                Place(LoadingPhrase.rectTransform, Vector2.zero, Vector2.right, new Rect(495, 131, -561, 64));
                Place(SubPhrase.rectTransform, Vector2.zero, Vector2.right, new Rect(495, 43, -561, 84));
            }
            else
            {
                Place(_logo, Vector2.zero, Vector2.one, Rect.zero);
                Place(LoadingPhrase.rectTransform, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Rect(0, -222, 0, 64));
                Place(SubPhrase.rectTransform, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Rect(0, -450, 0, 228));
            }

            LoadingPhrase.horizontalAlignment = SubPhrase.horizontalAlignment =
                hasPicture ? HorizontalAlignmentOptions.Left : HorizontalAlignmentOptions.Center;
        }

        /// <param name="rect">The bottom left corner from the lower anchor, and how much larger than the anchors it is.</param>
        private static void Place(RectTransform transform, Vector2 anchorMin, Vector2 anchorMax, Rect rect)
        {
            transform.anchorMin = anchorMin;
            transform.anchorMax = anchorMax;
            transform.offsetMin = rect.min;
            transform.offsetMax = rect.max;
        }

        private RawImage CreateBand()
        {
            // Clear at the top, dark behind the text
            var texture = new Texture2D(1, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < texture.height; y++)
                texture.SetPixel(0, y, new Color(0f, 0f, 0f, 0.99f * Mathf.SmoothStep(1f, 0f, (y - 14f) / 17f)));
            texture.Apply();

            var band = new GameObject("Band", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            band.transform.SetParent(transform, false);
            band.transform.SetSiblingIndex(1);
            band.texture = texture;
            band.raycastTarget = false;
            Place(band.rectTransform, Vector2.zero, Vector2.right, new Rect(0, 0, 0, 390));
            return band;
        }

        private async void Start()
        {
            using var context = new LoadingContext();
            var serverCheck = SongDownloads.CheckServer();

            // Load language
            try
            {
                await LocalizationManager.LoadLanguage(context);
                _isLanguageLoaded = true;
                ShowPicture();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e);
            }

            // Check for bad paths
            if (PathHelper.PathError)
            {
                // We may well not be able to localize, so don't even try
                DialogManager.Instance.ShowMessage("Error creating persistent data directory", $"YARG was unable to create persistent data directory: \n\n{CommandLineArgs.PersistentDataPath}\n\nThis is an unrecoverable error, so YARG will exit.");
                await DialogManager.Instance.WaitUntilCurrentClosed();
                Quit();
            }

            // Load Discord right after (this requires localization)
            try
            {
                DiscordController.Instance.Initialize();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e);
            }

            // Load sources and genre mappings concurrently
            await UpdateSourcesAndGenres(context);

            MicrophoneWatcher.Start();

            // Initialize phoneme dictionary (must load on main thread, parse on thread pool)
            var cmudictAsset = Resources.Load<TextAsset>("cmudict");
            if (cmudictAsset == null)
            {
                YargLogger.LogError("Failed to load cmudict.txt from Resources");
            }
            else
            {
                var dictText = cmudictAsset.text;
                await UniTask.RunOnThreadPool(() =>
                {
                    YARG.Core.Chart.LipsyncGenerator.Initialize(dictText);
                    YargLogger.LogInfo("Initialized phoneme dictionary");
                });
            }

            // Fast scan (cache read) on startup
            await SongContainer.RunRefresh(true, context);
            await SongDownloads.OnLibraryLoaded(serverCheck);
        }

        private static async UniTask UpdateSourcesAndGenres(LoadingContext context)
        {
            var tasks = new List<string> { "Song Sources", "Genres" };
            context.SetLoadingText("Updating Song Sources and Genres...");

            RefreshText();

            try
            {
                await UniTask.WhenAll(
                    TaskWrapper(SongSources.LoadSources(), "Song Sources"),
                    TaskWrapper(Genrelizer.LoadGenreMappings(), "Genres")
                    );
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex);
            }

            return;

            async UniTask TaskWrapper(UniTask task, string name)
            {
                try
                {
                    await task;
                }
                finally
                {
                    tasks.Remove(name);
                    RefreshText();
                }
            }

            void RefreshText()
            {
                if (tasks.Count > 0)
                {
                    context.SetSubText(string.Join(", ", tasks));
                }
            }
        }

        private void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
			Application.Quit();
#endif
        }
    }

    public sealed class LoadingContext : IDisposable
    {
        private static int _activeContextCount;

        private bool _disposed;
        private readonly IDisposable _inputBlocker;

        private struct QueuedTask
        {
            public string Text;
            public string SubText;
            public UniTask Task;
        }

        private readonly Queue<QueuedTask> _queue = new();

        public LoadingContext()
        {
            _inputBlocker = Navigator.Instance.PushInputBlocker();

            _activeContextCount++;
            LoadingScreen.Instance.gameObject.SetActive(true);
        }

        public void SetLoadingText(string phrase, string sub = null)
        {
            LoadingScreen.Instance.LoadingPhrase.text = phrase;
            LoadingScreen.Instance.SubPhrase.text = sub;
        }

        public void SetSubText(string sub)
        {
            LoadingScreen.Instance.SubPhrase.text = sub;
        }

        /// <summary>
        /// Adds a parallelizable action to the loading queue
        /// </summary>
        /// <remarks>Only add tasks that don't explicitly require the main thread</remarks>
        public void Queue(UniTask task, string title = "Loading...", string sub = null)
        {
            _queue.Enqueue(new QueuedTask
            {
                Text = title,
                SubText = sub,
                Task = task,
            });
        }

        public async UniTask Wait()
        {
            while (_queue.TryDequeue(out var node))
            {
                SetLoadingText(node.Text, node.SubText);

                try
                {
                    await node.Task;
                }
                catch (Exception ex)
                {
                    YargLogger.LogException(ex);
                }
            }
            GC.Collect();
        }

        public async void Dispose()
        {
            if (_disposed) return;

            _disposed = true;

            try
            {
                await Wait();
            }
            finally
            {
                _inputBlocker.Dispose();

                _activeContextCount = Math.Max(0, _activeContextCount - 1);
                if (_activeContextCount == 0)
                {
                    LoadingScreen.Instance.gameObject.SetActive(false);
                }

                GC.SuppressFinalize(this);
            }
        }

        ~LoadingContext()
        {
            YargLogger.LogError("Loading context was not disposed!");
            // Disposing is not safe here, as GC is done on a separate thread
        }
    }
}
