namespace HeliosHarmaElaseos.Model
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Pure model helper that mutates the board during match resolution.
    /// Keeps board operations separate from turn flow so they are easier to test.
    /// </summary>
    public sealed class BlockActionHandler
    {
        private abstract class BaseBlockAction
        {
            private protected enum MatchedShape
            {
                Unknown,
                HorizontalLine,
                VerticalLine,
                Square,
                LShape,
                TShape,
                Other
            }
            private protected BlockType _targetType { get; private set; }
            public event Action<string> OnLog;
            public BaseBlockAction(BlockType targetType)
            {
                if (targetType == BlockType.Empty)
                    throw new ArgumentException("Target type cannot be Empty for a conversion action.");

                _targetType = targetType;
            }
            public async Task EffectAction(GridData grid, MatchSolver.MatchResult match)
            {
                OnLog?.Invoke($"[BaseBlockAction] EffectAction called for match of type {match.Type} with {match.Blocks.Count} blocks. targetType: {_targetType}");
                if (grid == null)
                    throw new ArgumentNullException(nameof(grid));
                if (match == null || match.Blocks == null)
                    throw new ArgumentNullException(nameof(match));
                if (match.Blocks.Count < MatchSolver.MinMatchLength)
                    throw new ArgumentException($"Match must contain at least {MatchSolver.MinMatchLength} blocks to determine shape.");
                if (match.Type != _targetType)
                    throw new ArgumentException($"Match type {match.Type} does not match expected target type {_targetType}.");

                OnLog?.Invoke($"[BaseBlockAction] Applying effect for match of type {match.Type} with {match.Blocks.Count} blocks.");
                await ApplyEffect(grid, match);
            }

            private protected abstract Task ApplyEffect(GridData grid, MatchSolver.MatchResult match);

            private protected MatchedShape DetermineMatchedShape(MatchSolver.MatchResult match)
            {
                if (match.Blocks.Count < MatchSolver.MinMatchLength)
                    throw new ArgumentException($"Match must contain at least {MatchSolver.MinMatchLength} blocks to determine shape.");

                (int minX, int minY) = (match.Blocks[0].RawX, match.Blocks[0].RawY);
                (int maxX, int maxY) = (match.Blocks[0].RawX, match.Blocks[0].RawY);
                foreach (var block in match.Blocks)
                {
                    minX = Math.Min(minX, block.RawX);
                    minY = Math.Min(minY, block.RawY);
                    maxX = Math.Max(maxX, block.RawX);
                    maxY = Math.Max(maxY, block.RawY);
                }
                int width = maxX - minX + 1;
                int height = maxY - minY + 1;
                if (width == height && match.Blocks.Count == width * height)
                    return MatchedShape.Square;
                if (height == 1)
                    return MatchedShape.HorizontalLine;
                if (width == 1)
                    return MatchedShape.VerticalLine;
                
                // For L and T shapes, we can add more complex logic here if needed.
                // For now, we'll just return Other as a default for non-line/square matches.
                return MatchedShape.Other;
            }

            private protected void Log(string message)
            {
                OnLog?.Invoke($"[BaseBlockAction] {message}");
            }

            public static (float x, float y) CalculateCenterPoint(MatchSolver.MatchResult match)
            {
                var (sumX, sumY) = (0, 0);
                foreach (var block in match.Blocks)
                {
                    sumX += block.RawX;
                    sumY += block.RawY;
                }
                return ((float)sumX / match.Blocks.Count, (float)sumY / match.Blocks.Count);
            }
        }

        private class SunspotAction: BaseBlockAction
        {
            private const int OppositeSideConvertNum = 2;
            private Random _random;
            private int _convertCnt = 0;
            private uint _currentId = 0;
            private uint[] _visited;
            public SunspotAction(int gridCount, Random random = null): base(BlockType.Sunspot)
            {
                _random = random ?? new Random();
                _visited = new uint[gridCount];
            }
            private protected override async Task ApplyEffect(GridData grid, MatchSolver.MatchResult match)
            {
                _convertCnt = 0;
                await ConvertOppositeSideAsync(grid, match);
                await ConvertAdjacentMatchAsync(grid, match);
            }

            private async Task ConvertAdjacentMatchAsync(GridData grid, MatchSolver.MatchResult match)
            {
                // 世代IDをインクリメント（配列のClearを省略するためのテクニック）
                if (++_currentId == uint.MaxValue)
                {
                    Array.Clear(_visited, 0, _visited.Length);
                    _currentId = 1;
                }

                uint id = _currentId;
                var blocks = match.Blocks;
                var adjacentCandidates = new List<(int x, int y)>(blocks.Count * 3); // 初期容量を少し確保
                Log($"[SunspotAction] Converting adjacent PhotoSphere blocks to Sunspot for match of type {match.Type} with {blocks.Count} blocks.");

                // 連結成分自身に「訪問済み(id)」のマークをつける
                for (int i = 0; i < blocks.Count; i++)
                {
                    MatchSolver.MatchedBlock p = blocks[i];
                    _visited[p.Y * grid.Width + p.X] = id;
                }
                await Task.Yield();

                for (int i = 0; i < blocks.Count; i++)
                {
                    MatchSolver.MatchedBlock p = blocks[i];

                    foreach (Direction d in Enum.GetValues(typeof(Direction)))
                    {
                        if (d == Direction.None)
                            continue;
                        var (dx, dy) = d.Vector();
                        int nc = p.X + dx;
                        int nr = p.Y + dy;

                        // 範囲外チェック
                        if ((uint)nr >= (uint)grid.Height || (uint)nc >= (uint)grid.Width)
                            (nc, nr) = grid.GetWrappedCoordinates(nc, nr);

                        int flatIndex = nr * grid.Width + nc;

                        // idと一致しない ＝ 「自分の成分ではない」かつ「まだ回収していない隣接マス」
                        if (_visited[flatIndex] != id)
                        {
                            _visited[flatIndex] = id;
                            if (grid[nc, nr] == BlockType.PhotoSphere)
                                adjacentCandidates.Add((nc, nr));
                        }
                    }
                    await Task.Yield();
                }

                int maxConvertNum = blocks.Count - _convertCnt;
                for (int i = 0; i < adjacentCandidates.Count; i++)
                {
                    if (i >= maxConvertNum) break;
                    int idx = _random.Next(i, adjacentCandidates.Count);
                    var tmp = adjacentCandidates[i];
                    adjacentCandidates[i] = adjacentCandidates[idx];
                    adjacentCandidates[idx] = tmp;
                    grid[adjacentCandidates[i].x, adjacentCandidates[i].y] = BlockType.Sunspot;
                    _convertCnt++;
                }
            }

            private async Task ConvertOppositeSideAsync(GridData grid, MatchSolver.MatchResult match)
            {
                var center = CalculateCenterPoint(match);
                int oppositeX = (int)Math.Round((center.x + grid.Width / 2) % grid.Width);
                int oppositeY = (int)Math.Round(center.y);
                int convertCnt = 0;
                Log($"[SunspotAction] Converting opposite side at ({oppositeX}, {oppositeY}) for match centered at ({center.x}, {center.y}).");
                if (grid[oppositeX, oppositeY] == BlockType.PhotoSphere)
                {
                    grid[oppositeX, oppositeY] = BlockType.Sunspot;
                    convertCnt++;
                }
                // グリッドの端までの最大距離を計算
                int maxRadius = grid.Size / 2;

                // 半径 r = 1 から外側へ順にリングを走査
                for (int r = 1; r <= maxRadius; r++)
                {
                    int minX = oppositeX - r;
                    int maxX = oppositeX + r;
                    int minY = oppositeY - r;
                    int maxY = oppositeY + r;

                    // 上辺と下辺を走査 (x: minX ～ maxX)
                    for (int x = minX; x <= maxX; x++)
                    {
                        // 上辺 (x, maxY)
                        if (grid[x, maxY] == BlockType.PhotoSphere)
                        {
                            grid[x, maxY] = BlockType.Sunspot;
                            if (++convertCnt >= OppositeSideConvertNum)
                                break;
                        }

                        // 下辺 (x, minY)
                        if (grid[x, minY] == BlockType.PhotoSphere)
                        {
                            grid[x, minY] = BlockType.Sunspot;
                            if (++convertCnt >= OppositeSideConvertNum)
                                break;
                        }
                    }

                    if (convertCnt >= OppositeSideConvertNum)
                        break;

                    // 左辺と右辺を走査 (四隅の重複を防ぐため y: minY + 1 ～ maxY - 1)
                    for (int y = minY + 1; y <= maxY - 1; y++)
                    {
                        // 左辺 (minX, y)
                        if (grid[minX, y] == BlockType.PhotoSphere)
                        {
                            grid[minX, y] = BlockType.Sunspot;
                            if (++convertCnt >= OppositeSideConvertNum)
                                break;
                        }

                        // 右辺 (maxX, y)
                        if (grid[maxX, y] == BlockType.PhotoSphere)
                        {
                            grid[maxX, y] = BlockType.Sunspot;
                            if (++convertCnt >= OppositeSideConvertNum)
                                break;
                        }
                    }

                    if (convertCnt >= OppositeSideConvertNum)
                        break;
                    await Task.Yield();
                }
                _convertCnt += convertCnt;
            }
        }
        private readonly Random _random;
        private readonly List<(int x, int y)> _candidatePositions;
        private readonly (int x, int y)[] _clearedPositions;
        private readonly List<Task> _waitingTasks;
        private readonly Dictionary<BlockType, BaseBlockAction> _conversionActions;
        private readonly Dictionary<BlockType, List<MatchSolver.MatchResult>> _buckets = new Dictionary<BlockType, List<MatchSolver.MatchResult>>();
        private readonly BlockType[] _priorityOrder = new BlockType[]
        {
            BlockType.Sunspot,
            BlockType.Special
        };

        public event Action<BlockType, ReadOnlyMemory<(int x, int y)>, (float x, float y), TaskCompletionSource<bool>> DisappearBlocksEffect;
        public event Action<ReadOnlyMemory<(int x, int y)>, TaskCompletionSource<bool>> ChangeBlockTypeEffect;
        public event Action<string> OnLog;

        public BlockActionHandler(int gridCount, Random random = null)
        {
            _random = random ?? new Random();
            _candidatePositions = new List<(int x, int y)>();
            _clearedPositions = new (int x, int y)[gridCount];
            _conversionActions = new Dictionary<BlockType, BaseBlockAction>
            {
                { BlockType.Sunspot, new SunspotAction(gridCount, _random) }
            };
            _conversionActions[BlockType.Sunspot].OnLog += OnLog;
            _waitingTasks = new List<Task>(GridData.MinSize);
            for (int i = 0; i < _priorityOrder.Length; i++)
            {
                _buckets[_priorityOrder[i]] = new List<MatchSolver.MatchResult>(GridData.MinSize);
            }
        }

        /// <summary>
        /// Clears all matched blocks from the board.
        /// </summary>
        public async Task ClearMatchesAsync(GridData grid, IReadOnlyList<MatchSolver.MatchResult> matches, SynchronizationContext syncCtx)
        {
            if (grid == null)
                throw new ArgumentNullException(nameof(grid));
            if (matches == null)
                return;

            Array.Clear(_clearedPositions, 0, _clearedPositions.Length);
            _waitingTasks.Clear();
            foreach (var bucket in _buckets.Values)
            {
                bucket.Clear();
            }

            foreach (var match in matches)
            {
                if (match == null || match.Blocks == null || !match.Type.CanClear())
                    continue;
                
                if (!_buckets.TryGetValue(match.Type, out var bucket))
                    continue;
                bucket.Add(match);
            }

            int idx = 0;
            (float x, float y) centerPoint = (0f, 0f);
            for (int i = 0; i < _priorityOrder.Length; i++)
            {
                if (!_buckets.TryGetValue(_priorityOrder[i], out var bucket))
                    continue;
                if (bucket.Count == 0)
                    continue;

                _waitingTasks.Clear();
                OnLog?.Invoke($"[BlockActionHandler] Processing matches of type {_priorityOrder[i]} with {bucket.Count} matches.");
                foreach (var match in bucket)
                {
                    int start = idx;
                    centerPoint = (0, 0);
                    foreach (var block in match.Blocks)
                    {
                        var position = (block.X, block.Y);
                        _clearedPositions[idx++] = position;

                        grid.SetBlock(block.X, block.Y, BlockType.Empty);
                    }
                    
                    TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
                    centerPoint = BaseBlockAction.CalculateCenterPoint(match);
                    OnLog?.Invoke($"[BlockActionHandler] Raising DisappearBlocksEffect for match of type {match.Type} with {match.Blocks.Count} blocks at center point ({centerPoint.x}, {centerPoint.y}).");
                    syncCtx.Post(_ =>
                        DisappearBlocksEffect?.Invoke(match.Type, _clearedPositions.AsMemory(start..idx), centerPoint, tcs)
                        ,null
                    );

                    _waitingTasks.Add(tcs.Task);
                }
                await Task.WhenAll(_waitingTasks);
            }
        }

        public async Task ResolveMatchedEffectAsync(GridData grid, IReadOnlyList<MatchSolver.MatchResult> matches, SynchronizationContext syncCtx)
        {
            if (grid == null)
                throw new ArgumentNullException(nameof(grid));
            if (matches == null)
                return;

            OnLog?.Invoke($"[BlockActionHandler] Resolving matched effects for {matches.Count} matches.");
            foreach (var match in matches)
            {
                OnLog?.Invoke($"[BlockActionHandler] Processing match of type {match.Type} with {match.Blocks.Count} blocks.");
                if (!_conversionActions.TryGetValue(match.Type, out var action)) continue;
                await action.EffectAction(grid, match);
            }

            OnLog?.Invoke($"[BlockActionHandler] Finished resolving matched effects. Now filling empty blocks to PhotoSphere.");
            // fill empty blocks to photosphere
            for (int i = 0; i < _clearedPositions.Length; i++)
            {
                var (x, y) = _clearedPositions[i];
                if (grid[x, y] == BlockType.Empty)
                    grid[x, y] = BlockType.PhotoSphere;
            }

            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>(false);
            syncCtx.Post(_ => ChangeBlockTypeEffect?.Invoke(grid.GetChangedBlocks(), tcs), null);
            await tcs.Task;
        }
    }
}