using System;
using System.IO;
using System.Linq;
using UnityEngine;
using YARG.Online;

namespace YARG
{
    [DefaultExecutionOrder(-4999)]
    public static class CommandLineArgs
    {
        // Yes, the arguments should probably be prefixed with "--", however, this is based upon
        // Unity's existing command line arguments to make them consistent in style.

        /// <summary>
        /// Whether or not the game should be launched in offline mode. Offline mode disables
        /// online features such as fetching the OpenSource icons.
        /// </summary>
        private const string OFFLINE_ARG = "-offline";

        /// <summary>
        /// Defines whether we should save frame time data to replays
        /// </summary>
        private const string VERBOSE_REPLAYS = "-verbose-replays";

        /// <summary>
        /// Used to select the language the game will be launched in. The argument after should be
        /// the language code.
        /// </summary>
        private const string LANGUAGE_ARG = "-lang";

        /// <summary>
        /// Used to reference the download location of YARG and all of its setlists (by the launcher).
        /// The argument after should be the download location path.
        /// </summary>
        private const string DOWNLOAD_LOCATION_ARG = "-download-location";

        private const string PERSISTENT_DATA_PATH_ARG = "-persistent-data-path";

        /// <summary>
        /// Lets local commands drive the game, for automated testing. The argument after should be the port to listen
        /// on. See docs/remote-control.md.
        /// </summary>
        private const string REMOTE_CONTROL_ARG = "-remote-control";

        public static bool Offline { get; private set; }

        public static bool VerboseReplays { get; private set; }

        public static string Language           { get; private set; }
        public static string DownloadLocation   { get; private set; }

        /// <summary>
        /// The save folder of a copy that has its own: the one of the argument, or else the one that the installer made
        /// next to the game. Null for a copy that uses Unity's data folder.
        /// </summary>
        public static string PersistentDataPath { get; private set; }

        /// <summary>
        /// The port the remote control server listens on, or null when remote control is off.
        /// </summary>
        public static int? RemoteControlPort { get; private set; }


        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void InitCommandLineArgs()
        {
            var args = Environment.GetCommandLineArgs();

            // Remember, the first argument is always the application itself
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case OFFLINE_ARG:
                        Offline = true;
                        break;
                    case VERBOSE_REPLAYS:
                        VerboseReplays = true;
                        break;
                    case LANGUAGE_ARG:
                        i++;
                        if (i < args.Length)
                        {
                            Language = args[i];
                        }

                        break;
                    case DOWNLOAD_LOCATION_ARG:
                        i++;
                        if (i < args.Length)
                        {
                            DownloadLocation = args[i];
                        }

                        break;
                    case PERSISTENT_DATA_PATH_ARG:
                        i++;
                        if (i < args.Length)
                        {
                            PersistentDataPath = args[i];
                        }

                        break;
                    case REMOTE_CONTROL_ARG:
                        i++;
                        if (i < args.Length && int.TryParse(args[i], out int port))
                        {
                            RemoteControlPort = port;
                        }

                        break;
                }
            }

#if !UNITY_EDITOR
            if (string.IsNullOrWhiteSpace(PersistentDataPath))
            {
                PersistentDataPath = ServerConnection.FindSaveFolder(
                    Path.GetDirectoryName(Path.GetFullPath(Application.dataPath)));
            }
#endif
        }
    }
}