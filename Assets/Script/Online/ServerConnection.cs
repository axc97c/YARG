using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RockHero.Sync;

namespace YARG.Online
{
    /// <summary>
    /// The connection of this copy of the game to the Rock Hero server. The only place that knows where the account and
    /// the installation are stored, so everything that talks to the server gets its address and key here.
    /// </summary>
    public static class ServerConnection
    {
        public const string DEFAULT_SERVER = "https://rockhero.testpad.org:47443";

        private static readonly object _lock = new();

        private static bool _isLoaded;
        private static Account _account;
        private static InstallInfo _install;
        private static string _gameVersion;
        private static string _deviceFolder;
        private static Device _device;

        /// <summary>
        /// After signing in or out, on the thread that did it.
        /// </summary>
        public static event Action Changed;

        /// <summary>The folders and files of this copy. Null until <see cref="Initialize"/>.</summary>
        public static CopyFolders Folders { get; private set; }

        /// <summary>What the server knows this computer by. Goes along with every request.</summary>
        public static Device Device
        {
            get
            {
                lock (_lock)
                {
                    return _device ??= Device.Load("Rock Hero " + (Install?.GameVersion ?? _gameVersion), _deviceFolder);
                }
            }
        }

        /// <summary>The folder this game runs from.</summary>
        public static string GameFolder { get; private set; }

        /// <summary>
        /// Server, name, access and key; null when this copy isn't connected. Don't change, show or log the key.
        /// </summary>
        public static Account Account
        {
            get
            {
                Load();
                return IsThisGame(_install) ? _account : null;
            }
        }

        /// <summary>
        /// Signed in, and the installation on record is this one. Another game with the same save folder, such as a build
        /// from the editor, isn't connected.
        /// </summary>
        public static bool IsConnected => Account != null;

        /// <summary>What is installed here; null when the installation on record is another one.</summary>
        public static InstallInfo Install
        {
            get
            {
                Load();
                return IsThisGame(_install) ? _install : null;
            }
        }

        /// <param name="dataFolder">
        /// The save folder of a copy that has its own, which then also has its own account; null for the normal one.
        /// </param>
        /// <param name="gameVersion">Only used when no installed version is on record.</param>
        /// <param name="deviceFolder">
        /// For tests. Normally null: the folder that all copies on this computer share, also one that has its own save folder.
        /// </param>
        /// <remarks>Reads nothing yet, so it doesn't cost time at startup.</remarks>
        public static void Initialize(string dataFolder, string gameFolder, string gameVersion, string deviceFolder = null)
        {
            lock (_lock)
            {
                Folders = CopyFolders.For(string.IsNullOrWhiteSpace(dataFolder) ? null : dataFolder);
                GameFolder = Normalize(gameFolder);
                (_gameVersion, _deviceFolder, _device) = (gameVersion, deviceFolder, null);
                _isLoaded = false;
            }
        }

