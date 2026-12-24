using System;
using YARG.Achievements;
using YARG.Core.Logging;
using YARG.Scores;

namespace YARG.Gameplay
{
    public partial class GameManager
    {
        /// <summary>The score saved for this song; null if there is none.</summary>
        private GameRecord _gameRecord;

        private SongRecorder _songRecorder;

        // Nothing that goes wrong with achievements may end the song.

        private void StartRecording()
        {
            if (IsPractice)
            {
                return;
            }

            try
            {
                _songRecorder = new SongRecorder(this);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to follow the song for achievements");
            }
        }

        private void SaveAchievementPlays(bool failed)
        {
            try
            {
                if (failed)
                {
                    _songRecorder?.SaveFailed();
                }
                else
                {
                    _songRecorder?.SaveFinished(_gameRecord);
                    _songRecorder = null;
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to save the song for achievements");
            }
        }
    }
}
