using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;
using UnityEngine.Pool;
using HeliosHarmaElaseos.Model;

namespace HeliosHarmaElaseos.View
{
    /// <summary>
    /// Enemy を球面グリッド上に配置する View。
    /// <para>
    /// 生成場所は GridView と同様の 2D インデックス (x, y) で表され、
    /// インデックスおよび半径（グリッド原点からの距離）は初期化時にランダムに決定される。
    /// 座標計算には <see cref="GridView.BlockRotationJob.ComputeWorldPosition"/> を使用する。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyView : MonoBehaviour
    {
        public enum EnemyType
        {
            Meteor,
            Alien,
            None
        }
        private readonly struct Enemy
        {
            public readonly EnemyType Type;
            public readonly GameObject GameObject;

            public Enemy(EnemyType type, GameObject gameObject)
            {
                Type = type;
                GameObject = gameObject;
            }
        }
        private sealed class EnemyPool
        {
            private readonly ObjectPool<GameObject> _pool;
            private readonly EnemyType  _type;
            private readonly GameObject _prefab;
            private readonly Transform  _poolRoot;
            private readonly Transform  _parent;
            public EnemyPool(
                EnemyType  type,
                GameObject prefab,
                Transform  poolRoot,
                Transform  parent,
                int        maxSize)
            {
                _type     = type;
                _prefab   = prefab;
                _poolRoot = poolRoot;
                _parent   = parent;
                // ラムダではなく this のメソッドを delegate として渡す
                _pool = new ObjectPool<GameObject>(
                    createFunc:      Create,
                    actionOnGet:     OnGet,
                    actionOnRelease: OnRelease,
                    actionOnDestroy: OnPoolDestroy,
                    collectionCheck: true,
                    defaultCapacity: maxSize,
                    maxSize:         maxSize
                );
            }
            public GameObject Get()              => _pool.Get();
            public void Release(GameObject gameObject)   => _pool.Release(gameObject);
            public void Dispose()                => _pool.Dispose();
            public int CountAll                  => _pool.CountAll;
            public int CountActive               => _pool.CountActive;
            public int CountInactive             => _pool.CountInactive;
            // ---------- ObjectPool コールバック ----------
            private GameObject Create()
            {
                if (_prefab == null)
                    throw new InvalidOperationException($"No prefab is configured for EnemyType {_type}.");

                GameObject go = _prefab != null
                    ? UnityEngine.Object.Instantiate(_prefab, _poolRoot, false)
                    : CreateFallbackPrimitive();
                Enemy enemy = new Enemy(_type, go);
                return go;
            }
            private void OnGet(GameObject gameObject)
            {
                gameObject.transform.SetParent(_parent);
                gameObject.SetActive(true);
            }
            private void OnRelease(GameObject gameObject)
            {
                gameObject.transform.SetParent(_poolRoot);
                gameObject.SetActive(false);
            }
            // Destroy は副作用のみなので static で問題なし
            private static void OnPoolDestroy(GameObject gameObject) => UnityEngine.Object.Destroy(gameObject);
            private GameObject CreateFallbackPrimitive()
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.transform.SetParent(_poolRoot, false);
                return go;
            }
        }

        [BurstCompile]
        public struct EnemyMoveJob : IJobParallelForTransform
        {
            [ReadOnly] public int activeEnemyCount;
            [ReadOnly] public float moveSpeed;
            [ReadOnly] public float deltaTime;
            [ReadOnly] public NativeArray<int3> enemyCoords;
            [ReadOnly] public int gridWidth;
            [ReadOnly] public float deltaU;
            [ReadOnly] public float deltaV;
            [ReadOnly] public float depthRate;
            [ReadOnly] public float radiusOffset;
            [ReadOnly] public float3 cameraUp;
            [ReadOnly] public float minScale;
            [ReadOnly] public float maxScale;

