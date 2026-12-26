using System.Diagnostics.CodeAnalysis;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Settings;
using YARG.Helpers.Extensions;
using YARG.Core.Audio;
using YARG.Core.Song;
using YARG.Song;
using System.Threading.Tasks;
using System.Linq;
using YARG.BaseGames;

namespace YARG.Menu.Persistent
{
    public class MusicPlayer : MonoBehaviour
    {
        private static SongEntry _nowPlaying = null;
        public static SongEntry NowPlaying => _nowPlaying;

        private object _lock = new();
        private StemMixer _mixer = null;

        [SerializeField]
        private Image _playPauseButton;
        [SerializeField]
        private TextMeshProUGUI _songText;
        [SerializeField]
        private TextMeshProUGUI _artistText;

        [Space]
        [SerializeField]
        private Sprite _playSprite;
        [SerializeField]
        private Sprite _pauseSprite;

        private async void OnEnable()
        {
            _songText.text = _artistText.text = string.Empty;
            BaseGameLibrary.Changed += OnBaseGameChanged;

            // Wait until the loading is done
            await UniTask.WaitUntil(() => !LoadingScreen.IsActive);

            // Disable if there are no songs to play
            if (SongContainer.Count <= 0)
            {
                gameObject.SetActive(false);
                return;
            }
            StemSettings.ApplySettings = SettingsManager.Settings.ApplyVolumesInMusicPlayer.Value;
            NextSong();
        }

        private void OnDisable()
        {
            BaseGameLibrary.Changed -= OnBaseGameChanged;
            StemSettings.ApplySettings = SettingsManager.Settings.ApplyVolumesInMusicLibrary.Value; // reset to default value
            lock (_lock)
            {
                _mixer?.Dispose();
                _mixer = null;
            }
        }

        /// <summary>
        /// A random song from the selected base game (all songs for "Everything"), so the menu music
        /// matches the game being played.
        /// </summary>
        private static SongEntry PickSong()
        {
            var scope = BaseGameLibrary.ScopePredicate;
            if (scope == null)
                return SongContainer.GetRandomSong();

            var songs = SongContainer.Songs.Where(scope).ToList();
            return songs.Count > 0 ? songs.Pick() : SongContainer.GetRandomSong();
        }

        private void OnBaseGameChanged()
        {
            // Move on straight away if the song playing is no longer part of the selection.
            var scope = BaseGameLibrary.ScopePredicate;
            if (_nowPlaying != null && scope != null && !scope(_nowPlaying))
                NextSong();
        }

        private static StemMixer LoadMusic(SongEntry entry)
        {
            const float SPEED = 1f;
            double volume = SettingsManager.Settings.MusicPlayerVolume.Value;
            bool censor = SettingsManager.Settings.CensorMatureContent.Value;
            if (SongDownloads.IsHere(entry))
            {
                return entry.LoadAudio(SPEED, volume, censor, SongStem.Crowd);
            }

            var music = SongDownloads.Store.OpenMusic(entry.FullSong.Value.Sha256, censor);
            if (music == null)
            {
                return null;
            }

            // The server has made it as loud as the rest already
            var mixer = GlobalAudioHandler.LoadCustomFile(entry.Name, music, SPEED, volume, normalize: false);
            if (mixer == null)
            {
                music.Dispose();
            }

            return mixer;
        }

        private static Task<StemMixer> _current;
        public async void NextSong()
        {
            const int MAX_TRIES = 20;
            for (int tries = 0; tries < MAX_TRIES; tries++)
            {
                var entry = PickSong();
                if (entry == _nowPlaying)
                {
                    continue;
                }
                _nowPlaying = entry;

                Task<StemMixer> task;
                lock (_lock)
                {
                    _current = task = Task.Run(() => LoadMusic(entry));
                }

                var mixer = await task;
                // Switched off while it was loading. Opening more songs would only be in the way.
                if (!gameObject.activeSelf)
                {
                    mixer?.Dispose();
                    return;
                }

                if (mixer == null)
                {
                    continue;
                }

                lock (_lock)
                {
                    if (_current != task)
                    {
                        mixer.Dispose();
                        continue;
                    }

                    _mixer?.Dispose();
                    _mixer = mixer;
                    _mixer.SongEnd += () =>
                    {
                        _mixer.Dispose();
                        _mixer = null;
                        NextSong();
                    };
                    _mixer.Play();

                    _songText.text = _nowPlaying.Name;
                    _artistText.text = BaseGameCatalog.FormatArtist(_nowPlaying.Artist, _nowPlaying.IsMaster);
                    _playPauseButton.sprite = _pauseSprite;
                }
                return;
            }
            _nowPlaying = null;
        }

        public void UpdateVolume(double volume)
        {
            lock (_lock)
            {
                _mixer?.SetVolume(volume);
            }
        }

        public void TogglePlay()
        {
            lock (_lock)
            {
                if (_mixer == null)
                {
                    return;
                }

                if (!_mixer.IsPaused)
                {
                    _mixer.Pause();
                    _playPauseButton.sprite = _playSprite;
                }
                else
                {
                    _mixer.Play();
                    _playPauseButton.sprite = _pauseSprite;
                }
            }
        }
    }
}