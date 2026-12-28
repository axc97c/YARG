using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Career;
using YARG.Helpers;

namespace YARG.BaseGames
{
    /// <summary>
    /// The pictures from the original games on the loading screen, menus, career page, pause menu and results, while one
    /// official game or set of our own (or all of Guitar Hero, Rock Band or Rock Hero) is the selected set, or a game's career is played.
    /// </summary>
    /// <remarks>
    /// They are in the set's folder in "Data/sets", next to its career.json: any number in the folders <c>loading</c> and
    /// <c>career</c>, and one each of <c>menu</c>, <c>pause</c> and <c>results</c>. Where there is no such picture, the
    /// standard one shows, which is our own and part of the game. Copyrighted images never enter this repository.
    /// </remarks>
    public static class SetArtwork
    {
        private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png" };
        private static readonly Random Random = new();

        /// <summary>
        /// Picks the game that a whole series looks like, and the look of the standard pictures: the same until the game is closed.
        /// </summary>
        private static readonly int SessionPick = Random.Next();

        private static string _lastLoading;

        /// <summary>
        /// The game whose look the menus have: the selected one, or one of the selected series. Null if there are no pictures.
        /// </summary>
        public static BaseGame MenuGame => PickGame(null);

        public static string GetMenuPicture() => GetPicture(MenuGame, "menu") ?? GetStandardPicture("menu");

        /// <summary>The picture behind the menus of a career: that of its own set, whichever is selected.</summary>
        public static string GetMenuPicture(CareerPreset career) =>
            GetPicture(BaseGameLibrary.GetCareerSet(career), "menu") ?? GetStandardPicture("menu");

        public static string GetPausePicture() => GetPicture(SongGame, "pause") ?? GetStandardPicture("pause");

        public static string GetResultsPicture() => GetPicture(SongGame, "results") ?? GetStandardPicture("results");

        /// <summary>
        /// The standard picture for a kind of screen, null if there is none. Pictures with the same place in their folders
        /// belong together, so that all screens have the same look.
        /// </summary>
        public static string GetStandardPicture(string name)
        {
            var pictures = GetStandardPictures(name);
            return pictures.Count > 0 ? pictures[SessionPick % pictures.Count] : null;
        }

        /// <summary>
        /// A random picture for the loading screen, not the same one twice in a row. For a series it can be from any of its
        /// games, each as likely as the others however many pictures it has.
        /// </summary>
        public static string GetLoadingPicture()
        {
            // A tour has songs of all sets, so it looks like none of them
            var games = GlobalVariables.State.CurrentTour != null
                ? new List<List<string>>()
                : BaseGameLibrary.GetPictureGames(GlobalVariables.State.CurrentCareer)
                    .Select(game => GetPictures(game, "loading"))
                    .Where(pictures => pictures.Count > 0)
                    .ToList();

            var choice = games.Count > 0 ? games[Random.Next(games.Count)] : GetStandardPictures("loading");
            if (choice.Count == 0)
                return null;

            if (choice.Count > 1)
                choice.Remove(_lastLoading);
            return _lastLoading = choice[Random.Next(choice.Count)];
        }

        /// <summary>
        /// The picture behind a tier of a set's career. They go by file name: the first picture is the first tier's. With fewer
        /// pictures than tiers, each covers a few tiers in a row. A career without any has the standard ones, spread from its
        /// first tier to its last, unless it is one of the player's own with a background.
        /// </summary>
        public static string GetCareerPicture(CareerPreset career, int tier)
        {
            var set = BaseGameLibrary.GetCareerSet(career);
            var pictures = GetPictures(set, "career");
            int tiers = career.Tiers.Count;
            if (pictures.Count == 0)
            {
                var standard = GetStandardPictures("career");
                return standard.Count > 0 && (set != null || career.BackgroundImageName == null)
                    ? standard[tier * (standard.Count - 1) / Math.Max(1, tiers - 1)]
                    : null;
            }

            return pictures[pictures.Count < tiers ? tier * pictures.Count / tiers : tier];
        }

        private static BaseGame SongGame =>
            GlobalVariables.State.CurrentTour == null ? PickGame(GlobalVariables.State.CurrentCareer) : null;

        private static BaseGame PickGame(CareerContext career)
        {
            var games = BaseGameLibrary.GetPictureGames(career).Where(game => GetPicture(game, "menu") != null).ToList();
            return games.Count > 0 ? games[SessionPick % games.Count] : null;
        }

        private static string GetPicture(BaseGame game, string name) =>
            BaseGameLibrary.GetSetFolder(game?.Folder) is { } folder
                ? Extensions.Select(extension => Path.Combine(folder, name + extension)).FirstOrDefault(File.Exists)
                : null;

        private static List<string> GetPictures(BaseGame game, string name) =>
            BaseGameLibrary.GetSetFolder(game?.Folder) is { } set ? GetFiles(Path.Combine(set, name)) : new List<string>();

        private static List<string> GetStandardPictures(string name) =>
            GetFiles(Path.Combine(PathHelper.StreamingAssetsPath, "artwork", name));

        private static List<string> GetFiles(string folder)
        {
            if (!Directory.Exists(folder))
                return new List<string>();

            return Directory.GetFiles(folder)
                .Where(file => Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
