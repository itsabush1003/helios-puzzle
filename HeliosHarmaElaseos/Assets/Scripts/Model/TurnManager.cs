namespace HeliosHarmaElaseos.Model
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Pure model turn manager for the match-4 game flow.
    /// Handles phase transitions, match resolution, magma-to-sunspot conversion,
    /// and the instant enemy turn after the player's move.
    /// </summary>
    public sealed class TurnManager
    {
        public enum TurnPhase
        {
            PlayerInput,
            MatchChecking,
            MatchedEffect,
            EnemyTurn,
            GameOver
        }

        public TurnPhase CurrentPhase { get; private set; }
        public int TurnCount { get; private set; } = 0;

        public event Action<TurnPhase> OnPhaseChanged;
        public event Action<int> OnTurnEnded;
        public event Action OnGameOver;
        public event Action OnDispose;
        public event Action<string> OnLog;

        private readonly SynchronizationContext _ctx;
        private readonly Random _random;
        private readonly GridData _gridData;
        private readonly EnemyData _enemyData;
        private readonly MatchSolver _matchSolver;
        private readonly BlockActionHandler _blockActionHandler;
        private IReadOnlyList<MatchSolver.MatchResult> _matchResult = null;

        public TurnManager(Random random = null, GridData gridData = null, EnemyData enemyData = null, MatchSolver matchSolver = null, BlockActionHandler blockActionHandler = null)
        {
            _ctx = SynchronizationContext.Current ?? new SynchronizationContext();
            _random = random ?? new Random();
            _gridData = gridData ?? new GridData();
            _enemyData = enemyData ?? new EnemyData(6, _gridData, _random);
            _matchSolver = matchSolver ?? new MatchSolver(_gridData);
            _blockActionHandler = blockActionHandler ?? new BlockActionHandler(_gridData.Length, _random);
            if (_gridData.Size != _matchSolver.ExpectedGridSize())
            {
                throw new ArgumentException("GridData size does not match MatchSolver expected size.");
            }

            CurrentPhase = TurnPhase.PlayerInput;
        }

        public bool IsPlayablePhase()
        {
            return CurrentPhase == TurnPhase.PlayerInput;
        }

        private void SetPhase(TurnPhase phase)
        {
            if (CurrentPhase == phase)
                return;

            CurrentPhase = phase;
            _ctx.Post(_ => OnPhaseChanged?.Invoke(phase), null);

            _ = ProcessGameLoop(_gridData);
        }

        /// <summary>
        /// Called by the controller when the player has completed their input and wishes to end their turn.
        /// </summary>
        /// <exception cref="InvalidOperationException"></exception>
        public void EndPlayerPhase()
        {
            if (CurrentPhase != TurnPhase.PlayerInput)
                throw new InvalidOperationException("Cannot end player turn outside of PlayerInput phase.");

            SetPhase(TurnPhase.MatchChecking);
        }

        public async Task ProcessGameLoop(GridData grid)
        {
            OnLog?.Invoke($"[TurnManager] Processing game loop. CurrentPhase: {CurrentPhase}, TurnCount: {TurnCount}, CurrentThread: {Thread.CurrentThread.ManagedThreadId}");
            await Task.Yield();

            // Allow other tasks to run

            switch (CurrentPhase)
            {
                case TurnPhase.PlayerInput:
                    break;
                case TurnPhase.MatchChecking:
                    await HandleMatchChecking(grid);
                    if (_matchResult == null || _matchResult.Count == 0)
                        SetPhase(TurnPhase.EnemyTurn);
                    else
                        SetPhase(TurnPhase.MatchedEffect);
                    break;
                case TurnPhase.MatchedEffect:
                    await HandleMatchedEffect(grid);
                    SetPhase(TurnPhase.MatchChecking);
                    break;
                case TurnPhase.EnemyTurn:
                    await BeginEnemyTurn();
                    break;
                case TurnPhase.GameOver:
                    GameOver();
                    break;
            }
        }

        private async Task HandleMatchChecking(GridData grid)
        {
            _matchResult = null;

            IReadOnlyList<MatchSolver.MatchResult> matches = await Task.Run(() => _matchSolver.FindMatchesAroundBlocks(grid));

            if (matches == null || matches.Count == 0)
                return;

            _matchResult = matches;
        }

        private async Task HandleMatchedEffect(GridData grid)
        {
            if (_matchResult == null || _matchResult.Count == 0)
            {
                return;
            }

            try
            {
                // Reset changed blocks history because they have been already used.
                grid.ClearChangedBlocks();

                // Simulate board updating and check when sunspot blocks are cleared.
                await _blockActionHandler.ClearMatchesAsync(grid, _matchResult, _ctx);

                grid.ClearChangedBlocks();

                // Simulate board updating where blocks are cleared.
                await _blockActionHandler.ResolveMatchedEffectAsync(grid, _matchResult, _ctx);
            }
            catch (Exception ex)
            {
                OnLog?.Invoke($"[TurnManager] Exception during ResolveMatchedEffectAsync: {ex.Message}");
                throw;
            }

        }

        private async Task BeginEnemyTurn()
        {
            bool isAttacked = false;
            try
            {
                // Enemy advancement and attack resolution happen instantly as part of the turn sync.
                isAttacked = await _enemyData.AdvanceAllEnemiesAsync(_ctx);
            }
            catch (Exception ex)
            {
                OnLog?.Invoke($"[TurnManager] Exception during BeginEnemyTurn: {ex.Message}");
                throw;
            }
            if (isAttacked)
            {
                SetPhase(TurnPhase.GameOver);
                return;
            }
            _ctx.Post(_ => EndTurn(), null);
        }

        private void EndTurn()
        {
            TurnCount++;
            OnTurnEnded?.Invoke(TurnCount);
            SetPhase(TurnPhase.PlayerInput);
        }

        private void GameOver()
        {
            _ctx.Post(_ => OnGameOver?.Invoke(), null);
        }
    }
}