            public void Execute(int index, TransformAccess transform)
            {
                if (index >= activeEnemyCount)
                    return;

                int3 coord = enemyCoords[index];
                float radius = coord.z * depthRate + radiusOffset;
                float3 targetPosition = GridView.BlockRotationJob.ComputeWorldPosition(
                    coord.x, coord.y, gridWidth, deltaU, deltaV, 0.0f,
                    radius, new float3(0f, 0f, 0f));
                transform.position = math.lerp(transform.position, targetPosition, deltaTime);
                transform.rotation = quaternion.LookRotationSafe(targetPosition / radius, cameraUp);
                transform.localScale = Vector3.one * math.lerp(minScale, maxScale, 1f - (float)coord.z * depthRate);
            }
        }

        // ---------------------------------------------------------------
        // Inspector フィールド
        // ---------------------------------------------------------------
        [Header("Enemy Pool Settings")]
        [Tooltip("Enemy をプールするための親オブジェクト")]
        [SerializeField] private Transform enemyPoolRoot;
        [Tooltip("Enemy を配置するための親オブジェクト")]
        [SerializeField] private Transform enemyParent;

        [Header("Enemy Prefab")]
        [Tooltip("Instantiate する Enemy のプレハブ")]
        [SerializeField] private GameObject enemyPrefab;

        [Header("Ash Prefab")]
        [Tooltip("Instantiate する Ash パーティクルのプレハブ")]
        [SerializeField] private ParticleSystem enemyAshPrefab;

        [Header("Grid Parameters")]
        [Tooltip("ComputeWorldPosition に渡す angleOffset（GridView と同値を設定）")]
        [SerializeField] private const float _angleOffset = 0.0f;

        [Tooltip("半径の最小値（グリッド原点からの距離）")]
        [SerializeField, Min(1.5f)] private float radiusMin = 1.5f;

        [Tooltip("半径の最大値（グリッド原点からの距離）")]
        [SerializeField, Range(2.0f, 10.0f)] private float radiusMax = 5.0f;

        [Tooltip("Enemy のスケールの最小値")]
        [SerializeField, Range(0.1f, 1.0f)] private float scaleMin = 0.1f;
        [Tooltip("Enemy のスケールの最大値")]
        [SerializeField, Range(1.0f, 2.0f)] private float scaleMax = 1.0f;

        [Tooltip("ComputeWorldPosition に渡す boardOffset（GridView と同値を設定）")]
        [SerializeField] private Vector3 boardOffset = default;

        // ---------------------------------------------------------------
        // 内部状態
        // ---------------------------------------------------------------

        private int _gridWidth = 8;
        private int _gridHeight = 4;
        private float _deltaU = 0.25f;
        private float _deltaV = 0.5f;

        private IReadOnlyEnemyData _enemyData;
        private EnemyPool _enemyPool;
        /// <summary>生成済み Enemy の GameObject 配列。</summary>
        private GameObject[, ] _enemies;
        private int2[] _enemyIndices;
        private Transform[] _transformArray;
        private TransformAccessArray _transformAccessArray;
        private NativeArray<int3> _enemyIndices3D;
        private JobHandle _moveJobHandle;
        private bool _doRespawn = false;
        private CancellationTokenSource _enemyCts;

        public event Func<bool> IsPlayablePhase;
        public event Action OnDisposeAction;

        // ---------------------------------------------------------------
        // プロパティ
        // ---------------------------------------------------------------

        /// <summary>現在シーンに存在する Enemy の数。</summary>
        public int EnemyCount => _enemyData.EnemiesCount;

        // ---------------------------------------------------------------
        // 初期化
        // ---------------------------------------------------------------

