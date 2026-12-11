using System;
using System.Linq;
using UnityEngine;
using HeliosHarmaElaseos.Model;
using HeliosHarmaElaseos.View;

namespace HeliosHarmaElaseos.Controller
{
    [DisallowMultipleComponent]
    public sealed class GameInitializer : MonoBehaviour
    {
        private sealed class DebugLogger
        {
            public void Log(string message)
            {
                Debug.Log(message);
            }

            public void LogWarning(string message)
            {
                Debug.LogWarning(message);
            }

            public void LogError(string message)
            {
                Debug.LogError(message);
            }
        }
        
        [Header("Difficulty")]
        [SerializeField] private GameDifficultySettings selectedDifficulty;

        [Header("Controller")]
        [SerializeField] private PlayerInputController playerInputController;

        [Header("View")]
        [SerializeField] private GridView gridView;
        [SerializeField] private EnemyView enemyView;
        [SerializeField] private UIView uiView;

        private System.Random _random;
        private TurnManager _manager;
        private DebugLogger _logger;

        private void Awake()
        {
            if (playerInputController == null)
            {
                Debug.LogError("[GameInitializer] PlayerInputController not set.");
                throw new InvalidOperationException("PlayerInputController must be assigned in the inspector.");
            }

            if (gridView == null)
            {
                Debug.LogError("[GameInitializer] GridView not set.");
                throw new InvalidOperationException("GridView must be assigned in the inspector.");
            }

            if (enemyView == null)
            {
                Debug.LogError("[GameInitializer] EnemyView not set.");
                throw new InvalidOperationException("EnemyView must be assigned in the inspector.");
            }

            if (uiView == null)
            {
                Debug.LogError("[GameInitializer] UIView not set.");
                throw new InvalidOperationException("UIView must be assigned in the inspector.");
            }

            if (GameLaunchContext.SelectedDifficulty != null)
            {
                selectedDifficulty = GameLaunchContext.SelectedDifficulty;
            }
            
            _random = new System.Random();
            GridData gridModel = InitializeBoard();

            MatchSolver solver = new MatchSolver(gridModel);
            BlockActionHandler blockActionHandler = new BlockActionHandler(gridModel.Length, _random);
            EnemyData enemyData = new EnemyData(selectedDifficulty.EnemyCount, gridModel, _random);
            _manager = new TurnManager(_random, gridModel, enemyData, solver, blockActionHandler);
            _manager.OnTurnEnded += uiView.UpdateCountNum;
            _manager.OnGameOver += uiView.ShowGameOver;
            blockActionHandler.DisappearBlocksEffect += gridView.AnimateMatchedBlocks;
            blockActionHandler.ChangeBlockTypeEffect += gridView.ApplyVisualChanges;
            gridView.OnBlocksSwiped += gridModel.SlideBlocks;
            enemyData.OnEnemiesMoved += enemyView.MoveEnemies;
            enemyView.IsPlayablePhase += _manager.IsPlayablePhase;
            uiView.OnDisposeAction += DisposeUIView;
            gridView.OnDisposeAction += () =>
            {
                blockActionHandler.DisappearBlocksEffect -= gridView.AnimateMatchedBlocks;
                blockActionHandler.ChangeBlockTypeEffect -= gridView.ApplyVisualChanges;
                gridView.OnBlocksSwiped -= gridModel.SlideBlocks;
            };
            enemyView.OnDisposeAction += () =>
            {
                enemyData.OnEnemiesMoved -= enemyView.MoveEnemies;
                enemyView.IsPlayablePhase -= _manager.IsPlayablePhase;
            };

#if UNITY_EDITOR
            _logger = new DebugLogger();
            _manager.OnLog += _logger.Log;
            enemyData.OnLog += _logger.Log;
            blockActionHandler.OnLog += _logger.Log;
#endif

            gridView.Initialize(gridModel);
            uiView.Initialize(_manager.TurnCount);
            enemyView.Initialize(gridModel, enemyData, selectedDifficulty);
            playerInputController.Initialize(gridModel, _manager, gridView);
        }

        private void OnDestroy()
        {
#if UNITY_EDITOR
            _manager.OnLog -= _logger.Log;
#endif
        }

        private GridData InitializeBoard()
        {
            if (selectedDifficulty == null)
            {
                Debug.LogWarning("[GameInitializer] No difficulty settings assigned. Falling back to a default 12x6 board.");
                selectedDifficulty = CreateDefaultDifficultySettings();
            }

            GridData gridModel = new GridData(selectedDifficulty.Size);
            gridModel.Initialize();
            // Set initial sunspots based on the selected difficulty settings
            // Uses Fisher-Yates partial shuffle to avoid duplicates.
            int[] sunspotCandidateIndices = Enumerable.Range(0, gridModel.Width * gridModel.Height).ToArray();
            for (int i = 0; i < selectedDifficulty.InitialSunspotsCount; i++)
            {
                int n = _random.Next(i, gridModel.Width * gridModel.Height);
                (sunspotCandidateIndices[i], sunspotCandidateIndices[n]) = (sunspotCandidateIndices[n], sunspotCandidateIndices[i]);
                int y = Math.DivRem(sunspotCandidateIndices[i], gridModel.Width, out int x);
                gridModel.SetBlock(x, y, BlockType.Sunspot);
            }

#if UNITY_EDITOR
            Debug.Log($"[GameInitializer] Initialized grid for '{selectedDifficulty.DifficultyName}' with size {gridModel.Width}x{gridModel.Height}.");
#endif
            return gridModel;
        }

        private static GameDifficultySettings CreateDefaultDifficultySettings()
        {
            var settings = ScriptableObject.CreateInstance<GameDifficultySettings>();
            return settings;
        }

        private void DisposeUIView()
        {
            _manager.OnTurnEnded -= uiView.UpdateCountNum;
            _manager.OnGameOver -= uiView.ShowGameOver;
        }
    }
}