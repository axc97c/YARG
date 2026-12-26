using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using YARG.Audio;
using YARG.Core;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.Achievements;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Scores;
using YARG.Settings;
using YARG.Tour;
using static YARG.Menu.Tour.TourText;

namespace YARG.Menu.Tour
{
    /// <summary>The pages of a run.</summary>
    public partial class TourMenu
    {
        private const float PERK_STRIP_HEIGHT = 132f;
        private const double PREVIEW_SCROLL_DELAY = .6;
        private const double PREVIEW_FADE_DURATION = 1.25;

        private readonly PreviewPlayer _previewPlayer = new();
        private SongEntry _previewSong;
        private double _previewDelay;

        private static TourRun Run => TourSession.Run;

        private void AddRunBar()
        {
            var bar = AddStatBar();
            // Green while there is plenty, red when an average song could end it
            float share = Run.Health / Run.MaxHealth;
            var color = share > 0.5f ? MenuData.Colors.NavigationGreen
                : share > 0.25f ? MenuData.Colors.NavigationYellow : MenuData.Colors.NavigationRed;
            AddStat(bar, Get("Run.Health"), $"{Mathf.CeilToInt(Run.Health)} / {Mathf.CeilToInt(Run.MaxHealth)}", share, color);
            AddStat(bar, Get("Run.Retries"), Run.Retries.ToString());
            AddStat(bar, Get("Run.Rerolls"), Run.RerollsLeft.ToString());
            AddStat(bar, Get("Run.Tips"), Run.Tips.ToString(), TourUi.GOLD);

            // The next medal, to show what a Bold song or an objective is worth
            var medals = Run.Rules.Medals;
            int next = medals.FindIndex(medal => Run.TipsEarned < Run.Tour.GetMedalTips(Run.Rules, medals.IndexOf(medal)));
            AddStat(bar, Get("Run.Earned"), next == -1
                ? Run.TipsEarned.ToString()
                : Get("Run.EarnedOf", Run.TipsEarned, Run.Tour.GetMedalTips(Run.Rules, next), medals[next].Name));
        }

        /// <summary>One line that says what this page is for, with more in smaller letters.</summary>
        private void AddTitle(string title, string text)
        {
            var back = TourUi.Child(_page, "Title").gameObject.AddComponent<Image>();
            back.color = TourUi.PANEL;
            var titles = TourUi.Size(TourUi.Group<VerticalLayoutGroup>(back.rectTransform, 4f, new RectOffset(56, 56, 16, 16),
                TextAnchor.UpperLeft), flexWidth: 1);
            _ui.Heading(titles, title, 38f);
            _ui.Body(titles, text, 26f, MenuData.Colors.HeaderSecondary);
        }

        /// <summary>The perks the player has, with a place for each one that still fits.</summary>
        private void AddHeldPerks()
        {
            var strip = TourUi.Size(TourUi.Row(_page, 14f, new RectOffset((int) MARGIN, (int) MARGIN, 0, 16)),
                height: PERK_STRIP_HEIGHT, flexWidth: 1);
            for (int i = 0; i < Math.Max(Run.Rules.Perks.Limit, Run.HeldPerks.Count); i++)
            {
                bool held = i < Run.HeldPerks.Count;
                var panel = TourUi.Size(_ui.Panel(strip, held ? TourUi.PANEL : new Color(0.035f, 0.035f, 0.07f, 0.7f)), 0, 0, 1, 1);
                TourUi.Group<VerticalLayoutGroup>(panel.rectTransform, 2f, new RectOffset(16, 16, 10, 8), TextAnchor.UpperLeft);
                if (!held)
                {
                    TourUi.Size(_ui.Body(panel.transform, Get("Perks.Empty"), 22f, MenuData.Colors.DeactivatedText), flexWidth: 1);
                    continue;
                }

                var perk = Run.GetPerk(Run.HeldPerks[i]);
                TourUi.Size(_ui.Heading(panel.transform, perk.Name, 24f, GetColor(perk)), 0, 30f, 1);
                var text = TourUi.Size(_ui.Body(panel.transform, perk.Text, 20f), 0, 0, 1, 1);
                text.enableAutoSizing = true;
                text.fontSizeMin = 16f;
                text.fontSizeMax = 20f;
            }
        }