        /// <summary>
        /// The folder that has the game in it. On a Mac that is the one with the app.
        /// </summary>
        /// <param name="dataPath">Application.dataPath: RockHero_Data, or Contents in RockHero.app.</param>
        public static string FindGameFolder(string dataPath)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(dataPath));
            return folder.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(folder) : folder;
        }

        /// <summary>
        /// The Save folder next to a game folder, or null when there is none. The installer has the same rule in
        /// FolderRules.cs.
        /// </summary>
        public static string FindSaveFolder(string gameFolder)
        {
            string parent = Path.GetDirectoryName(gameFolder);
            string folder = parent == null ? null : Path.Combine(parent, "Save");
            return Directory.Exists(folder) ? folder : null;
        }

        /// <summary>A client with the address and key of the account, for the caller to dispose of.</summary>
        public static ServerClient CreateClient()
        {
            var account = Account ?? throw new InvalidOperationException("This copy isn't connected.");
            return new ServerClient(account.Server, account.Key, Device);
        }

        /// <summary>
        /// The folder of another installed game with the same save folder, or null. There is only one installation on
        /// record, so signing in here would take that one's updates away.
        /// </summary>
        public static string OtherGame
        {
            get
            {
                Load();
                return !IsThisGame(_install) && Directory.Exists(_install?.GameFolder) ? _install.GameFolder : null;
            }
        }

        /// <summary>The Songs folder to connect with: the first one of the settings that exists, or null.</summary>
        public static string FindSongsFolder(IEnumerable<string> songFolders) =>
            songFolders.FirstOrDefault(folder => !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder));

        /// <summary>
        /// Goes on with the Songs folder of the settings when they no longer have the one on record, because the songs
        /// were moved. One that they still have stays, also when it is missing: its drive can be away.
        /// </summary>
        /// <returns>False if the settings have no folder that can be used.</returns>
        public static bool FollowSongsFolder(IReadOnlyCollection<string> songFolders)
        {
            var install = Install;
            if (songFolders.Any(folder => !string.IsNullOrWhiteSpace(folder) && IsSameFolder(folder, install.SongsFolder)))
            {
                return true;
            }

            string songsFolder = FindSongsFolder(songFolders);
            if (songsFolder == null)
            {
                return false;
            }

            install = SaveInstall(songsFolder);
            lock (_lock)
            {
                _install = install;
            }

            return true;
        }

        private static InstallInfo SaveInstall(string songsFolder)
        {
            songsFolder = Normalize(songsFolder);
            var install = new InstallInfo
            {
                GameFolder = GameFolder,
                GameVersion = Install?.GameVersion,
                GameRelease = Install?.GameRelease,
                SongsFolder = songsFolder,
                // The library refuses to sync such a folder anyway. This also saves getting its lists.
                GameUpdatesOnly = ProtectedFolders.IsProtected(songsFolder, out _),
            };
            new InstallStore(Folders.ProfileFolder).Save(install);
            return install;
        }

        /// <summary>The address of a server that a player may have typed without "https://".</summary>
        public static string AddressOf(string typed)
        {
            typed = typed.Trim();
            return typed.Contains("://") ? typed : "https://" + typed;
        }

        /// <summary>
        /// Signs in, and connects this copy if it wasn't yet. The password isn't kept.
        /// </summary>
        /// <param name="songsFolder">Only used when this copy has no <see cref="Install"/> yet.</param>
        /// <exception cref="SyncException">With a sentence for the player.</exception>
        /// <exception cref="ArgumentException">The address of the server can't be used.</exception>
        /// <exception cref="InvalidOperationException">There is an <see cref="OtherGame"/>.</exception>
        public static async Task SignIn(string server, string name, string password, string songsFolder,
            CancellationToken ct = default)
        {
            if (OtherGame != null)
            {
                throw new InvalidOperationException("Another game with these saves is installed.");
            }

            using var client = new ServerClient(AddressOf(server), null, Device);
            var account = await client.SignIn(name.Trim(), password, ct);

            var install = Install ?? SaveInstall(songsFolder);
            new AccountStore(Folders.ProfileFolder).Save(account);
            lock (_lock)
            {
                (_account, _install, _isLoaded) = (account, install, true);
            }

            Changed?.Invoke();
        }

        /// <summary>Forgets the account. What is installed stays.</summary>
        public static void SignOut()
        {
            new AccountStore(Folders.ProfileFolder).Delete();
            Reload();
        }

        /// <summary>Reads the files again, after something else changed them.</summary>
        public static void Reload()
        {
            lock (_lock)
            {
                _isLoaded = false;
            }

            Changed?.Invoke();
        }

        private static void Load()
        {
            lock (_lock)
            {
                if (_isLoaded || Folders == null)
                {
                    return;
                }

                _account = new AccountStore(Folders.ProfileFolder).Load();
                _install = new InstallStore(Folders.ProfileFolder).Load();
                _isLoaded = true;
            }
        }

        private static bool IsThisGame(InstallInfo install) => IsSameFolder(GameFolder, install?.GameFolder);

        /// <param name="stored">Of the installation on record, where it can be missing.</param>
        private static bool IsSameFolder(string folder, string stored) => !string.IsNullOrEmpty(stored) &&
            string.Equals(Normalize(folder), Normalize(stored), Platforms.Current == Platforms.Linux
                ? StringComparison.Ordinal
                : StringComparison.OrdinalIgnoreCase);

        private static string Normalize(string folder)
        {
            folder = Path.GetFullPath(folder);
            return folder == Path.GetPathRoot(folder)
                ? folder
                : folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
