using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Editor.Build
{
    /// <summary>
    /// Copies the libVLC runtime that VLCUnityPlugin.dll depends on into Windows builds.
    /// It is copied afterwards rather than imported as an asset because libVLC only finds its
    /// modules in a "plugins" folder next to libvlccore.dll, and Unity flattens native plugins.
    /// </summary>
    public class CopyVlcRuntime : IPostprocessBuildWithReport
    {
        // Not committed; see vlc/BUILDING.md for how to fetch it.
        private const string RUNTIME_FOLDER = "vlc/sdk/win64-runtime";

        public int callbackOrder { get; }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows64)
            {
                return;
            }

            if (!Directory.Exists(RUNTIME_FOLDER))
            {
                Debug.LogWarning($"No libVLC runtime at {RUNTIME_FOLDER}, videos will use the Unity player.");
                return;
            }

            string destination = Path.ChangeExtension(report.summary.outputPath, null) + "_Data/Plugins/x86_64";
            foreach (string file in Directory.GetFiles(RUNTIME_FOLDER))
            {
                FileUtil.ReplaceFile(file, Path.Combine(destination, Path.GetFileName(file)));
            }

            FileUtil.ReplaceDirectory(RUNTIME_FOLDER + "/plugins", destination + "/plugins");
        }
    }
}
