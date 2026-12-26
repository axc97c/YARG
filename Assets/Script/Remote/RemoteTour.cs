using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Gameplay;
using YARG.Tour;

namespace YARG.Remote
{
    /// <summary>
    /// Plays a tour without its menus, for the remote control. Can also put a run in a state that would take long to reach.
    /// </summary>
    public static class RemoteTour
    {
        private static readonly Dictionary<string, Action<JObject>> Steps = new()
        {
            { "start",      Start },
            { "takePerk",   args => TourSession.Run.TakePerk((string) args["perk"], (string) args["replace"]) },
            { "skipPerk",   _ => TourSession.Run.SkipPerk() },
            { "swapPerks",  _ => TourSession.Run.SwapPerks() },
            { "enterStop",  args => TourSession.Run.EnterStop((int?) args["set"] ?? 0) },
            { "reroll",     _ => TourSession.Run.Reroll() },
            { "buy",        Buy },
            { "leaveShop",  _ => TourSession.Run.LeaveShop() },
            { "giveUp",     _ => TourSession.Run.GiveUp() },
        };

        /// <summary>
        /// Does the step in <c>action</c>, with the other arguments that it needs, and returns the run after it.
        /// </summary>
        public static object DoStep(JObject args)
        {
            RemoteSession.RefuseWhileLoading();
            string action = (string) args["action"];
            bool playing = GlobalVariables.Instance.CurrentScene == SceneIndex.Gameplay;
            if (playing && !(action is "retry" or "giveUp" && TourSession.Run?.Phase == TourPhase.Failed))
            {
                throw new RemoteRequestException(
                    "During a song only a failed one can be retried or given up. Leave it first with POST /back.");
            }

            if (TourSession.Player == null)
            {
                throw new RemoteRequestException("A tour needs a player who isn't a bot. Use POST /players first.");
            }

            if (action == "open")
            {
                RemoteSession.RefuseWithoutSongs();
                TourSession.Open();
                return new
                {
                    tours = TourSession.Config.Tours.Select(tour => new
                    {
                        id = tour.Id,
                        songs = TourSession.Config.Songs[tour.Id].Count,
                    }).ToArray(),
                    errors = TourSession.Config.Errors,
                    tour = GetState(),
                };
            }

            if (TourSession.Career == null || (action != "start" && TourSession.Run == null))
            {
                throw new RemoteRequestException("There is no run. Use the actions \"open\" and then \"start\" first.");
            }

            try
            {
                switch (action)
                {
                    case "play":
                        RemoteSession.LeaveMenus();
                        TourSession.PlaySong((int?) args["offer"] ?? 0);
                        break;
                    case "retry":
                        RemoteSession.LeaveMenus();
                        TourSession.RetrySong();
                        break;
                    default:
                        if (action == null || !Steps.TryGetValue(action, out var step))
                        {
                            throw new RemoteRequestException(
                                $"The action must be one of: open, {string.Join(", ", Steps.Keys)}, play, retry.");
                        }

                        step(args);
                        TourSession.Save();
                        break;
                }
            }
            catch (InvalidOperationException e)
            {
                // The run refuses steps that aren't possible now
                throw new RemoteRequestException(e.Message);
            }

            return new { tour = GetState() };
        }

        private static void Start(JObject args)
        {
            var config = TourSession.Config;
            var tour = Find(config.Tours, tour => tour.Id, args["tour"]);
            if (TourSession.Run is { } old && old.Phase != TourPhase.Ended)
            {
                old.GiveUp();
                TourSession.Save();
            }

            TourSession.StartRun(tour, RemoteSession.ParseOption(args["difficulty"], Difficulty.Expert,
                EnumExtensions<Difficulty>.Values));

            var run = TourSession.Run;
            run.Stop = (int?) args["stop"] ?? run.Stop;
            if (run.Stop < 0 || run.Stop >= run.Plans.Count)
            {
                throw new RemoteRequestException($"The stop must be from 0 to {run.Plans.Count - 1}.");
            }

            if (args["objective"] != null)
            {
                var objective = Find(config.Objectives, objective => objective.Id, args["objective"]);
                run.Plan.Objective = objective.Id;
                run.Objectives = run.Objectives.Union(new[] { objective }).ToList();
            }

            if (args["twist"] != null)
            {
                var twist = Find(config.Twists, twist => twist.Id, args["twist"]);
                run.Plan.Twist = twist.Id;
                run.Twists = run.Twists.Union(new[] { twist }).ToList();
            }

            if (args["perks"] is JArray perks)
            {
                run.HeldPerks = perks.Select(perk => Find(config.Perks, known => known.Id, perk).Id).ToList();
                run.PerkOffers.Clear();
                run.Phase = TourPhase.Stop;
            }

            run.Plan.Venue = (string) args["venue"] ?? run.Plan.Venue;
            run.Health = (float?) args["health"] ?? run.Health;
            run.Retries = (int?) args["retries"] ?? run.Retries;
            run.Rerolls = (int?) args["rerolls"] ?? run.Rerolls;
            run.Tips = (int?) args["tips"] ?? run.Tips;
        }