        /// <summary>
        /// Enemy を生成して球面座標に配置する。
        /// </summary>
        /// <exception cref="InvalidOperationException">すでに初期化済みの場合。</exception>
        public void Initialize(IReadOnlyGridData gridData, IReadOnlyEnemyData enemyData, GameDifficultySettings difficultySettings)
        {
            if (_enemies != null)
                throw new InvalidOperationException("EnemyView is already initialized. Call Dispose() before re-initializing.");

            if (enemyPrefab == null)
                throw new InvalidOperationException("Enemy prefab is not assigned. Please assign it in the Inspector.");

            _enemyData = enemyData;
            _gridWidth = gridData.Width;
            _gridHeight = gridData.Height;
            _deltaU = 2.0f / _gridWidth;
            _deltaV = 1.0f / _gridHeight;
            _enemyPool = new EnemyPool(
                type: difficultySettings.IsTutorial ? EnemyType.Meteor : EnemyType.Alien, // ここで EnemyType を指定
                prefab: enemyPrefab,
                poolRoot: enemyPoolRoot,
                parent: enemyParent,
                maxSize: _enemyData.EnemiesCount);
            _enemies = new GameObject[_gridWidth, _gridHeight];
            _enemyIndices = new int2[_enemyData.EnemiesCount];
            _transformArray = new Transform[_enemyData.EnemiesCount];
            _enemyIndices3D = new NativeArray<int3>(_enemyData.EnemiesCount, Allocator.Persistent);
            _doRespawn = difficultySettings.IsEndless; // Endless モードでは Enemy を再生成する

            ReadOnlyMemory<(int x, int y, int z)> enemyPositions = _enemyData.EnemiesCoords;
            for (int i = 0; i < enemyPositions.Length; i++)
            {
                var (x, y, z) = enemyPositions.Span[i];
                SpawnEnemy(i, new Vector3Int(x, y, z));
            }
            
            _transformAccessArray = new TransformAccessArray(_transformArray);
            _enemyCts = new CancellationTokenSource();

#if UNITY_EDITOR
            Debug.Log($"[EnemyView] Initialized with {enemyPositions.Length} enemies.");
#endif
        }

        // ---------------------------------------------------------------
        // 破棄
        // ---------------------------------------------------------------

        /// <summary>
        /// すべての Enemy を破棄して内部状態をリセットする。
        /// </summary>
        public void Dispose()
        {
            if (_enemies == null)
                return;

            foreach (var enemy in _enemies)
            {
                if (enemy != null)
                    Destroy(enemy);
            }

            Array.Clear(_enemies, 0, _enemies.Length);
            Array.Clear(_enemyIndices, 0, _enemyIndices.Length);
            _enemyData.Clear();
        }

        // ---------------------------------------------------------------
        // 内部実装
        // ---------------------------------------------------------------

        /// <summary>
        /// インデックス <paramref name="enemyIndex"/> の Enemy を生成し、
        /// 3D グリッドインデックス <paramref name="enemyPosition"/> から計算したワールド座標に配置して返す。
        /// </summary>
        private void SpawnEnemy(int enemyIndex, Vector3Int enemyPosition)
        {
            if (_enemies == null || enemyIndex < 0 || enemyIndex >= _enemies.Length)
                throw new ArgumentOutOfRangeException(nameof(enemyIndex), "Invalid enemy index.");

            float depthRatio = (float)enemyPosition.z / IReadOnlyEnemyData.MaxEnemyDepth;

            // 半径（グリッド原点からの距離）を決定
            float radius = Mathf.Lerp(radiusMin, radiusMax, depthRatio);

            // BlockRotationJob.ComputeWorldPosition で 3D 座標を計算
            float3 worldPos = GridView.BlockRotationJob.ComputeWorldPosition(
                fx: enemyPosition.x,
                fy: enemyPosition.y,
                gridWidth: _gridWidth,
                delta_u: _deltaU,
                delta_v: _deltaV,
                angleOffset: 0.0f,
                radius: radius,
                boardOffset: boardOffset);

            GameObject instance = _enemyPool.Get();
            instance.transform.SetPositionAndRotation((Vector3)worldPos, Quaternion.LookRotation((Vector3)worldPos - Vector3.zero, Camera.main != null ? Camera.main.transform.up : Vector3.up));
            instance.transform.localScale = Vector3.one * Mathf.Lerp(scaleMin, scaleMax, depthRatio);
            instance.name = $"Enemy_{enemyIndex} (grid={enemyPosition} r={radius:F2})";
            _enemies[enemyPosition.x, enemyPosition.y] = instance;
            _enemyIndices[enemyIndex] = new int2(enemyPosition.x, enemyPosition.y);
            _transformArray[enemyIndex] = instance.transform;
            if (_transformAccessArray.isCreated)
            {
                _transformAccessArray[enemyIndex] = instance.transform;
            }
            if (_enemyIndices3D.IsCreated)
            {
                _enemyIndices3D[enemyIndex] = new int3(enemyPosition.x, enemyPosition.y, enemyPosition.z);
            }
#if UNITY_EDITOR
            Debug.Log($"[EnemyView] Spawned enemy {enemyIndex} at grid ({enemyPosition}), radius={radius:F2}, worldPos={worldPos}");
#endif
        }

