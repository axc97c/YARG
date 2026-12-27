using System;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Online;
using YARG.Settings;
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
            // Unity writes a new number in this file with every build; most other files only when they change.
            // The editor runs from the project, where no game may be installed
            string dataFolder = Path.GetDirectoryName(Application.streamingAssetsPath);
            string file = Application.isEditor ? null
                : Path.GetRelativePath(ServerConnection.GameFolder, dataFolder).Replace('\\', '/') + "/boot.config";
            var updater = new Updater(ServerConnection.CreateClient, file, () => SettingsManager.Settings.SongFolders.ToArray());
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
            bool hasNewContent;
            using (var context = new LoadingContext())
            {
                context.SetLoadingText(UpdateText.Get("Title.Installing"));
                var installing = Updater.InstallContent();
                while (!installing.IsCompleted)
                {
                    context.SetSubText(UpdateText.GetProgress(Updater.Progress.GetStatus()).Amount);
                    await UniTask.NextFrame();
                }

                hasNewContent = await installing;
                if (hasNewContent)
                {
                    try
                    {
                        await SongContainer.RunRefresh(false, context);
                    }
                    catch (Exception e)
                    {
                        // The files are in place, and the player can scan again
                        YargLogger.LogException(e, "Couldn't read the library after an update");
                    }
                }
            }

            // Otherwise there is something that the player has to see first
            if (hasNewContent && Updater.Step != UpdateStep.Installing)
            {
                return;
            }

            if (!hasNewGame)
            {
                await Updater.Check();
            }
            // The installer runs in another folder, so the path in the arguments can't be used
            else if (Updater.StartInstaller(string.IsNullOrWhiteSpace(CommandLineArgs.PersistentDataPath)
                ? null : ServerConnection.Folders.SaveFolder, Environment.GetCommandLineArgs().Skip(1)))
            {
                Application.Quit();
            }
        }
    }
}