        private static void Buy(JObject args)
        {
            var item = RemoteSession.ParseOption(args["item"], TourShopItem.Health, EnumExtensions<TourShopItem>.Values);
            string perk = item == TourShopItem.Perk ? (string) args["perk"] : null;
            if (item == TourShopItem.Perk && !TourSession.Run.PerkOffers.Contains(perk))
            {
                throw new RemoteRequestException(
                    $"\"perk\" must be one of: {string.Join(", ", TourSession.Run.PerkOffers)}");
            }

            TourSession.Run.Buy(item, perk, (string) args["replace"]);
        }

        private static T Find<T>(IReadOnlyList<T> all, Func<T, string> getId, JToken id) where T : class =>
            all.FirstOrDefault(item => getId(item) == (string) id) ??
            throw new RemoteRequestException($"\"{id}\" is not one of: {string.Join(", ", all.Select(getId))}");

        /// <summary>The run, or null if there is none.</summary>
        public static object GetState()
        {
            if (TourSession.Run is not { } run)
            {
                return null;
            }

            var manager = UnityEngine.Object.FindFirstObjectByType<GameManager>();
            var performance = manager != null ? manager.TourPerformance : null;
            return new
            {
                id = run.Tour.Id,
                difficulty = run.Difficulty.ToString(),
                phase = run.Phase.ToString(),
                stop = run.Stop,
                gig = run.Gig,
                health = run.Health,
                maxHealth = run.MaxHealth,
                lowestHealth = run.LowestHealth,
                revived = run.Revived,
                retries = run.Retries,
                rerolls = run.RerollsLeft,
                tips = run.Tips,
                tipsEarned = run.TipsEarned,
                medal = run.Medal,
                perks = run.HeldPerks,
                offers = run.Offers.Select(offer => new
                {
                    kind = offer.Kind.ToString(),
                    path = offer.Path,
                    tips = offer.Tips,
                }).ToArray(),
                sets = run.CurrentStop.Sets.Select(set => set.Name).ToArray(),
                set = run.Plan.Set,
                perkOffers = run.PerkOffers,
                shop = run.Phase != TourPhase.Shop ? null : new
                {
                    items = EnumExtensions<TourShopItem>.Values.Where(item => item != TourShopItem.Perk).Select(item => new
                    {
                        item = item.ToString(),
                        price = run.GetPrice(item),
                        canBuy = run.CanBuy(item),
                    }).ToArray(),
                    perks = run.PerkOffers.Select(perk => new
                    {
                        perk,
                        price = run.GetPrice(TourShopItem.Perk, perk),
                        canBuy = run.CanBuy(TourShopItem.Perk, perk),
                    }).ToArray(),
                },
                plans = run.Plans.Select(plan => new
                {
                    venue = plan.Venue,
                    objective = plan.Objective,
                    twist = plan.Twist,
                }).ToArray(),
                lastGig = run.Gigs.Count == 0 ? null : JObject.FromObject(run.Gigs[^1],
                    JsonSerializer.Create(TourConfig.SaveSettings)),
                song = performance == null ? null : new
                {
                    health = performance.Health,
                    lowestHealth = performance.LowestHealth,
                    revived = performance.Revived,
                    objective = performance.Objective.Objective.Id,
                    done = performance.Objective.Done,
                    total = performance.Objective.Total,
                    result = performance.Objective.Result,
                    share = performance.Objective.Share,
                    parts = performance.Objective.Parts.Select(part => new { start = part.Start, end = part.End }).ToArray(),
                },
            };
        }
    }
}
