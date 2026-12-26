using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.BaseGames;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Challenges;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Overshell;
using YARG.Menu.Persistent;
using YARG.Playlists;
using YARG.Song;

namespace YARG.Menu.DifficultySelect
{
    public class DifficultySelectMenu : MonoBehaviour
    {
        private const float MIN_SPEED_PERCENT = 10f;
        private const float MAX_SPEED_PERCENT = 5000f;
        private const float DEFAULT_SPEED_PERCENT = 100f;

        /// <summary>
        /// The saved song speed value
        /// </summary>
        private static float _songSpeed = 1f;

        // Slower songs don't count in a challenge.
        private static float MinSpeedPercent =>
            GlobalVariables.State.CurrentChallenge == null ? MIN_SPEED_PERCENT : DEFAULT_SPEED_PERCENT;
        /// <summary>The speed the challenge song has to be played at; null if it is up to the player.</summary>
        private static float? FixedSongSpeed => GlobalVariables.State.CurrentChallenge?.Song.Speed;

        [SerializeField]
        private TextMeshProUGUI _subHeader;
        [SerializeField]
        private DifficultyRing _difficultyRing;
        [SerializeField]
        private TMP_InputField _speedInput;
        [SerializeField]
        private TextMeshProUGUI _loadingPhrase;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _songTitleText;
        [SerializeField]
        private TextMeshProUGUI _artistText;
        [SerializeField]
        private Image _sourceIcon;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _headerText;

        private void OnEnable()
        {
            var state = GlobalVariables.State;
            var song = state.CurrentSong;

            string subHeaderKey = state.IsPractice ? "Practice"
                : state.CurrentChallenge != null ? "Challenges" : "Quickplay";
            _subHeader.text = Localize.Key("Menu.Main.Options", subHeaderKey);
            _headerText.text = Localize.Key("Menu.DifficultySelect", "Band.Title");

            float speedPercent = FixedSongSpeed * 100f ?? Mathf.Max(_songSpeed * 100f, MinSpeedPercent);
            _speedInput.text = $"{Mathf.RoundToInt(speedPercent)}%";
            _speedInput.interactable = FixedSongSpeed == null;

            _songTitleText.text = song.Name;
            _artistText.text = BaseGameCatalog.FormatArtist(song.Artist, song.IsMaster);
            _loadingPhrase.text = RichTextUtils.StripRichTextTags(song.LoadingPhrase, RichTextTags.BadTags | RichTextTags.Subscript | RichTextTags.Superscript);

            _sourceIcon.sprite = SongSources.SourceToIcon(song.Source);
            bool hasSourceIcon = _sourceIcon.sprite != null;
            _sourceIcon.gameObject.SetActive(hasSourceIcon);

            var songs = Setlist.IsPlaying
                ? Setlist.ResolveRemainingSongs()
                : GetSongsWithoutSetlist();
            bool isCareer = state.CurrentCareer is not null;
            MenuManager.Instance.Overshell.OpenSong(
                new SongChoice(songs, song, isCareer),
                ringTemplate: _difficultyRing,
                startSong: LoadGameplay,
                exitMenu: MenuManager.Instance.PopMenu);
        }

        /// <summary>
        /// The songs to choose an instrument and difficulty for: usually the current one, but every song of a run,
        /// because the later ones reuse the choice.
        /// </summary>
        private static List<SongEntry> GetSongsWithoutSetlist() =>
            GlobalVariables.State.CurrentChallenge is { Challenge: { Limits: { Run: true } } } context
                ? context.Challenge.Songs.Select(song => song.Entry).ToList()
                : new List<SongEntry> { GlobalVariables.State.CurrentSong };

        private void OnDisable()
        {
            MenuManager.Instance.Overshell.CloseStrip();
        }

        private void LoadGameplay()
        {
            // Whoever joined or changed profile here may have a run already, so let them pick again with that shown
            if (GlobalVariables.State.CurrentChallenge is { } context && !ChallengeMenu.CanBegin(context.Challenge))
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Challenges.CannotBegin"));
                MenuManager.Instance.PopMenu();
                return;
            }

            float speed = ParseSpeedPercent(_speedInput.text) / 100f;
            if (FixedSongSpeed == null)
            {
                _songSpeed = speed;
            }

            GlobalVariables.State.SongSpeed = FixedSongSpeed ?? speed;

            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
        }

        private static float ParseSpeedPercent(string text)
        {
            string typed = text.TrimEnd('%');
            bool parsed = float.TryParse(typed, NumberStyles.Number, null, out float typedPercent);
            float percent = parsed ? typedPercent : DEFAULT_SPEED_PERCENT;
            return Mathf.Clamp(percent, MinSpeedPercent, MAX_SPEED_PERCENT);
        }

        public void SongSpeedEndEdit(string text)
        {
            int wholePercent = (int) ParseSpeedPercent(text);

            _speedInput.SetTextWithoutNotify($"{wholePercent}%");
        }
    }
}
