using System;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Tour;
using static YARG.Menu.Tour.TourText;

namespace YARG.Menu.Tour
{
    /// <summary>The pages outside a run.</summary>
    public partial class TourMenu
    {
        /// <summary>The row of the tour list to come back to.</summary>
        private int _toursRow;
        /// <summary>A tour that was chosen while another run was going. Its page comes after the end of that run.</summary>
        private TourDefinition _nextTour;

        private static TourCareer Career => TourSession.Career;

        private static bool IsRunGoing => TourSession.Run != null && TourSession.Run.Phase != TourPhase.Ended;

        private void AddCareerBar()
        {
            // Without rules.json there are no ranks
            if (Career.Config.Rules == null)
            {
                return;
            }

            var bar = AddStatBar();
            AddStat(bar, Get("Career.Rank"), Career.Rank.ToString(), TourUi.GOLD);
            AddStat(bar, Get("Career.Fans"), Career.Fans.ToString("N0"));
            if (Career.NextRankFans is { } next)
            {
                int start = Career.Rank == 0 ? 0 : Career.Config.Rules.Ranks[Career.Rank - 1];
                AddStat(bar, Get("Career.NextRank", Career.Rank + 1), Get("Career.FansLeft", (next - Career.Fans).ToString("N0")),
                    (float) (Career.Fans - start) / (next - start), MenuData.Colors.PrimaryText);
            }
            else
            {
                AddStat(bar, Get("Career.NextRank", Career.Rank), Get("Career.HighestRank"), 1f, MenuData.Colors.PrimaryText);
            }

            AddStat(bar, Get("Career.Points"), Career.PointsLeft.ToString());
        }

        private void ShowTours()
        {
            var config = Career.Config;
            OpenPage(Get("Name"), "Menu.Tour.Buttons.Select", () => MenuManager.Instance.PopMenu());
            AddCareerBar();
            var list = AddList();

            void AddLink(string title, string subtitle, string details, Action open)
            {
                int row = _items.Count;
                AddRow(list, title, subtitle, details, () =>
                {
                    _toursRow = row;
                    open();
                }, MenuData.Colors.HeaderPrimary);
            }

            if (IsRunGoing)
            {
                var run = TourSession.Run;
                AddLink(Get("Tours.Continue", run.Tour.Name), Join(run.Difficulty.ToLocalizedName(), GetPlace(run)),
                    Get("Tours.ContinueText"), ShowRun);
            }

            string group = null;
            foreach (var tour in config.Tours)
            {
                if (tour.Group != group)
                {
                    group = tour.Group;
                    _ui.Section(list, group ?? Get("Name"));
                }

                int row = _items.Count;
                bool open = Career.IsOpen(tour);
                var right = AddRow(list, tour.Name, GetSize(tour), DescribeTour(tour, Career, null), () =>
                {
                    _toursRow = row;
                    if (open)
                    {
                        ShowDifficulties(tour);
                    }
                }, open ? null : MenuData.Colors.DeactivatedText);
                if (open)
                {
                    AddResult(right, tour, null);
                }
                else
                {
                    _ui.Heading(right, tour.Rank > Career.Rank ? Get("Tours.LockedRank", tour.Rank) : Get("Tours.Locked"), 26f,
                        MenuData.Colors.HeaderSecondary);
                }
            }

            // Apart from the tours, because these don't start one
            if (config.Rules != null || config.Goals.Count > 0)
            {
                _ui.Section(list, Get("Tours.Progress"));
            }

            if (config.Rules != null)
            {
                AddLink(Get("Upgrades.Name"), Count("Points", Career.PointsLeft), Get("Upgrades.Text"), () => ShowUpgrades(0));
            }

            if (config.Goals.Count > 0)
            {
                AddLink(Get("Goals.Name"),
                    Get("Progress", config.Goals.Sum(Career.GetReachedSteps), Count("Goals", config.Goals.Sum(goal => goal.Steps.Count))),
                    Get("Goals.Text"), ShowGoals);
            }

            if (config.Errors.Count > 0)
            {
                _ui.Section(list, Count("Mistakes", config.Errors.Count));
            }

            foreach (var error in config.Errors)
            {
                AddRow(list, error.File, error.Message, Get("Tours.Mistake", error.Message), () => { },
                    MenuData.Colors.NavigationOrange);
            }

            Select(_toursRow);
        }

