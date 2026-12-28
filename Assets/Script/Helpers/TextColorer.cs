using Cysharp.Text;
using UnityEngine;
using YARG.Core;

namespace YARG.Helpers
{
    public static class TextColorer
    {
        public static string StyleString(string text, Color c, int fontWeight = 400)
        {
            string hexColor = ColorUtility.ToHtmlStringRGBA(c);
            return ZString.Format("<color=#{0}><font-weight={1}>{2}</font-weight></color>",
                hexColor, fontWeight, text);
        }

        /// <summary>
        /// <paramref name="text"/> with the icon of <paramref name="difficulty"/> behind it, if there is one. The text component
        /// needs the DifficultySprites asset.
        /// </summary>
        public static string AddDifficulty(string text, Difficulty? difficulty) =>
            difficulty == null ? text : ZString.Format("{0}  <sprite name=\"{1}\">", text, difficulty.Value.ToString());
    }
}
