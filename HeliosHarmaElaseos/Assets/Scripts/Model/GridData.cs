namespace HeliosHarmaElaseos.Model
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Threading.Tasks;

    public interface IReadOnlyGridData
    {
        public int Width { get; }
        public int Height { get; }
        public int Length { get; }
        public int Size { get; }
        public BlockType GetBlock(int x, int y);
    }

    /// <summary>
    /// Pure model representation of a spherical grid mapped to a 2D array.
    /// The grid is a toroidal surface with a 2:1 aspect ratio, where the left and right edges wrap around, and the top and bottom edges represent the poles of the sphere pseudoly.
    /// Each row is the spherical segment between two adjacent Y-axis great circles, stacked vertically and segmented horizontally by great circles along the X-axis into columns.
    /// X and Y boundary crossing maps across the pole row.
    /// </summary>
    public sealed class GridData: IReadOnlyGridData
    {
        internal const int MinSize = 6;     // Arbitrary lower limit to ensure meaningful grid size
        internal const int MaxSize = 18;    // Arbitrary upper limit to ensure visibliity on screen and performance
        private const int DefaultSize = 8;
        private readonly int _size;
        public int Width => _size * 2;
        public int Height => _size;
        public int Size => _size;
        public int Length => _cells.Length;

        private readonly BlockType[,] _cells;
        private BlockType[] _slideBuffer;
        private (int x, int y)[] _changedBlocks;
        private int _changedBlockCount = 0;

        public GridData(int size = DefaultSize)
        {
            if (size < MinSize || size > MaxSize)
            {
                throw new ArgumentOutOfRangeException($"Grid size must be between {MinSize} and {MaxSize}.");
            }

            _size = size;
            _cells = new BlockType[Height, Width];
            _slideBuffer = new BlockType[Width];
            _changedBlocks = new (int x, int y)[Width];   // 暫定でWidth置き　理論上のMAXはWidth*3.5?
            _changedBlockCount = 0;
            Clear();
        }

        public BlockType this[int x, int y]
        {
            get => GetBlock(x, y);
            set => SetBlock(x, y, value);
        }

        public BlockType this[(int x, int y) p]
        {
            get => GetBlock(p.x, p.y);
            set => SetBlock(p.x, p.y, value);
        }

        /// <summary>
        /// Returns the block type at the wrapped coordinate.
        /// X and Y overflow maps to the pole row with a half-width X offset.
        /// </summary>
        public BlockType GetBlock(int x, int y)
        {
            var (safeX, safeY) = GetWrappedCoordinates(x, y);
            return _cells[safeY, safeX];
        }

        /// <summary>
        /// Sets the block type at the wrapped coordinate.
        /// X and Y overflow maps to the pole row with a half-width X offset.
        /// </summary>
        public void SetBlock(int x, int y, BlockType type)
        {
            var (safeX, safeY) = GetWrappedCoordinates(x, y);
            _cells[safeY, safeX] = type;
            if (_changedBlockCount >= _changedBlocks.Length - 1) ExpandBlockMemory();
            _changedBlocks[_changedBlockCount++] = (safeX, safeY);
        }

        public void SetBlocks(ReadOnlySpan<(int x, int y, BlockType type)> blocks)
        {
            Array.Clear(_changedBlocks, 0, _changedBlocks.Length);
            for(int i = 0; i < blocks.Length; i++)
            {
                SetBlock(blocks[i].x, blocks[i].y, blocks[i].type);
            }
        }

        public void SlideBlocks(int x, int y, Direction direction, int shift)
        {
            Array.Clear(_changedBlocks, 0, _changedBlocks.Length);
            _changedBlockCount = 0;
            Direction d;
            if (direction.IsHorizontal())
            {
                if (shift > 0) d = Direction.Right;
                else if (shift < 0) d = Direction.Left;
                else return;
            }
            else if (direction.IsVertical())
            {
                if (shift > 0) d = Direction.Up;
                else if (shift < 0) d = Direction.Down;
                else return;
            }
            else
            {
                throw new ArgumentException("Invalid direction for sliding blocks", nameof(direction));
            }
            shift = Math.Abs(shift);
            shift %= Width; // Moving by the Width distance corresponds to completing one full circuit along the spherical surface
            if (shift == 0) return;
            (x, y) = GetWrappedCoordinates(x, y);

            switch (d)
            {
                case Direction.Left:
                    shift = Width - shift;  // Convert left shift to equivalent right shift
                    goto case Direction.Right;
                case Direction.Right:
                    SlideHorizontalBlocks(y, shift);
                    break;
                case Direction.Down:
                    shift = Height * 2 - shift; // Convert down shift to equivalent up shift
                    goto case Direction.Up;
                case Direction.Up:
                    SlideVerticalBlocks(x, shift);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(direction), "Invalid direction for sliding blocks");
            }
        }

        private void SlideHorizontalBlocks(int y, int slideAmount)
        {
            Span<BlockType> row = MemoryMarshal.CreateSpan(ref _cells[y, 0], Width);
            row.Reverse();
            row.Slice(0, slideAmount).Reverse();
            row.Slice(slideAmount).Reverse();
            for (int i = 0; i < Width; i++) _changedBlocks[_changedBlockCount++] = (i, y);
        }

        private void SlideVerticalBlocks(int x, int slideAmount)
        {
            for (int i = 0; i < slideAmount; i++)
            {
                _slideBuffer[i] = GetBlock(x, Height * 2 - slideAmount + i);
            }
            for (int y = Height * 2 - 1; y >= slideAmount; y--)
            {
                SetBlock(x, y, GetBlock(x, y - slideAmount));
            }
            for (int i = 0; i < slideAmount; i++)
            {
                SetBlock(x, i, _slideBuffer[i]);
            }
        }

        public ReadOnlyMemory<(int x, int y)> GetChangedBlocks()
        {
            if (_changedBlocks == null || _changedBlockCount == 0) return default;
            return _changedBlocks.AsMemory(0, _changedBlockCount);
        }

        public void ClearChangedBlocks()
        {
            Array.Clear(_changedBlocks, 0, _changedBlocks.Length);
            _changedBlockCount = 0;
        }

        private void ExpandBlockMemory()
        {
            (int x, int y)[] newMemory = new (int x, int y)[_changedBlocks.Length * 2];
            Array.Copy(_changedBlocks, newMemory, _changedBlockCount);
            _changedBlocks = newMemory;
        }

        /// <summary>
        /// Clears every cell to Empty.
        /// </summary>
        public void Clear()
        {
            if (_cells == null) throw new InvalidOperationException("Grid cells are not initialized.");
            Array.Clear(_cells, 0, _cells.Length);
            Array.Clear(_changedBlocks, 0, _changedBlocks.Length);
            _changedBlockCount = 0;
        }

        /// <summary>
        /// Initialize every cell to PhotoSphere.
        /// </summary>
        public void Initialize()
        {
            if (_cells == null) throw new InvalidOperationException("Grid cells are not initialized.");
            int usableProcessors = Math.Max(1, Environment.ProcessorCount - 1); // Leave one core free for the main thread
            int rowsPerTask = Math.Max(1, (int)Math.Ceiling((double)Height / usableProcessors));
            Parallel.For(0, usableProcessors, taskIndex =>
            {
                int startRow = taskIndex * rowsPerTask;
                if (startRow >= Height) return; // Out of bounds for this task

                int endRow = (startRow + rowsPerTask > Height) ? Height : startRow + rowsPerTask;

                for (int y = startRow; y < endRow; y++)
                {
                    for (int x = 0; x < Width; x++)
                    {
                        _cells[y, x] = BlockType.PhotoSphere; // Default to PhotoSphere for initialization
                    }
                }
            });
        }

        public (int x, int y) GetWrappedCoordinates(int x, int y)
        {
            return GetWrappedCoordinates(x, y, Width, Height);
        }

        /// <summary>
        /// Returns the wrapped coordinates for any (x, y) input.
        /// X and Y overflow maps to the pole row.
        /// </summary>
        public static (int x, int y) GetWrappedCoordinates(int x, int y, int width, int height)
        {
            int quotient = Math.DivRem(y, height, out int remainder);
            int halfRotate = quotient % 2;
            int wrappedY = (remainder < 0) ? height + remainder : remainder; // Wrap Y within [0, Height) range
            int offsetX = (halfRotate + (y < 0 ? 1 : 0)) * (width / 2); // Offset for pole row wrapping
            int wrappedX = SafeModulo(x + offsetX, width);

            return (wrappedX, wrappedY);
        }

        /// <summary>
        /// Returns a non-negative index in the range [0, modulus) from any integer.
        /// This avoids negative indexes when wrapping torus coordinates.
        /// </summary>
        private static int SafeModulo(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }
    }
}
