using UnityEngine;

namespace HeliosHarmaElaseos.Model
{
    /// <summary>
    /// Holds runtime launch data passed across scene transitions without coupling scenes directly.
    /// </summary>
    public static class GameLaunchContext
    {
        /// <summary>
        /// Gets the difficulty settings selected before transitioning to MainScene, or null if none was set.
        /// </summary>
        public static GameDifficultySettings SelectedDifficulty { get; private set; }

        /// <summary>
        /// Sets the difficulty settings to be used by MainScene.
        /// </summary>
        public static void SetDifficulty(GameDifficultySettings difficulty)
        {
            SelectedDifficulty = difficulty;
        }

        /// <summary>
        /// Clears any previously selected difficulty settings.
        /// </summary>
        public static void Clear()
        {
            SelectedDifficulty = null;
        }

        // Reset static state when Enter Play Mode Options disables Domain Reload.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            SelectedDifficulty = null;
        }
    }
}