        private void DespawnEnemy(int enemyIndex, TaskCompletionSource<bool> animTcs = null)
        {
            if (_enemies == null || enemyIndex < 0 || enemyIndex >= _enemies.Length || enemyIndex >= _enemyData.EnemiesCount)
                throw new ArgumentOutOfRangeException(nameof(enemyIndex), "Invalid enemy index.");

            int2 enemyGridIndex = _enemyIndices[enemyIndex];
            GameObject enemy = _enemies[enemyGridIndex.x, enemyGridIndex.y];
            if (enemy != null)
            {
                _enemyCts?.Cancel();
                _enemyCts?.Dispose();
                _enemyCts = new CancellationTokenSource();
                DestroyedEnemyAnimAsync(enemy.transform.position, animTcs, _enemyCts.Token).Forget();
                _enemyPool.Release(enemy);
                _enemies[enemyGridIndex.x, enemyGridIndex.y] = null;
                _enemyIndices[enemyIndex] = _enemyIndices[_enemyData.EnemiesCount - 1];
                _transformArray[enemyIndex] = _transformArray[_enemyData.EnemiesCount - 1];
                if (_transformAccessArray.isCreated)
                {
                    _transformAccessArray[enemyIndex] = _transformAccessArray[_enemyData.EnemiesCount - 1];
                }
                _enemyData.DeleteEnemy(enemyIndex);
#if UNITY_EDITOR
                Debug.Log($"[EnemyView] Despawned enemy {enemyIndex}.");
#endif
            }

            if (_doRespawn)
            {
                var (nx, ny, nz) = _enemyData.GenerateEnemy(_enemyData.EnemiesCount);
                SpawnEnemy(_enemyData.EnemiesCount - 1, new Vector3Int(nx, ny, nz));
            }
        }

        public async UniTask AttackedEnemy(Vector3 attackedCenterPosition, int radius, TaskCompletionSource<bool> tcs, CancellationToken ct)
        {
            if (ct.IsCancellationRequested)
                return;

            (float x, float y) gridCenter = TranslatePositionToGridCoord(attackedCenterPosition);
            Debug.Log($"[EnemyView] AttackedEnemy at world position {attackedCenterPosition}, grid center {gridCenter}, radius {radius}");
            await UniTask.Yield(ct);
            // Despawnの仕組み上、Indexの大きい方から行かないと破綻回避が面倒
            for (int i = _enemyIndices.Length - 1; i >= 0; i--)
            {
                if (i >= _enemyData.EnemiesCount) continue;
                var enemyCoord = _enemyIndices[i];
                if (Mathf.Pow(enemyCoord.x - gridCenter.x, 2f) + Mathf.Pow(enemyCoord.y - gridCenter.y, 2f) <= radius * radius)
                {
                    DespawnEnemy(i, tcs);
                    await UniTask.Yield(ct);
                }
            }
        }

        private (float x, float y) TranslatePositionToGridCoord(Vector3 position)
        {
            Vector3 localPos = position - boardOffset;

            float u = Mathf.Atan2(localPos.z, -localPos.x); // -π..π
            if (u < 0f) u += 2f * Mathf.PI; // Convert to 0..2π
            float v = Mathf.Atan2(localPos.z, -localPos.y); // -π..π
            if (v < 0f) v *= -1f; // Convert to 0..π

            float x = Mathf.Clamp((u / Mathf.PI) / _deltaU, 0, _gridWidth - 1);
            float y = Mathf.Clamp((v / Mathf.PI) / _deltaV, 0, _gridHeight - 1);

            return (x, y);
        }