        /// <summary>The medal or the best result so far.</summary>
        private void AddResult(Transform parent, TourDefinition tour, Difficulty? difficulty)
        {
            string result = GetResult(tour, Career, difficulty);
            string medal = Career.GetMedal(tour.Id, difficulty);
            _ui.Heading(parent, result ?? Get("Tours.New"), 26f);
            if (medal != null)
            {
                _ui.Medal(parent, Career.Config.Rules.Medals.FindIndex(other => other.Id == medal), 44f);
            }
        }

        private void ShowDifficulties(TourDefinition tour)
        {
            _nextTour = null;
            OpenPage(tour.Name, "Menu.Tour.Buttons.Start", ShowTours);
            AddCareerBar();
            var list = AddList();
            foreach (var difficulty in Difficulties)
            {
                var right = AddRow(list, difficulty.ToLocalizedName(), null, DescribeTour(tour, Career, difficulty),
                    () => StartRun(tour, difficulty), detailsTitle: Join(tour.Name, difficulty.ToLocalizedName()));
                AddResult(right, tour, difficulty);
            }

            int current = Array.IndexOf(Difficulties, TourSession.Player?.Profile.CurrentDifficulty ?? Difficulty.Hard);
            Select(current == -1 ? Difficulties.Length - 1 : current);
        }

        private void StartRun(TourDefinition tour, Difficulty difficulty)
        {
            if (TourSession.Player == null)
            {
                ToastManager.ToastInformation(Get("Tours.NoPlayer"));
                return;
            }

            if (IsRunGoing)
            {
                Ask(Get("Tours.OtherRun"), Get("Tours.OtherRunText", TourSession.Run.Tour.Name), "Menu.Tour.Buttons.EndRun", () =>
                {
                    _nextTour = tour;
                    GiveUp();
                });
                return;
            }

            if (tour.Songs.Count < tour.GigCount)
            {
                ToastManager.ToastInformation(Get("Tours.TooFewSongs"));
                return;
            }

            TourSession.StartRun(tour, difficulty);
            _toursRow = 0; // Continue
            ShowRun();
        }

        private void ShowUpgrades(int selected)
        {
            OpenPage(Get("Upgrades.Name"), "Menu.Tour.Buttons.AddLevel", ShowTours,
                new NavigationScheme.Entry(MenuAction.Blue, "Menu.Tour.Buttons.RemoveLevel",
                    () => ChangeLevel(_items.SelectedIndex.Value, -1)));
            AddCareerBar();
            var list = AddList();
            foreach (var upgrade in Career.Config.Rules.Upgrades)
            {
                int level = Career.GetLevel(upgrade);
                int row = _items.Count;
                var right = AddRow(list, upgrade.Name, upgrade.Text,
                    string.Join("\n\n", upgrade.Text, Get("Upgrades.Level", level, upgrade.Levels),
                        Get(IsRunGoing ? "Upgrades.RunGoing" : "Upgrades.Help")),
                    () => ChangeLevel(row, 1));
                _ui.Dots(right, level, upgrade.Levels, 22f);
            }

            Select(selected);
        }

        private void ChangeLevel(int index, int change)
        {
            var upgrade = Career.Config.Rules.Upgrades[index];
            if (IsRunGoing)
            {
                ToastManager.ToastInformation(Get("Upgrades.RunGoing"));
            }
            else if (Career.ChangeLevel(upgrade, change))
            {
                // Without a player there are no points, so nothing changes then
                TourSession.SaveProfile();
                ShowUpgrades(index);
            }
            else if (change > 0 && Career.GetLevel(upgrade) < upgrade.Levels)
            {
                ToastManager.ToastInformation(Get("Upgrades.NoPoints"));
            }
        }