        private static Color GetColor(TourPerk perk) => perk.Rare ? TourUi.GOLD : MenuData.Colors.PrimaryText;

        #region Perks

        private void AddPerkCard(Transform area, int count, TourPerk perk, Action confirm)
        {
            var card = AddCard(area, count, 340f, confirm);
            _ui.Body(card, Join(perk.Group, perk.Rare ? Get("Perks.Rare") : Get("Perks.Common")), 22f, TourUi.MUTED,
                TMPro.TextAlignmentOptions.Center);
            TourUi.Size(_ui.Heading(card, perk.Name, 38f, GetColor(perk), TMPro.TextAlignmentOptions.Center), 0, 70f, 1);
            TourUi.Size(_ui.Body(card, perk.Text, 27f, align: TMPro.TextAlignmentOptions.Top), 0, 0, 1, 1);
        }

        private void ShowPerks()
        {
            var buttons = new List<NavigationScheme.Entry>();
            if (Run.PerkSwaps > 0)
            {
                buttons.Add(new NavigationScheme.Entry(MenuAction.Blue, "Menu.Tour.Buttons.SwapPerks", () =>
                {
                    Run.SwapPerks();
                    TourSession.Save();
                    ShowPerks();
                }));
            }

            bool canSkip = Run.Phase == TourPhase.Perks && (Run.PerksFull || Run.PerkOffers.Count == 0);
            if (canSkip)
            {
                buttons.Add(new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Tour.Buttons.KeepPerks", () =>
                {
                    Run.SkipPerk();
                    TourSession.Save();
                    ShowRun();
                }));
            }

            OpenPage(GetHeader(Run), "Menu.Tour.Buttons.Take", ShowTours, buttons.ToArray());
            AddRunBar();
            AddTitle(Get(Run.Phase == TourPhase.StartPerk ? "Perks.Start" : "Perks.AfterStop", Run.CurrentStop.Name),
                canSkip ? Get("Perks.FullText") : Get("Perks.Text"));

            var area = AddCardArea();
            foreach (string id in Run.PerkOffers)
            {
                AddPerkCard(area, Run.PerkOffers.Count, Run.GetPerk(id), () => TakePerk(id, replace =>
                {
                    Run.TakePerk(id, replace);
                    TourSession.Save();
                    ShowRun();
                }, ShowPerks));
            }

            AddHeldPerks();
            Select(0);
        }

        /// <summary>Takes a perk, after asking which one to give up if no more fit.</summary>
        /// <param name="take">Gets the perk to replace; null if there is room.</param>
        /// <param name="back">Goes back to where the perk was chosen.</param>
        private void TakePerk(string id, Action<string> take, Action back)
        {
            if (!Run.PerksFull)
            {
                take(null);
                return;
            }

            OpenPage(GetHeader(Run), "Menu.Tour.Buttons.Replace", back);
            AddRunBar();
            var perk = Run.GetPerk(id);
            AddTitle(Get("Perks.Replace", perk.Name), $"{perk.Name}: {perk.Text}");
            var area = AddCardArea();
            foreach (string held in Run.HeldPerks)
            {
                AddPerkCard(area, Run.HeldPerks.Count, Run.GetPerk(held), () => take(held));
            }

            Select(0);
        }

        #endregion

        #region Stop

        /// <summary>The route and the run so far. Also reached from the song choice, with the back button.</summary>
        private void ShowStop()
        {
            OpenPage(GetHeader(Run), "Menu.Tour.Buttons.ChooseSong", ShowTours,
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Tour.Buttons.GiveUp", () =>
                    Ask(Get("Run.GiveUp"), Get("Run.GiveUpText"), "Menu.Tour.Buttons.EndRun", GiveUp)));
            AddRunBar();
            var list = AddList();
            for (int i = 0; i < Run.Tour.Stops.Count; i++)
            {
                var stop = Run.Tour.Stops[i];
                var right = AddRow(list, $"{i + 1}. {stop.Name}", GetStopLine(Run, i), DescribeStop(Run, i), GoToSongs,
                    i < Run.Stop ? MenuData.Colors.NavigationGreen : i == Run.Stop ? Color.white : null, stop.Name);
                _ui.Heading(right, i < Run.Stop ? Get("Stop.Done")
                        : i == Run.Stop && !Run.NeedsSet ? Get("Stop.Now", Run.Gig + 1, stop.Gigs.Count) : GetStopSize(Run, i),
                    26f, i == Run.Stop ? TourUi.GOLD : MenuData.Colors.HeaderSecondary);
            }

