using UnityEngine;

namespace HeliosHarmaElaseos.Model
{
    public enum DifficultyLevel
    {
        Tutorial,
        Easy,
        Normal,
        Hard,
        Endless
    }

    [CreateAssetMenu(fileName = "GameDifficultySettings", menuName = "HeliosHarmaElaseos/Game Difficulty Settings")]
    public sealed class GameDifficultySettings : ScriptableObject
    {
        private const int MinInitialSunspotsCount = 8; // Minimum number of sunspots to ensure a playable board state.
        private const int MinEnemyCount = 4; // Minimum number of enemies to ensure a playable challenge.
        [SerializeField] private DifficultyLevel difficultyLevel = DifficultyLevel.Normal;
        [SerializeField, Min(GridData.MinSize)] private int size = 6;
        [SerializeField, Min(MinInitialSunspotsCount)] private int initialSunspotsCount = MinInitialSunspotsCount;
        [SerializeField, Min(MinEnemyCount)] private int enemyCount = MinEnemyCount;

        public string DifficultyName => difficultyLevel.ToString();
        public int Size => size;
        public int InitialSunspotsCount => initialSunspotsCount;
        public int EnemyCount => enemyCount;

        private void OnValidate()
        {
            size = Mathf.Max(GridData.MinSize, size);
            initialSunspotsCount = Mathf.Max(MinInitialSunspotsCount, initialSunspotsCount);
            enemyCount = Mathf.Max(MinEnemyCount, enemyCount);

            int maxSunspots = Size * Size / 4; // Limit sunspots to a quarter of the board size for balance.
            if (initialSunspotsCount > maxSunspots)
            {
                initialSunspotsCount = maxSunspots;
            }
        }

        public bool IsTutorial => difficultyLevel == DifficultyLevel.Tutorial;
        public bool IsEndless => difficultyLevel == DifficultyLevel.Endless;
    }
}