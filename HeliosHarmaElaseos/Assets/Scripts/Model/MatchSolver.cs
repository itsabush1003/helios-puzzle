namespace HeliosHarmaElaseos.Model
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Detects matches on a toroidal grid using connected-component flood-fill.
    /// Matches are any group of 4+ adjacent blocks of the same matchable type.
    /// Supports both full grid scans (for board initialization) and region scans (for post-move queries).
    /// </summary>
    public sealed class MatchSolver
    {
        /// <summary>
        /// Represents a single block that is part of a match.
        /// </summary>
        public struct MatchedBlock
        {
            public readonly int X;
            public readonly int Y;
            public readonly int RawX;
            public readonly int RawY;

            public MatchedBlock(int x, int y, int rawX, int rawY)
            {
                (X, Y) = (x, y);
                (RawX, RawY) = (rawX, rawY);
            }
        }

        /// <summary>
        /// Result of a match: a list of all blocks forming a connected component.
        /// </summary>
        public sealed class MatchResult
        {
            public BlockType Type { get; private set; }
            public IReadOnlyList<MatchedBlock> Blocks { get; private set; }

            public MatchResult(IReadOnlyList<MatchedBlock> blocks, BlockType type)
            {
                Type = type;
                Blocks = new List<MatchedBlock>(blocks);
            }
        }

        /// <summary>
        /// A simple boolean grid to track visited cells during flood-fill.
        /// Uses the underlying GridData structure for toroidal wrapping and pole row handling.
        /// The grid is initialized with the same dimensions as the main grid.
        /// </summary>
        private sealed class BoolGrid
        {
            private readonly GridData _grid;
            public int Size => _grid.Size;

            public BoolGrid(int size)
            {
                _grid = new GridData(size);
            }

            public bool GetBool(int x, int y)
            {
                return _grid.GetBlock(x, y) == BlockType.Special; // Using Special as true, Empty as false
            }

            public void SetBool(int x, int y, bool value)
            {
                _grid.SetBlock(x, y, value ? BlockType.Special : BlockType.Empty);
            }

            public void Clear()
            {
                _grid.Clear();
            }

            public void Add((int x, int y) coord)
            {
                SetBool(coord.x, coord.y, true);
            }

            public bool Contains((int x, int y) coord)
            {
                return GetBool(coord.x, coord.y);
            }
        }

        internal const int MinMatchLength = 4;
        private readonly BoolGrid _visited;
        private readonly Queue<(int, int)> _bfsQueue;
        private readonly List<MatchResult> _resultList;

        public MatchSolver(GridData grid)
        {
            _visited = new BoolGrid(grid.Size);
            _bfsQueue = new Queue<(int, int)>();
            _resultList = new List<MatchResult>(grid.Size * grid.Size / MinMatchLength);
        }

        public int ExpectedGridSize()
        {
            return _visited.Size;
        }

        /// <summary>
        /// Full grid scan. Finds all connected components of 4+ matchable blocks.
        /// Use this for board initialization to detect pre-existing chains.
        /// </summary>
        public IReadOnlyList<MatchResult> FindMatches(GridData grid, Func<bool> isCanceled = null)
        {
            _visited.Clear();
            _resultList.Clear();

            ScanRectangleCore(grid, 0, grid.Width - 1, 0, grid.Height - 1, isCanceled);
            return _resultList;
        }

        /// <summary>
        /// Convenience method to scan a rectangular region around touched blocks.
        /// Computes the bounding box of all touched blocks, then calls ScanRectangleCore.
        /// </summary>
        public IReadOnlyList<MatchResult> FindMatchesAroundBlocks(GridData grid, Func<bool> isCanceled = null)
        {
            _visited.Clear();
            _resultList.Clear();

            int minX = grid.Width, maxX = 0;
            int minY = grid.Height, maxY = 0;
            bool hasBlocks = false;
            ReadOnlyMemory<(int x, int y)> changedBlocks = grid.GetChangedBlocks();

            foreach (var (x, y) in changedBlocks.Span)
            {
                hasBlocks = true;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            if (!hasBlocks)
                return default;

            ScanRectangleCore(grid, minX, maxX, minY, maxY, isCanceled);
            return _resultList;
        }

        private void ScanRectangleCore(GridData grid, int minX, int maxX, int minY, int maxY, Func<bool> isCanceled = null)
        {
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (isCanceled?.Invoke() ?? false)
                    {
                        _resultList.Clear();
                        return;
                    }

                    if (_visited.Contains((x, y)))
                        continue;

                    BlockType blockType = grid.GetBlock(x, y);

                    if (!IsMatchableType(blockType))
                    {
                        _visited.Add((x, y));
                        continue;
                    }

                    List<MatchedBlock> component = FloodFillComponent(grid, x, y, blockType, isCanceled);

                    if (component.Count >= MinMatchLength)
                    {
                        MatchResult match = new MatchResult(component, blockType);
                        _resultList.Add(match);
                    }
                }
            }
        }

        /// <summary>
        /// BFS flood-fill to find all connected blocks of the target type.
        /// Note: BFS naturally expands beyond the region bounds to find complete chains.
        /// </summary>
        private List<MatchedBlock> FloodFillComponent(GridData grid, int startX, int startY, BlockType targetType, Func<bool> isCanceled = null)
        {
            List<MatchedBlock> component = new List<MatchedBlock>(8);
            _bfsQueue.Clear();
            _bfsQueue.Enqueue((startX, startY));
            _visited.Add((startX, startY));

            while (_bfsQueue.Count > 0)
            {
                if (isCanceled?.Invoke() ?? false)
                {
                    _bfsQueue.Clear();
                    component.Clear();
                    break;
                }

                var (x, y) = _bfsQueue.Dequeue();
                var normalized = grid.GetWrappedCoordinates(x, y);
                component.Add(new MatchedBlock(normalized.x, normalized.y, x, y));

                // Check all 4 orthogonal neighbors with spherical wrapping
                foreach (Direction direction in Enum.GetValues(typeof(Direction)))
                {
                    if (direction == Direction.None)
                        continue;
                    CheckAndEnqueueNeighbor(grid, x, y, direction, targetType);
                }
            }

            return component;
        }

        private void CheckAndEnqueueNeighbor(GridData grid, int x, int y, Direction direction, BlockType targetType)
        {
            var (dx, dy) = direction.Vector();
            int nx = x + dx;
            int ny = y + dy;

            if (_visited.Contains((nx, ny)))
                return;

            BlockType neighborType = grid.GetBlock(nx, ny);

            if (neighborType == targetType)
            {
                _visited.Add((nx, ny));
                _bfsQueue.Enqueue((nx, ny));
            }
        }

        private static bool IsMatchableType(BlockType blockType)
        {
            return blockType == BlockType.Sunspot || blockType == BlockType.Special;
        }
    }
}