            AddHeldPerks();
            Select(Run.Stop);
        }

        private void GoToSongs()
        {
            if (Run.NeedsSet)
            {
                ShowSets();
                return;
            }

            if (Run.Phase == TourPhase.Stop)
            {
                EnterStop(0);
                return;
            }

            ShowSongs();
        }

        private void EnterStop(int set)
        {
            Run.EnterStop(set);
            TourSession.Save();
            ShowSongs();
        }

        /// <summary>The set lists to choose from at a stop.</summary>
        private void ShowSets()
        {
            OpenPage(GetHeader(Run), "Menu.Tour.Buttons.Select", ShowStop);
            AddRunBar();
            var list = AddList();
            for (int i = 0; i < Run.CurrentStop.Sets.Count; i++)
            {
                int index = i;
                var set = Run.CurrentStop.Sets[i];
                var right = AddRow(list, set.Name, set.Venue == null ? null : TourVenues.GetDisplayName(set.Venue), DescribeSet(set),
                    () => EnterStop(index));
                _ui.Heading(right, Join(Count("Songs", set.Songs.Count), set.Tips == 0 ? null : Get("Songs.Bonus", Signed(set.Tips))), 26f,
                    MenuData.Colors.HeaderSecondary);
            }

            Select(0);
        }

        private void GiveUp()
        {
            Run.GiveUp();
            TourSession.Save();
            ShowEnd();
            // Its fans may have given a new rank
            AchievementBanner.ShowNew();
        }

        #endregion

        #region Songs

        private void ShowSongs()
        {
            OpenPage(GetHeader(Run), "Menu.Tour.Buttons.Play", ShowStop, Run.RerollsAllowed
                ? new[] { new NavigationScheme.Entry(MenuAction.Blue, "Menu.Tour.Buttons.Reroll", Reroll) }
                : Array.Empty<NavigationScheme.Entry>());
            AddRunBar();

            var objective = Run.Objective;
            var twist = Run.Twist;
            AddTitle(Join(GetPlace(Run), Run.IsHeadliner ? Get("Songs.Headliner") : null),
                Run.Offers.Count == 0 ? Get("Songs.None") : string.Join("\n",
                    $"<color=#FFD43A>{objective.Name}</color>  {objective.Text}. {GetTargets(Run, Run.Stop)}",
                    twist == null ? "" : $"<color=#FFD43A>{twist.Name}</color>  {twist.Text}").TrimEnd());

            var area = AddCardArea();
            for (int i = 0; i < Run.Offers.Count; i++)
            {
                int index = i;
                AddSongCard(area, Run.Offers[i], () => TourSession.PlaySong(index));
            }

            if (Run.Offers.Count > 0)
            {
                Select(0);
            }
        }

        private void Reroll()
        {
            if (!Run.CanReroll)
            {
                ToastManager.ToastInformation(Get("Songs.NoRerolls"));
                return;
            }

            Run.Reroll();
            TourSession.Save();
            ShowSongs();
        }

        private void AddSongCard(Transform area, TourOffer offer, Action play)
        {
            var song = Run.GetSong(offer);
            bool hidden = Run.Effects.Has(TourEffectType.HideSongs);
            // A preview would give away a hidden song
            var card = AddCard(area, Run.Offers.Count, 540f, play, hidden ? null : () => StartPreview(song.Entry));
            const TMPro.TextAlignmentOptions CENTER = TMPro.TextAlignmentOptions.Center;

            var kind = TourUi.Size(_ui.Panel(card, offer.Kind switch
            {
                TourOfferKind.Safe => TourUi.DARK_GREEN,
                TourOfferKind.Bold => TourUi.DARK_ORANGE,
                _                  => TourUi.DARK_BLUE,
            }), height: 46f, flexWidth: 1);
            TourUi.Group<HorizontalLayoutGroup>(kind.rectTransform, 0, null, TextAnchor.MiddleCenter);
            _ui.Heading(kind.transform, Join(Get($"Songs.{offer.Kind}"),
                offer.Tips == 0 ? null : Get("Songs.Bonus", Signed(offer.Tips))), 26f, align: CENTER);

            if (hidden)
            {
                TourUi.Size(_ui.Heading(card, song.Artist, 38f, align: CENTER), 0, 0, 1, 1).textWrappingMode =
                    TMPro.TextWrappingModes.Normal;
                return;
            }

            var cover = TourUi.Size(TourUi.Child(card, "Album Cover").gameObject.AddComponent<RawImage>(), 200f, 200f);
            cover.color = Color.clear;
            cover.raycastTarget = false;
            cover.LoadAlbumCover(song.Entry, destroyCancellationToken);

            // Long titles go on over two lines before they shrink
            var title = TourUi.Size(_ui.Heading(card, song.Title, 32f, align: CENTER), 0, 74f, 1);
            title.textWrappingMode = TMPro.TextWrappingModes.Normal;
            TourUi.Size(_ui.Heading(card, song.Artist, 26f, MenuData.Colors.TrackSelectedSecondary, CENTER), 0, 32f, 1);

            var length = TimeSpan.FromSeconds(song.Entry.SongLengthSeconds);
            var facts = TourUi.Size(TourUi.Row(card, 16f, align: TextAnchor.MiddleCenter), height: 70f, flexWidth: 1);
            _ui.Rating(facts, song.Entry, 65f);
            _ui.Body(facts, string.Join("\n",
                Join(song.Year > 0 ? song.Year.ToString() : null, $"{(int) length.TotalMinutes}:{length.Seconds:00}"),
                Count("Phrases", song.StarPowerPhrases)), 24f, TourUi.MUTED).textWrappingMode = TMPro.TextWrappingModes.NoWrap;

            var best = GetBest(song);
            if (best is { } result)
            {
                var stars = TourUi.Row(card, 4f, align: TextAnchor.MiddleCenter);
                _ui.Stars(stars, result.Stars, 30f);
                TourUi.Size(_ui.Heading(stars, $"  {result.Percent:0}%", 26f), height: 32f);
            }
            else
            {
                TourUi.Size(_ui.Body(card, Get("Songs.NotPlayed", Run.Difficulty.ToLocalizedName()), 24f, TourUi.MUTED, CENTER),
                    0, 32f, 1);
            }
        }

        private void StartPreview(SongEntry song)
        {
            float volume = SettingsManager.Settings.PreviewVolume.Value;
            if (song == _previewSong || volume == 0)
            {
                return;
            }

            _previewSong = song;
            _ = _previewPlayer.StartPreview(song, volume, Run.Effects.Multiplier(TourEffectType.SongSpeed), _previewDelay,
                PREVIEW_FADE_DURATION, SettingsManager.Settings.CensorMatureContent.Value);
            // Only the first song on the page plays immediately; while scrolling, wait
            _previewDelay = PREVIEW_SCROLL_DELAY;
        }

        /// <summary>Fades out what is playing. The next preview then starts immediately.</summary>
        private void StopPreview()
        {
            _previewSong = null;
            _previewDelay = 0;
            _ = _previewPlayer.StopPreview();
        }

        /// <summary>
        /// The player's best result with a song on the difficulty of the run, in Tour or elsewhere; null if there is none.
        /// </summary>
        private (int Stars, float Percent)? GetBest(TourSong song)
        {
            byte[] checksum = song.Entry.Hash.HashBytes.ToArray();
            var results = ScoreContainer.GetAllScoresWithChecksumsByPlayerId(_playerId.Value)
                .Where(score => score.Instrument == Instrument.FiveFretGuitar && score.Difficulty == Run.Difficulty &&
                    score.SongChecksum.SequenceEqual(checksum))
                .Select(score => (Stars: Core.Game.StarAmountHelper.GetStarCount(score.Stars), Percent: score.GetPercent() * 100f))
                .Concat(Career.Runs.Append(Run).Where(run => run.Difficulty == Run.Difficulty)
                    .SelectMany(run => run.Gigs).Where(gig => gig.Path == song.Path)
                    .Select(gig => (Stars: Math.Min(gig.Stats.Stars, 5), gig.Stats.Percent)))
                .OrderByDescending(result => result.Stars).ThenByDescending(result => result.Percent).ToList();
            return results.Count == 0 ? null : results[0];
        }

        private void ShowFailed()
        {
            var song = Run.GetSong(Run.Playing);
            float health = Mathf.Min(Run.MaxHealth, Mathf.Max(Run.Health, Run.Rules.Health.RetryMinimum));
            string text = string.Join("\n\n", Join(song.Title, song.Artist), Get("Failed.Text", Mathf.CeilToInt(health)));

            OpenPage(GetHeader(Run), "Menu.Tour.Buttons.Select", ShowTours);
            AddRunBar();
            var list = AddList();
            var retry = AddRow(list, Get("Failed.Retry"), null, text, TourSession.RetrySong, Color.white, Get("Failed.Name"));
            _ui.Heading(retry, Count("Retries", Run.Retries), 26f, TourUi.GOLD);
            AddRow(list, Get("Failed.End"), null, Get("Run.GiveUpText"),
                () => Ask(Get("Run.GiveUp"), Get("Run.GiveUpText"), "Menu.Tour.Buttons.EndRun", GiveUp));
            AddHeldPerks();
            Select(0);
        }

        #endregion

        #region Shop

        private void ShowShop() => ShowShop(0);

        private void ShowShop(int selected)
        {
            OpenPage(Join(GetHeader(Run), Get("Shop.Name")), "Menu.Tour.Buttons.Select", ShowTours);
            AddRunBar();
            var list = AddList();
            var shop = Run.Rules.Shop;

            void AddItem(TourShopItem item, string title, string text, string details, string perk = null, Color? color = null)
            {
                int row = _items.Count;
                bool stock = Run.IsInStock(item);
                bool canBuy = Run.CanBuy(item, perk);
                var right = AddRow(list, title, text, details, () =>
                {
                    if (!canBuy)
                    {
                        ToastManager.ToastInformation(Get(stock ? "Shop.NoTips" : item == TourShopItem.Health
                            ? "Shop.FullHealthText" : "Shop.SoldOutText"));
                    }
                    else if (item == TourShopItem.Perk)
                    {
                        TakePerk(perk, replace => Buy(item, row, perk, replace), () => ShowShop(row));
                    }
                    else
                    {
                        Buy(item, row);
                    }
                }, canBuy ? color ?? Color.white : MenuData.Colors.DeactivatedText);
                _ui.Heading(right, stock ? Count("Tips", Run.GetPrice(item, perk))
                        : Get(item == TourShopItem.Health ? "Shop.FullHealth" : "Shop.SoldOut"),
                    28f, canBuy ? TourUi.GOLD : stock ? MenuData.Colors.NavigationOrange : MenuData.Colors.DeactivatedText);
            }

            int Left(TourShopItem item, int limit) => limit - (Run.Bought.TryGetValue(item, out int bought) ? bought : 0);

            AddItem(TourShopItem.Health, Get("Shop.Health", shop.Health), Get("Shop.HealthText"), Get("Shop.HealthDetails"));
            AddItem(TourShopItem.Retry, Get("Shop.Retry"), Get("Shop.Left", Left(TourShopItem.Retry, shop.RetryLimit)),
                Get("Shop.RetryDetails"));
            AddItem(TourShopItem.Reroll, Get("Shop.Reroll"), Get("Shop.Left", Left(TourShopItem.Reroll, shop.RerollLimit)),
                Get("Shop.RerollDetails"));
            foreach (string id in Run.PerkOffers)
            {
                var perk = Run.GetPerk(id);
                string kind = Join(Get("Shop.Perk"), perk.Group, Get(perk.Rare ? "Perks.Rare" : "Perks.Common"));
                AddItem(TourShopItem.Perk, perk.Name, perk.Text, string.Join("\n\n", kind, perk.Text,
                    Get("Shop.PerkLimit", Count("Perks", shop.PerkLimit))), id, GetColor(perk));
            }

            AddRow(list, Get("Shop.Leave"), Get("Shop.Next", Run.Tour.Stops[Run.Stop + 1].Name),
                DescribeStop(Run, Run.Stop + 1), () =>
                {
                    Run.LeaveShop();
                    TourSession.Save();
                    ShowRun();
                }, MenuData.Colors.HeaderPrimary, Run.Tour.Stops[Run.Stop + 1].Name);
            AddHeldPerks();
            Select(selected);
        }

        private void Buy(TourShopItem item, int row, string perk = null, string replace = null)
        {
            Run.Buy(item, perk, replace);
            TourSession.Save();
            ShowShop(row);
        }

        #endregion
    }
}