        private void ShowGoals()
        {
            OpenPage(Get("Goals.Name"), null, ShowTours);
            AddCareerBar();
            var list = AddList();
            foreach (var group in Career.Config.Goals.GroupBy(goal => goal.Group))
            {
                _ui.Section(list, group.Key);
                foreach (var goal in group)
                {
                    int reached = Career.GetReachedSteps(goal);
                    bool done = reached >= goal.Steps.Count;
                    var step = goal.Steps[Math.Min(reached, goal.Steps.Count - 1)];
                    string progress = Get("Progress", Math.Min(Math.Floor(Career.GetProgress(goal)), step.Target).ToString("N0"),
                        step.Target.ToString("N0"));

                    var right = AddRow(list, GetGoal(goal, step.Target), done ? null : Join(progress, Count("Fans", step.Fans)),
                        DescribeGoal(goal, Career), () => { }, done ? MenuData.Colors.NavigationGreen : null, group.Key);
                    if (done)
                    {
                        _ui.Heading(right, Get("Goals.Done"), 26f, MenuData.Colors.HeaderSecondary);
                    }

                    _ui.Dots(right, reached, goal.Steps.Count, 18f);
                }
            }

            Select(0);
        }

        /// <summary>The result of a run. Leaving the page closes the run.</summary>
        private void ShowEnd()
        {
            var run = TourSession.Run;
            var rewards = TourSession.Rewards;
            var medal = run.Rules.Medals.FirstOrDefault(other => other.Id == run.Medal);
            string title = Get(run.Finished ? "End.Finished" : "End.Over");
            string text = string.Join("\n",
                Get("End.Songs", run.GigsDone, Count("Songs", run.Tour.GigCount)),
                Get("End.Tips", Count("Tips", run.TipsEarned)),
                medal != null ? Get("End.Medal", medal.Name) : Get(run.Finished ? "End.NoMedal" : "End.NotFinished"), "",
                Get("End.Fans", Count("Fans", rewards.FansAfter - rewards.FansBefore)));

            OpenPage(GetHeader(run), "Menu.Common.Continue", CloseRun);
            AddCareerBar();
            var list = AddList();
            if (medal != null)
            {
                _ui.Medal(_detailsPanel, run.Rules.Medals.IndexOf(medal), 150f).transform.SetAsFirstSibling();
            }

            void AddFans(string name, string subtitle, int fans)
            {
                var right = AddRow(list, name, subtitle, text, CloseRun, detailsTitle: title);
                _ui.Heading(right, Signed(fans), 34f, TourUi.GOLD);
            }

            _ui.Section(list, Get("Career.Fans"));
            AddFans(Get("End.FansTips"), null, run.Fans.Tips);
            if (run.Fans.Finish > 0)
            {
                AddFans(Get("End.FansFinish"), null, run.Fans.Finish);
            }

            if (run.Fans.Medals > 0)
            {
                AddFans(Get("End.FansMedals"), null, run.Fans.Medals);
            }

            foreach (var goal in rewards.Goals)
            {
                AddFans(GetGoal(goal.Goal, goal.Step.Target), Get("End.Goal"), goal.Step.Fans);
            }

            if (rewards.RankAfter > rewards.RankBefore || rewards.OpenedTours.Count > 0)
            {
                _ui.Section(list, Get("End.New"));
            }

            if (rewards.RankAfter > rewards.RankBefore)
            {
                AddRow(list, Get("End.Rank", rewards.RankAfter),
                    Get("End.RankPoints", Count("Points", rewards.RankAfter - rewards.RankBefore)),
                    text, CloseRun, TourUi.GOLD, title);
            }

            foreach (var tour in rewards.OpenedTours)
            {
                AddRow(list, tour.Name, Get("End.Opened"), text, CloseRun, TourUi.GOLD, title);
            }

            Select(0);
        }

        private void CloseRun()
        {
            TourSession.CloseRun();
            _toursRow = 0;
            if (_nextTour != null)
            {
                ShowDifficulties(_nextTour);
            }
            else
            {
                ShowTours();
            }
        }
    }
}
