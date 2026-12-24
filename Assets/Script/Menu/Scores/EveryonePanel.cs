using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Tour;
using YARG.Menu.Updates;
using YARG.Online;
using YARG.Online.Progress;
using YARG.Player;
using YARG.Scores;

namespace YARG.Menu.Scores
{
    /// <summary>
    /// Everyone's best scores on a song, on the instrument of the first player. In the song list and on the score screen.
    /// </summary>
    public class EveryonePanel : MonoBehaviour
    {
        private const int MAX_NAME = 14;
        private const float PADDING = 14f;
        private const float LINE = 1.35f;
        private const string YOU = "#FFD43B";

        private int _rows;
        private float _fontSize;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _names;
        private TextMeshProUGUI _difficulties;
        private TextMeshProUGUI _scores;

        /// <summary>What it shows, for the remote control.</summary>
        public string Text => string.Join("\n", _title.text, _names.text, _difficulties.text, _scores.text);

        /// <summary>Starts hidden, in the middle of <paramref name="parent"/>. Its height follows from the scores.</summary>
        /// <param name="template">A label with the font to use.</param>
        /// <param name="rows">The most people to show.</param>
        public static EveryonePanel Create(Transform parent, TextMeshProUGUI template, float width, int rows, float fontSize)
        {
            var rect = TourUi.Child(parent, "Everyone's Scores");
            rect.sizeDelta = new Vector2(width, 0f);
            rect.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var background = rect.gameObject.AddComponent<Image>();
            background.color = new Color(0f, 0f, 0f, 0.75f);
            background.raycastTarget = false;

            var panel = rect.gameObject.AddComponent<EveryonePanel>();
            panel._rows = rows;
            panel._fontSize = fontSize;
            panel._title = AddText(0f, TextAlignmentOptions.TopLeft);
            panel._names = AddText(fontSize * LINE, TextAlignmentOptions.TopLeft);
            panel._difficulties = AddText(fontSize * LINE, TextAlignmentOptions.TopRight);
            panel._difficulties.rectTransform.offsetMax -= new Vector2(width * 0.27f, 0f);
            panel._scores = AddText(fontSize * LINE, TextAlignmentOptions.TopRight);
            rect.gameObject.SetActive(false);
            return panel;

            TextMeshProUGUI AddText(float top, TextAlignmentOptions alignment)
            {
                var text = TourUi.Child(rect, "Text").gameObject.AddComponent<TextMeshProUGUI>();
                text.font = template.font;
                text.fontSize = fontSize;
                text.alignment = alignment;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.raycastTarget = false;
                TourUi.Stretch(text.rectTransform);
                text.rectTransform.offsetMin = new Vector2(PADDING, PADDING);
                text.rectTransform.offsetMax = new Vector2(-PADDING, -PADDING - top);
                return text;
            }
        }

        /// <summary>Best first. Empty when this copy isn't connected or nobody has joined.</summary>
        public static List<PersonScore> GetScores(SongEntry song)
        {
            var profile = PlayerContainer.Players.FirstOrDefault(player => !player.Profile.IsBot)?.Profile;
            if (profile == null || !ServerConnection.IsConnected || GameProgress.Everyone.IsEmpty ||
                // The scores here are someone else's
                GameProgress.Error is OtherOwnerException)
            {
                return new List<PersonScore>();
            }

            var instruments = MidiDrumkitHelper.GetInstruments(profile.GameMode) ?? new[] { profile.CurrentInstrument };
            var selection = ScoreContainer.ResolveScoreSelection(song.Hash, profile.Id, profile.CurrentInstrument);
            var own = ScoreContainer.GetBestByPoints(song.Hash, instruments, selection);
            return GameProgress.Everyone.Get(song.Hash.ToString(), instruments.Select(instrument => instrument.ToString()).ToList(),
                selection?.ToString(), own == null ? null : new PersonScore
                {
                    Name = ServerConnection.Account.Name,
                    You = true,
                    Difficulty = own.Difficulty.ToString(),
                    Score = own.Score,
                    Stars = (int) own.Stars,
                    Percent = own.GetPercent() * 100,
                    FullCombo = own.IsFc,
                });
        }

        /// <param name="showPlace">Says in the title which place is yours, instead of only what the list is.</param>
        public void Show(SongEntry song, bool showPlace = false)
        {
            var scores = GetScores(song);
            gameObject.SetActive(scores.Count > 0);
            if (scores.Count == 0)
            {
                return;
            }

            var you = scores.Find(score => score.You);
            _title.text = showPlace && you != null
                ? Localize.KeyFormat("Menu.Everyone.Place", you.Place, scores.Count)
                : Localize.Key("Menu.Everyone.Title");

            var shown = scores.Take(_rows).ToList();
            if (you != null && !shown.Contains(you))
            {
                shown[^1] = you;
            }

            _names.text = Join(score => $"{score.Place}  <noparse>{Shorten(score.Name)}</noparse>");
            _difficulties.text = Join(score => Localize.Key("Enum.Difficulty", score.Difficulty));
            _scores.text = Join(score => score.Score.ToString("N0"));
            var rect = (RectTransform) transform;
            rect.sizeDelta = new Vector2(rect.sizeDelta.x,
                2 * PADDING + _fontSize * LINE + _names.GetPreferredValues().y);

            string Join(System.Func<PersonScore, string> column) =>
                string.Join("\n", shown.Select(score => score.You ? $"<color={YOU}>{column(score)}</color>" : column(score)));
        }

        public void Hide() => gameObject.SetActive(false);

        private static string Shorten(string name) => name.Length <= MAX_NAME ? name : name[..(MAX_NAME - 1)] + "…";
    }
}
