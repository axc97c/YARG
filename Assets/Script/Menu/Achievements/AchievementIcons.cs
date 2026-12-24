using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Achievements;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Helpers.Extensions;

namespace YARG.Menu.Achievements
{
    /// <summary>The pictures of achievements, read from the "icons" folder when first shown and then kept.</summary>
    public static class AchievementIcons
    {
        private static readonly Dictionary<string, AsyncLazy<Texture2D>> Cache = new();

        /// <summary>Gives null when there is no such picture. The texture is upside down.</summary>
        public static AsyncLazy<Texture2D> Load(string fileName)
        {
            string key = $"{AchievementContainer.Folder}|{fileName}";
            if (!Cache.TryGetValue(key, out var icon))
            {
                Cache[key] = icon = UniTask.Lazy(async () =>
                {
                    var texture = await Read(AchievementContainer.Folder, fileName);
                    if (texture == null)
                    {
                        // Look again next time, as it may be added while the game is running
                        Cache.Remove(key);
                    }

                    return texture;
                });
            }

            return icon;
        }

        private static async UniTask<Texture2D> Read(string folder, string fileName)
        {
            if (folder == null || string.IsNullOrEmpty(fileName))
            {
                return null;
            }

            try
            {
                // Decoding goes through the native image library, so keep it off the main thread.
                using var image = await UniTask.RunOnThreadPool(() =>
                {
                    string path = Path.Combine(folder, "icons", fileName);
                    return File.Exists(path) ? YARGImage.Load(path) : null;
                });
                var texture = image?.LoadTexture(true);
                if (texture != null)
                {
                    texture.wrapMode = TextureWrapMode.Clamp;
                }

                return texture;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Failed to load achievement icon {fileName}");
                return null;
            }
        }
    }
}