        private async UniTaskVoid DestroyedEnemyAnimAsync(Vector3 enemyPosition, TaskCompletionSource<bool> tcs = null, CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested)
            {
                tcs?.TrySetCanceled();
                return;
            }
            if (tcs != null)
            {
                await tcs.Task;
            }
            ParticleSystem ash = Instantiate(enemyAshPrefab, enemyPosition, Quaternion.identity);
            ash.Play();
            float totalDuration = ash.main.duration + ash.main.startLifetime.constantMax;
            Destroy(ash.gameObject, totalDuration);
        }

        public void MoveEnemies(TaskCompletionSource<bool> tcs)
        {
            MoveEnemiesAsync(tcs).Forget();
        }

        public async UniTaskVoid MoveEnemiesAsync(TaskCompletionSource<bool> tcs)
        {
            const float duration = 1.0f;
            ReadOnlyMemory<(int x, int y, int z)> enemiesIndecies = _enemyData.EnemiesCoords;
            for (int i = 0; i < enemiesIndecies.Length; i++)
            {
                var (x, y, z) = enemiesIndecies.Span[i];
                _enemyIndices3D[i] = new int3(x, y, z);
            }
            float spentTime = 0;
            while (spentTime < duration)
            {
                if (_moveJobHandle != null)
                    _moveJobHandle.Complete();
                await UniTask.Yield(PlayerLoopTiming.PreLateUpdate);
                spentTime += Time.deltaTime;
                _moveJobHandle = new EnemyMoveJob{
                    activeEnemyCount = _enemyData.EnemiesCount,
                    moveSpeed = 1.0f,
                    deltaTime = spentTime,
                    enemyCoords = _enemyIndices3D,
                    gridWidth = _gridWidth,
                    deltaU = _deltaU,
                    deltaV = _deltaV,
                    depthRate = 1f / IReadOnlyEnemyData.MaxEnemyDepth,
                    radiusOffset = radiusMin,
                    cameraUp = Camera.main != null ? Camera.main.transform.up : Vector3.up,
                    minScale = scaleMin,
                    maxScale = scaleMax
                }.Schedule(_transformAccessArray);
            }
            tcs.SetResult(true);
        }

        private void Update()
        {
            if (!IsPlayablePhase?.Invoke() ?? true) return;
            if (!(_transformAccessArray.isCreated && _enemyIndices3D.IsCreated))   return;
            if (_moveJobHandle == null || _moveJobHandle.IsCompleted)
            {
                _moveJobHandle = new EnemyMoveJob{
                    activeEnemyCount = _enemyData.EnemiesCount,
                    moveSpeed = 1.0f,
                    deltaTime = 0f,
                    enemyCoords = _enemyIndices3D,
                    gridWidth = _gridWidth,
                    deltaU = _deltaU,
                    deltaV = _deltaV,
                    depthRate = 1f / IReadOnlyEnemyData.MaxEnemyDepth,
                    radiusOffset = radiusMin,
                    cameraUp = Camera.main != null ? Camera.main.transform.up : Vector3.up,
                    minScale = scaleMin,
                    maxScale = scaleMax
                }.Schedule(_transformAccessArray);
            }
        }

        private void LateUpdate()
        {
            if (_moveJobHandle != null && !_moveJobHandle.IsCompleted)
            {
                _moveJobHandle.Complete();
            }
        }

        private void OnDestroy()
        {
            _moveJobHandle.Complete();
            Dispose();
            _enemyCts?.Cancel();
            _enemyCts?.Dispose();
            _enemyPool?.Dispose();
            if (_transformAccessArray.isCreated)
                _transformAccessArray.Dispose();
            if (_enemyIndices3D.IsCreated)
                _enemyIndices3D.Dispose();
            OnDisposeAction?.Invoke();
        }
    }
}
