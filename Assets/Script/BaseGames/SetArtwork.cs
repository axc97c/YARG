using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Career;

namespace YARG.BaseGames
{
    /// <summary>
    /// The pictures from the original games on the loading screen, menus, career page, pause menu and results, while one
    /// official game or set of our own (or all of Guitar Hero, Rock Band or Rock Hero) is the selected set, or a game's career is played.
    /// </summary>
    /// <remarks>
    /// They are in the set's folder in "Data/sets", next to its career.json: any number in the folders <c>loading</c> and
    /// <c>career</c>, and one each of <c>menu</c>, <c>pause</c> and <c>results</c>. Everything here is null without a
    /// picture, and the normal screen stays. Copyrighted images never enter this repository.
    /// </remarks>
    public static class SetArtwork
    {
        private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png" };
        private static readonly Random Random = new();

        /// <summary>Picks the game that a whole series looks like, the same one until the game is closed.</summary>
        private static readonly int SessionPick = Random.Next();

        private static string _lastLoading;

        /// <summary>
        /// The game whose look the menus have: the selected one, or one of the selected series. Null if there are no pictures.
        /// </summary>
        public static BaseGame MenuGame => PickGame(null);

        public static string GetMenuPicture() => GetPicture(MenuGame, "menu");

        public static string GetPausePicture() => GetPicture(SongGame, "pause");

        public static string GetResultsPicture() => GetPicture(SongGame, "results");

        /// <summary>
        /// A random picture for the loading screen, not the same one twice in a row. For a series it can be from any of its
        /// games, each as likely as the others however many pictures it has.
        /// </summary>
        public static string GetLoadingPicture()
        {
            // A tour has its own look
            if (GlobalVariables.State.CurrentTour != null)
                return null;

            var games = BaseGameLibrary.GetPictureGames(GlobalVariables.State.CurrentCareer)
                .Select(game => GetPictures(game, "loading"))
                .Where(pictures => pictures.Count > 0)
                .ToList();
            if (games.Count == 0)
                return null;

            var choice = games[Random.Next(games.Count)];
            if (choice.Count > 1)
                choice.Remove(_lastLoading);
            return _lastLoading = choice[Random.Next(choice.Count)];
        }

        /// <summary>
        /// The picture behind a tier of a set's career. They go by file name: the first picture is the first tier's. With fewer
        /// pictures than tiers, each covers a few tiers in a row.
        /// </summary>
        public static string GetCareerPicture(CareerPreset career, int tier)
        {
            var pictures = GetPictures(BaseGameLibrary.GetCareerSet(career), "career");
            if (pictures.Count == 0)
                return null;

            int tiers = career.Tiers.Count;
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

        private static List<string> GetPictures(BaseGame game, string name)
        {
            if (BaseGameLibrary.GetSetFolder(game?.Folder) is not { } set || !Directory.Exists(Path.Combine(set, name)))
                return new List<string>();

            return Directory.GetFiles(Path.Combine(set, name))
                .Where(file => Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
