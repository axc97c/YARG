using System;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Online;
using YARG.Song;

namespace YARG.Menu.Updates
{
    /// <summary>Connects the <see cref="Updater"/> to this game: when it may work, and what has to be read again after it.</summary>
    public static class GameUpdater
    {
        private static Updater _updater;

        public static Updater Updater => _updater ??= Create();

        private static Updater Create()
        {
            // The same in every build, and new in each
            string code = Path.Combine(Application.dataPath, "Managed", "Assembly-CSharp.dll");
            var updater = new Updater(ServerConnection.CreateClient, File.GetLastWriteTimeUtc(code));
            ServerConnection.Changed += updater.Reset;
            return updater;
        }

        /// <summary>Call this when the main menu appears.</summary>
        public static void OnMainMenu()
        {
            if (!GlobalVariables.OfflineMode)
            {
                _ = Updater.CheckQuietly(DateTime.UtcNow);
            }
        }

        /// <summary>Call this before a scene is loaded. Only the menus leave time for downloads.</summary>
        public static void OnSceneChange(SceneIndex scene)
        {
            if (scene == SceneIndex.Menu)
            {
                _ = Updater.ContinueAfterSong();
            }
            else
            {
                Updater.PauseForSong();
            }
        }

        /// <summary>
        /// Puts everything that was downloaded in place, reads the library again, and lets the installer do the game if it
        /// has a new version. Only for the Updates page: no music or venue may be playing, because their files are open.
        /// </summary>
        public static async UniTask Install()
        {
            bool hasNewGame = Updater.Update.HasGameUpdate;
            using (var context = new LoadingContext())
            {
                context.SetLoadingText(UpdateText.Get("Title.Installing"));
                var installing = Updater.InstallContent();
                while (!installing.IsCompleted)
                {
                    context.SetSubText(UpdateText.GetProgress(Updater.Progress.GetStatus()).Amount);
                    await UniTask.NextFrame();
                }

                if (await installing)
                {
                    await SongContainer.RunRefresh(false, context);
                }
            }

            if (Updater.Step == UpdateStep.Failed)
            {
                return;
            }

            if (!hasNewGame)
            {
                await Updater.Check();
            }
            else if (Updater.StartInstaller(CommandLineArgs.PersistentDataPath, Environment.GetCommandLineArgs().Skip(1)))
            {
                Application.Quit();
            }
        }
    }
}
