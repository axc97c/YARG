using System.Collections.Generic;
using UnityEngine;
using YARG.Achievements;

namespace YARG.Menu.Achievements
{
    /// <summary>A dot for each step, filled in when it is done.</summary>
    public class AchievementPips : MonoBehaviour
    {
        /// <summary>The first dot, which the others are copied from. Its last child shows that it is done.</summary>
        [SerializeField]
        private Transform _pip;

        private readonly List<Transform> _pips = new();

        public void Show(AchievementStatus status)
        {
            if (_pips.Count == 0)
            {
                _pips.Add(_pip);
            }

            // The number of steps of a secret would be a hint too
            int count = status.IsHidden ? 0 : status.Achievement.Steps.Count;
            while (_pips.Count < count)
            {
                _pips.Add(Instantiate(_pip, transform));
            }

            for (int i = 0; i < _pips.Count; i++)
            {
                _pips[i].gameObject.SetActive(i < count);
                _pips[i].GetChild(_pips[i].childCount - 1).gameObject.SetActive(i < status.StepsDone);
            }
        }
    }
}
