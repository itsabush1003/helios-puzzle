using System;
using System.Threading;
using System.Threading.Tasks;

namespace HeliosHarmaElaseos.Model
{
    public interface IReadOnlyEnemyData
    {
        public const int MinEnemyDepth = 3;
        public const int MaxEnemyDepth = 10;
        public int EnemiesCount { get; }
        public ReadOnlyMemory<(int x, int y, int z)> EnemiesCoords { get; }
        public (int x, int y, int z) GenerateEnemy(int idx);
        public void DeleteEnemy(int idx);
        public void Clear();
    }

    public sealed class EnemyData : IReadOnlyEnemyData
    {
        private enum Direction3D
        {
            Forward,
            Backward
        }
        private static class DirectionHelper
        {
            public static (int x, int y, int z) GetDirectionVector<T>(T direction) where T : Enum
            {
                switch (direction)
                {
                    case Direction:
                        return direction switch
                        {
                            Direction.Left => (-1, 0, 0),
                            Direction.Right => (1, 0, 0),
                            Direction.Up => (0, 1, 0),
                            Direction.Down => (0, -1, 0),
                            _ => (0, 0, 0),
                        };
                    case Direction3D:
                        return direction switch
                        {
                            Direction3D.Forward => (0, 0, -1),
                            Direction3D.Backward => (0, 0, 1),
                            _ => (0, 0, 0),
                        };
                    default:
                        return (0, 0, 0);
                }
            }
        }

        private bool[,] _existEnemies;
        private (int x, int y, int z)[] _enemyIndecies;
        private int _enemiesCount;
        private int _enemyGridWidth;
        private int _enemyGridHeight;
        private Random _random;

        public int EnemiesCount => _enemiesCount;
        public ReadOnlyMemory<(int x, int y, int z)> EnemiesCoords => _enemyIndecies.AsMemory(0, _enemiesCount);

        public event Action<TaskCompletionSource<bool>> OnEnemiesMoved;
        public event Action<string> OnLog;

        public EnemyData(int enemyCount, GridData gridData, Random random = null)
        {
            _random = random ?? new Random();
            _existEnemies = new bool[gridData.Height, gridData.Width];
            _enemyIndecies = new (int x, int y, int z)[enemyCount];
            _enemiesCount = 0;
            _enemyGridWidth = gridData.Width;
            _enemyGridHeight = gridData.Height;

            for (int i = 0; i < enemyCount; i++)
            {
                GenerateEnemy(i);
            }
        }

        public (int x, int y, int z) GenerateEnemy(int idx)
        {
            if ((uint)idx >= (uint)_enemyIndecies.Length)
                throw new ArgumentOutOfRangeException($"Given idx: {idx} is out of range of enemies indecies.");

            if (idx < _enemiesCount)
                throw new InvalidOperationException($"Enemy of #{idx} has already exist.");

            int x = _random.Next(0, _enemyGridWidth);
            int y = _random.Next(0, _enemyGridHeight);
            if (_existEnemies[y, x])
            {
                return GenerateEnemy(idx);
            }
            // If added to the end, it is considered a Respawn and an Enemy is generated at the furthest location.
            int z = idx == _enemyIndecies.Length - 1 ? IReadOnlyEnemyData.MaxEnemyDepth - 1 : _random.Next(IReadOnlyEnemyData.MinEnemyDepth, IReadOnlyEnemyData.MaxEnemyDepth);
            _existEnemies[y, x] = true;
            _enemyIndecies[idx] = (x, y, z);
            _enemiesCount++;
            return (x, y, z);
        }

        public void DeleteEnemy(int idx)
        {
            if ((uint)idx >= (uint)_enemyIndecies.Length)
                throw new ArgumentOutOfRangeException($"Given idx: {idx} is out of range of enemies indecies.");

            if (idx >= _enemiesCount)
                throw new ArgumentOutOfRangeException($"Given idx: {idx} is over current enemies count.");

            var (x, y, _) = _enemyIndecies[idx];
            if (!_existEnemies[y, x])
                throw new InvalidOperationException($"Enemy of #{idx} has not exist.");

            _existEnemies[y, x] = false;
            _enemyIndecies[idx] = _enemyIndecies[_enemiesCount - 1];
            _enemiesCount--;
        }

        public void Clear()
        {
            Array.Clear(_existEnemies, 0, _existEnemies.Length);
            Array.Clear(_enemyIndecies, 0, _enemyIndecies.Length);
            _enemiesCount = 0;
        }

        public async Task<bool> AdvanceAllEnemiesAsync(SynchronizationContext syncCtx)
        {
            bool hasEnemyAttacked = false;
            for (int i = 0; i < _enemiesCount; i++)
            {
                MoveEnemy(i, Direction3D.Forward);
                if (_enemyIndecies[i].z == 0)
                {
                    hasEnemyAttacked = true;
                }
                await Task.Yield();
            }

            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>(false);
            syncCtx.Post(_ => OnEnemiesMoved?.Invoke(tcs), null);
            await tcs.Task;

            return hasEnemyAttacked;
        }

        private void MoveEnemy<T>(int idx, T direction) where T : Enum
        {
            if ((uint)idx >= (uint)_enemyIndecies.Length)
                throw new ArgumentOutOfRangeException($"Given idx: {idx} is out of range of enemies indecies.");

            if (idx >= _enemiesCount)
                throw new ArgumentOutOfRangeException($"Given idx: {idx} is over current enemies count.");

            var (x, y, z) = _enemyIndecies[idx];
            if (!_existEnemies[y, x])
                throw new InvalidOperationException($"Enemy of #{idx} has not exist.");
            
            var (dx, dy, dz) = DirectionHelper.GetDirectionVector(direction);
            var (nx, ny) = GridData.GetWrappedCoordinates(x + dx, y + dy, _enemyGridWidth, _enemyGridHeight);
            if (_existEnemies[ny, nx])
                (nx, ny) = (x, y);
            int nz = Math.Clamp(z + dz, 0, IReadOnlyEnemyData.MaxEnemyDepth);
            _existEnemies[y, x] = false;
            _existEnemies[ny, nx] = true;
            _enemyIndecies[idx] = (nx, ny, nz);
        }
    }

}