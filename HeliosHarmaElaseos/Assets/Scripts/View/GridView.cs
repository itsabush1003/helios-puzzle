using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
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
using UnityEngine.VFX;
using HeliosHarmaElaseos.Model;

namespace HeliosHarmaElaseos.View
{
    [DisallowMultipleComponent]
    public sealed class GridView : MonoBehaviour
    {
        // ---------------------------------------------------------------
        // 入れ子クラス：プール 1 つ分のロジックを集約
        // ラムダ式ではなく named instance method を delegate として渡すため、
        // クロージャによるヒープアロケートが発生しない。
        // ---------------------------------------------------------------
        private sealed class BlockObjectPool
        {
            private readonly ObjectPool<BlockView> _pool;
            private readonly BlockType  _type;
            private readonly GameObject _prefab;
            private readonly Transform  _poolRoot;
            private readonly Transform  _parent;
            public BlockObjectPool(
                BlockType  type,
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
                _pool = new ObjectPool<BlockView>(
                    createFunc:      Create,
                    actionOnGet:     OnGet,
                    actionOnRelease: OnRelease,
                    actionOnDestroy: OnPoolDestroy,
                    collectionCheck: true,
                    defaultCapacity: maxSize,
                    maxSize:         maxSize
                );
            }
            public BlockView Get()              => _pool.Get();
            public void Release(BlockView blockView)   => _pool.Release(blockView);
            public void Dispose()                => _pool.Dispose();
            public int CountAll                  => _pool.CountAll;
            public int CountActive               => _pool.CountActive;
            public int CountInactive             => _pool.CountInactive;
            // ---------- ObjectPool コールバック ----------
            private BlockView Create()
            {
                // Debug.Log($"[GridView.BlockObjectPool] Creating new visual for BlockType {_type}");
                if (_prefab == null)
                    throw new InvalidOperationException($"No prefab is configured for BlockType {_type}.");

                // GameObject go = UnityEngine.Object.Instantiate(_prefab, _poolRoot, false);
                GameObject go = _prefab != null
                    ? UnityEngine.Object.Instantiate(_prefab, _poolRoot, false)
                    : CreateFallbackPrimitive();
                var blockView = go.GetComponent<BlockView>();
                if (blockView == null)
                    throw new MissingComponentException($"Prefab '{_prefab.name}' requires a BlockView component.");

                go.name = "Visual";
                blockView.SetVisible(false);
                return blockView;
            }
            private void OnGet(BlockView blockView)
            {
                blockView.SetParent(_parent);
                blockView.SetVisible(true);
            }
            private void OnRelease(BlockView blockView)
            {
                blockView.SetParent(_poolRoot);
                blockView.ResetVisualState();
            }
            // Destroy は副作用のみなので static で問題なし
            private static void OnPoolDestroy(BlockView blockView) => UnityEngine.Object.Destroy(blockView.gameObject);
            private GameObject CreateFallbackPrimitive()
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.AddComponent<BlockView>();
                go.transform.SetParent(_poolRoot, false);
                return go;
            }
        }

        [BurstCompile]
        public struct BlockRotationJob : IJobParallelForTransform
        {
            // 各ブロックの論理インデックス (x, y)
            [ReadOnly] public NativeArray<int2> logicalIndices;

            // スクリーンドラッグ量を論理座標オフセットに変換した値
            [ReadOnly] public float logicalOffsetX;   // x方向（水平ラップアラウンド）
            [ReadOnly] public float logicalOffsetY;   // y方向（垂直ラップアラウンド）

            [ReadOnly] public int xIndex;
            [ReadOnly] public int yIndex;

            // グリッドサイズ
            [ReadOnly] public int   gridWidth;
            [ReadOnly] public int   gridHeight;

            // GetWorldPosition相当のパラメータ
            [ReadOnly] public float  delta_u;
            [ReadOnly] public float  delta_v;
            [ReadOnly] public float  angleOffset;
            [ReadOnly] public float  radius;
            [ReadOnly] public float3 boardOffset;

            // カメラ情報（向き計算用）
            [ReadOnly] public quaternion cameraRotation;

            public void Execute(int index, TransformAccess transform)
            {
                int2 logical = logicalIndices[index];
                if (!(logical.x == xIndex || logical.y == yIndex || xIndex * yIndex > 0 || (xIndex >= 0 && yIndex >= 0)))
                {
                    if (xIndex != (logical.x + gridWidth / 2) % gridWidth)
                    {
                        // 選択されていないブロックは回転させない
                        return;
                    }
                }

                float2 fxy = ComputeLogicalIndices(logical, logicalOffsetX, logicalOffsetY, gridWidth, gridHeight);

                float3 newPos = ComputeWorldPosition(fxy.x, fxy.y, gridWidth, delta_u, delta_v, angleOffset, radius, boardOffset);

                // forward = 球の中心（boardOffset）からブロックへの逆方向（ブロックは球外を向く）
                float3 fwd = math.normalize(math.mul(cameraRotation, newPos - boardOffset));
                // upはカメラのup方向を使う
                float3 up = math.mul(cameraRotation, new float3(0f, 1f, 0f));

                transform.position = math.mul(cameraRotation, newPos);
                transform.rotation = quaternion.LookRotation(fwd, up);
            }

            public static float2 ComputeLogicalIndices(int2 logical, float offsetX, float offsetY, int gridWidth, int gridHeight)
            {
                // 水平方向はラップアラウンド+Y軸オフセット、垂直方向はラップアラウンド
                float fx = ((logical.x + offsetX + math.floor((logical.y + offsetY) / (float)gridHeight) * gridWidth / 2) % gridWidth + gridWidth) % gridWidth;
                float fy = ((logical.y + offsetY) % gridHeight + gridHeight) % gridHeight;
                return new float2(fx, fy);
            }

            /// <summary>
            /// 論理座標 (fx, fy) からワールド座標を計算する。
            /// Burstコンパイル対象のJobからも、GridViewのメインスレッドからも呼び出せる。
            /// </summary>
            public static float3 ComputeWorldPosition(
                float fx, float fy,
                int gridWidth,
                float delta_u, float delta_v,
                float angleOffset, float radius, float3 boardOffset)
            {
                int isBack = math.select(0, 1, (int)fx >= gridWidth / 2);

                float u = ((fx + 0.5f) * delta_u + ((isBack * 2f + 1f) * angleOffset)) * math.PI;
                float v = ((fy + 0.5f) * delta_v + angleOffset) * math.PI;

                float cosU = math.cos(u);
                float sinU = math.sin(u);
                float cosV = math.cos(v);
                float sinV = math.sin(v);

                float coef = math.sqrt(1f - cosU * cosU * cosV * cosV);
                if (coef == 0f) coef = 1e-9f;

                return boardOffset + new float3(
                    -radius * cosU * sinV / coef,
                    -radius * sinU * cosV / coef,
                     radius * sinU * sinV / coef
                );
            }

            private static float RoundToNearest(float value)
            {
                return value >= 0f ? math.floor(value) : math.ceil(value);
            }
        }

        [Header("Block Prefab")]
        [SerializeField] private GameObject blockPrefab;

        [Header("Visual")]
        [SerializeField] private Renderer sunRenderer;

        [Header("Layout")]
        [SerializeField] private float cellSize = 1f;
        [SerializeField] private Vector3 boardOffset = default;

        [Header("Reference")]
        [SerializeField] private Transform sphereTransform;
        [SerializeField] private Transform gridRootTransform;
        [SerializeField] private Transform cameraTransform;

        [Header("Animation")]
        [SerializeField] private BlockTransitionTable transitionTable;

        [Header("Laser")]
        [SerializeField] private VisualEffect laserEnergyEffect;
        [SerializeField] private VisualEffect laserBodyEffect;
        [SerializeField, Min(1.0f)] private float laserAppearanceSeconds = 3.0f;

        [Header("Enemy")]
        [SerializeField] private EnemyView enemyView;

        private IReadOnlyGridData _grid;

        private const float _blockRadius = 0.99f;
        private const float _defaultAngleOffset = 4.5f / 180f;

        private static readonly ReadOnlyDictionary<int, float> _angleOffsetSpecialCaseMaster = new ReadOnlyDictionary<int, float>(new Dictionary<int, float>
        {
            {7, 4.25f / 180f},
            {11, 4.75f / 180f},
            {13, 5.5f / 180f},
            {14, 4.25f / 180f},
            {17, 5.0f / 180f}
        });

        // Lightweight pooling by block type to avoid frequent Instantiate/Destroy spikes.
        private readonly Dictionary<GameObject, BlockType> _visualTypeByObject = new();
        private BlockObjectPool _blockPool;

        // Tracks which visual object currently represents each board cell.
        private BlockView[,] _activeVisuals;
        private BlockType[,] _visualState;
        private float _angleOffset;
        private float _delta_u;
        private float _delta_v;
        private int _selectedGridX = -1;
        private int _selectedGridY = -1;
        private int _selectedLogicalX = -1;
        private int _selectedLogicalY = -1;
        private int _swipedAmount = 0;
        private int2 _rotateLogicalOffset;
        private Direction _swipingDirection = Direction.None;

        private Transform _poolRoot;
        private Transform[] _transforms;
        private TransformAccessArray _transformArray;
        private NativeArray<int2> _logicalIndices;   // 各ブロックの論理インデックス (x, y)
        private JobHandle _rotationJobHandle;
        private BlockView[] _shiftBlocksBuffer;
        private int _usableProcessorNum;

        // ドラッグ中に累積する論理座標オフセット（0〜gridWidth/Height の実数）
        private float _accumulatedOffsetX;
        private float _accumulatedOffsetY;
        private CancellationTokenSource _snapCts;
        private CancellationTokenSource _transCts;

        public event Action OnDisposeAction;
        public event Action<int, int, Direction, int> OnBlocksSwiped;

        private void Awake()
        {
            this.enabled = false;

            _usableProcessorNum = Math.Max(1, Environment.ProcessorCount - 1); // Leave one core free for the main thread

            _poolRoot = new GameObject("GridView_PoolRoot").transform;
            _poolRoot.SetParent(transform, false);
            _poolRoot.localPosition = Vector3.zero;
        }

        /// <summary>
        /// Explicit initialization pattern used by the controller layer.
        /// </summary>
        public void Initialize(IReadOnlyGridData grid)
        {
            if (this.enabled)
                return;

            if (grid == null)
                throw new ArgumentNullException(nameof(grid));

            if (sphereTransform == null)
                throw new InvalidOperationException("Sphere Transform must be assigned in the inspector.");
            
            if (gridRootTransform == null)
                throw new InvalidOperationException("Grid Root Transform must be assigned in the inspector.");
            
            if (cameraTransform == null)
                throw new InvalidOperationException("Camera Transform must be assigned in the inspector.");
#if UNITY_EDITOR
            Debug.Log($"[GridView] Initializing with grid size {grid.Width}x{grid.Height}");
#endif
            _grid = grid;
            _activeVisuals = new BlockView[grid.Height, grid.Width];
            _visualState = new BlockType[grid.Height, grid.Width];

            _angleOffset = _angleOffsetSpecialCaseMaster.TryGetValue(grid.Size, out var specialOffset)
                ? specialOffset
                : _defaultAngleOffset;
            _delta_u = (2f - 4 * _angleOffset) / (float)grid.Width;
            _delta_v = (1f - 2 * _angleOffset) / (float)grid.Height;
            _blockPool = new BlockObjectPool(
                type: BlockType.PhotoSphere,
                prefab: blockPrefab,
                poolRoot: _poolRoot,
                parent: transform,
                maxSize: grid.Length
            );

            BlockView.GridRoot = gridRootTransform;
            BlockView.CellHalfWidthDeg = _delta_u * 90f;  // セル幅 / 2
            BlockView.CellHalfHeightDeg = _delta_v * 90f; // セル高さ / 2
            BlockView.ThresholdForVisibility = Mathf.Cos((0.5f - _angleOffset) * Mathf.PI); // カメラの視野角の半分（ブロックがカメラの裏側に回り込む閾値）
            if (sunRenderer != null)
            {
                BlockView.PhotoSphereColor = Color.Lerp(sunRenderer.sharedMaterial.GetColor("Color_85C936A7"), sunRenderer.sharedMaterial.GetColor("Color_A488C782"), 0.25f) * sunRenderer.sharedMaterial.GetFloat("Vector1_89F39960");
                BlockView.SunspotColor = sunRenderer.sharedMaterial.GetColor("Color_ED9867B5") * sunRenderer.sharedMaterial.GetFloat("Vector1_89F39960");
            }

            _transforms = new Transform[grid.Width * grid.Height];
            // 各ブロックの論理インデックス (x, y) を構築する
            _logicalIndices = new NativeArray<int2>(grid.Width * grid.Height, Allocator.Persistent);

            RebuildVisualsFromModel(grid);
            
            _transformArray = new TransformAccessArray(_transforms);

            _accumulatedOffsetX = 0f;
            _accumulatedOffsetY = 0f;
            _rotateLogicalOffset = new int2(0, 0);
            _shiftBlocksBuffer = new BlockView[_grid.Width];

            this.enabled = true;
        }

        /// <summary>
        /// スクリーン上のドラッグ量 (ピクセル) を受け取り、ブロックを球面上で移動させる。
        /// 論理座標のオフセットに変換してJobに渡すことで、カメラ平面またぎの問題を回避する。
        /// </summary>
        /// <param name="screenDelta">フレーム単位のスクリーンドラッグ量（ピクセル）</param>
        /// <param name="sensitivity">論理座標オフセットへの変換係数</param>
        public void RotateBlocksAlongSphere(Vector2 screenDelta, float sensitivity = 0.01f)
        {
            if (!_transformArray.isCreated || !_logicalIndices.IsCreated)
                return;

            // JobHandleが残っている場合は先に完了させてから次のJobを積む
            _rotationJobHandle.Complete();

            // スクリーンデルタを論理座標オフセットに変換して累積
            // 水平方向：右ドラッグ → x方向のindexが増える（球が右に回る）
            // 垂直方向：上ドラッグ → y方向のindexが増える（球が上に回る）
            _accumulatedOffsetX += screenDelta.x * sensitivity;
            _accumulatedOffsetY += screenDelta.y * sensitivity;

            _rotationJobHandle = new BlockRotationJob
            {
                logicalIndices  = _logicalIndices,
                logicalOffsetX  = _accumulatedOffsetX,
                logicalOffsetY  = _accumulatedOffsetY,
                xIndex          = -1,
                yIndex          = -1,
                gridWidth       = _grid.Width,
                gridHeight      = _grid.Height,
                delta_u         = _delta_u,
                delta_v         = _delta_v,
                angleOffset     = _angleOffset,
                radius          = _blockRadius,
                boardOffset     = boardOffset,
                cameraRotation  = cameraTransform.rotation,
            }.Schedule(_transformArray);
        }

        /// <summary>
        /// ドラッグ終了時に累積オフセットをリセットする。
        /// ブロックのindexがずれた状態のまま論理座標を確定させる場合は、
        /// _logicalIndicesを更新してからリセットすること。
        /// </summary>
        public void ResetRotationOffset()
        {
            _rotationJobHandle.Complete();
            _accumulatedOffsetX = 0f;
            _accumulatedOffsetY = 0f;
        }

        /// <summary>
        /// ドラッグ終了時に呼ぶ。
        /// 累積オフセットの整数部を _logicalIndices に焼き込み、
        /// 端数をスナップアニメーションでゼロに戻す。
        /// 多重呼び出し時は前回のアニメーションをキャンセルして即コミットする。
        /// </summary>
        public (float remainX, float remainY) CommitRotationOffset()
        {
            _rotationJobHandle.Complete();

            // 実行中のスナップアニメーションがあればキャンセル
            _snapCts?.Cancel();
            _snapCts?.Dispose();
            _snapCts = new CancellationTokenSource();

            // 整数シフトを _logicalIndices に焼き込む
            int shiftX = Mathf.RoundToInt(_accumulatedOffsetX);
            int shiftY = Mathf.RoundToInt(_accumulatedOffsetY);

            for (int i = 0; i < _logicalIndices.Length; i++)
            {
                int2 idx = _logicalIndices[i];
                if ((_swipingDirection.IsVertical() && idx.x != _selectedLogicalX && idx.x != _selectedLogicalX + _grid.Width / 2) || (_swipingDirection.IsHorizontal() && idx.y != _selectedLogicalY)) continue;
                float2 idxf = BlockRotationJob.ComputeLogicalIndices(idx, shiftX, shiftY, _grid.Width, _grid.Height);
                idx.x = Mathf.RoundToInt(idxf.x);
                idx.y = Mathf.RoundToInt(idxf.y);
                _logicalIndices[i] = idx;
            }

            // 端数だけを残してアニメーション開始
            _accumulatedOffsetX -= shiftX;
            _accumulatedOffsetY -= shiftY;
            var (remainX, remainY) = (_accumulatedOffsetX, _accumulatedOffsetY);
            if (_swipingDirection.IsHorizontal())
            {
                _swipedAmount = shiftX;
            }
            else if (_swipingDirection.IsVertical())
            {
                _swipedAmount = shiftY;
            }
            else
            {
                _swipedAmount = 0;
                _rotateLogicalOffset += new int2(shiftX, shiftY);
                Debug.Log($"[GridView] Committed rotation offset: shift=({shiftX}, {shiftY}), new logical offset={_rotateLogicalOffset}");
            }

            SnapToZeroAsync(_snapCts.Token, _swipingDirection.IsVertical() ? _selectedLogicalX : -1, _swipingDirection.IsHorizontal() ? _selectedLogicalY : -1).Forget();
            return (remainX, remainY);
        }

        private async UniTaskVoid SnapToZeroAsync(CancellationToken ct, int xIndex = -1, int yIndex = -1)
        {
            const float snapDuration = 0.12f;
            float elapsed = 0f;
            float startX = _accumulatedOffsetX;
            float startY = _accumulatedOffsetY;

            while (elapsed < snapDuration)
            {
                // キャンセルされたら端数をゼロにして終了
                if (ct.IsCancellationRequested)
                {
                    _accumulatedOffsetX = 0f;
                    _accumulatedOffsetY = 0f;
                    return;
                }

                // PlayerLoop上のUpdate後（LateUpdate前）に再開する
                await UniTask.Yield(PlayerLoopTiming.PreLateUpdate, ct);

                elapsed += Time.deltaTime;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / snapDuration));

                _accumulatedOffsetX = Mathf.Lerp(startX, 0f, t);
                _accumulatedOffsetY = Mathf.Lerp(startY, 0f, t);

                // 毎フレームJobを走らせる
                _rotationJobHandle.Complete();
                _rotationJobHandle = new BlockRotationJob
                {
                    logicalIndices = _logicalIndices,
                    logicalOffsetX = _accumulatedOffsetX,
                    logicalOffsetY = _accumulatedOffsetY,
                    xIndex         = xIndex,
                    yIndex         = yIndex,
                    gridWidth      = _grid.Width,
                    gridHeight     = _grid.Height,
                    delta_u        = _delta_u,
                    delta_v        = _delta_v,
                    angleOffset    = _angleOffset,
                    radius         = _blockRadius,
                    boardOffset    = boardOffset,
                    cameraRotation = cameraTransform.rotation,
                }.Schedule(_transformArray);
            }

            // 完全にゼロに揃える
            _accumulatedOffsetX = 0f;
            _accumulatedOffsetY = 0f;
            _rotationJobHandle.Complete();
        }

        private void ShiftBlockVisualHorizontal(int shiftX)
        {
            shiftX = (shiftX + _grid.Width) % _grid.Width;
            var visualSpan = MemoryMarshal.CreateSpan(ref _activeVisuals[_selectedGridY, 0], _grid.Width);
            visualSpan.Reverse();
            visualSpan.Slice(0, shiftX).Reverse();
            visualSpan.Slice(shiftX).Reverse();
            var typeSpan = MemoryMarshal.CreateSpan(ref _visualState[_selectedGridY, 0], _grid.Width);
            typeSpan.Reverse();
            typeSpan.Slice(0, shiftX).Reverse();
            typeSpan.Slice(shiftX).Reverse();
        }

        private void ShiftBlockVisualVertical(int shiftY)
        {
            shiftY = (shiftY + _grid.Width) % _grid.Width;
            int oppositeGridX = (_selectedGridX + _grid.Width / 2) % _grid.Width;
            Array.Clear(_shiftBlocksBuffer, 0, _shiftBlocksBuffer.Length);
            Span<BlockType> typeSpan = stackalloc BlockType[_grid.Width];
            for (int i = 0; i < _grid.Height; i++)
            {
                _shiftBlocksBuffer[i] = _activeVisuals[i, _selectedGridX];
                _shiftBlocksBuffer[i + _grid.Height] = _activeVisuals[i, oppositeGridX];
                typeSpan[i] = _visualState[i, _selectedGridX];
                typeSpan[i + _grid.Height] = _visualState[i, oppositeGridX];
            }
            for (int i = 0; i < _grid.Width; i++)
            {
                int srcIndex = (i - shiftY + _grid.Width) % _grid.Width;
                BlockType t = typeSpan[srcIndex];
                if (i < _grid.Height)
                {
                    _activeVisuals[i, _selectedGridX] = _shiftBlocksBuffer[srcIndex];
                    _visualState[i, _selectedGridX] = t;
                }
                else
                {
                    _activeVisuals[i - _grid.Height, oppositeGridX] = _shiftBlocksBuffer[srcIndex];
                    _visualState[i - _grid.Height, oppositeGridX] = t;
                }
            }
        }

        public void SetBlockSelected(Vector3 blockPosition, bool isSelected)
        {
            if (_activeVisuals == null) return;
            (_selectedLogicalX, _selectedLogicalY) = GetGridCoordFromPosition(cameraTransform.InverseTransformPoint(blockPosition));
            float2 gridCoord = BlockRotationJob.ComputeLogicalIndices(-_rotateLogicalOffset, _selectedLogicalX, _selectedLogicalY, _grid.Width, _grid.Height);
            _selectedGridX = Mathf.RoundToInt(gridCoord.x);
            _selectedGridY = Mathf.RoundToInt(gridCoord.y);
            Debug.Log($"[GridView] logical offset is {_rotateLogicalOffset}, grid position is ({_selectedGridX}, {_selectedGridY}).");
            if (!_activeVisuals.TryGetValue((_selectedGridX, _selectedGridY), out var blockView)) return;
            blockView.SetSelected(isSelected);
            SetSelectedBlocksOnLine(Direction.Up, isSelected);
            SetSelectedBlocksOnLine(Direction.Right, isSelected);
        }

        private void SetSelectedBlocksOnLine(Direction direction, bool isSelected)
        {
            foreach (var blockView in GetBlocksOnLine(direction))
            {
                blockView.SetSelected(isSelected);
            }
        }

        private IEnumerable<BlockView> GetBlocksOnLine(Direction direction, bool excludeSelectedBlock = true)
        {
            switch (direction)
            {
                case Direction.Right:
                case Direction.Left:
                    for (int x = 0; x < _grid.Width; x++)
                    {
                        if (excludeSelectedBlock && x == _selectedGridX) continue; // Skip the selected block itself
                        if (!_activeVisuals.TryGetValue((x, _selectedGridY), out var blockView)) continue;
                        yield return blockView;
                    }
                    break;
                case Direction.Up:
                case Direction.Down:
                    for (int y = 0; y < _grid.Height; y++)
                    {
                        if (excludeSelectedBlock && y == _selectedGridY) continue; // Skip the selected block itself
                        if (!_activeVisuals.TryGetValue((_selectedGridX, y), out var blockView)) continue;
                        yield return blockView;
                    }
                    break;
                case Direction.None:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(direction), "Invalid direction for selecting blocks");
            }
        }

        /// <summary>
        /// Starts the swiping operation for the selected block in the specified direction.
        /// </summary>
        /// <param name="direction"></param>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public void StartBlockSwiping(Direction direction)
        {
            BlockView selectedOppositeBlock;
            // 指定された方向に沿ってブロックをスワイプする操作を開始するタイミングで、
            // 選択されなかった方向の行または列のブロックのハイライトを解除する。
            switch (direction)
            {
                case Direction.Right:
                case Direction.Left:
                    SetSelectedBlocksOnLine(Direction.Up, false);
                    // 選択されたブロックの丁度反対側にあるブロックのハイライトも消えてしまうので、これを消えないようにする。
                    if (_activeVisuals.TryGetValue(((_selectedGridX + _grid.Width / 2) % _grid.Width, _selectedGridY), out selectedOppositeBlock))
                    {
                        selectedOppositeBlock.SetSelected(true);
                    }
                    break;
                case Direction.Up:
                case Direction.Down:
                    SetSelectedBlocksOnLine(Direction.Right, false);
                    if (_activeVisuals.TryGetValue(((_selectedGridX + _grid.Width / 2) % _grid.Width, _selectedGridY), out selectedOppositeBlock))
                    {
                        selectedOppositeBlock.SetSelected(true);
                    }
                    break;
                case Direction.None:
                    SetSelectedBlocksOnLine(Direction.Right, false);
                    SetSelectedBlocksOnLine(Direction.Up, false);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(direction), "Invalid direction for sliding blocks");
            }
            _swipingDirection = direction;
        }

        /// <summary>
        /// Handles the swiping of blocks along the specified direction based on the swipe amount.
        /// </summary>
        /// <param name="direction"></param>
        /// <param name="swipeAmount"></param>
        /// <param name="sensitivity"></param>
        public void HandleBlockSwipeing(Direction direction, Vector2 swipeAmount, float sensitivity = 0.01f)
        {
            if (_swipingDirection == Direction.None || direction == Direction.None)
                return;

            _rotationJobHandle.Complete();

            if (_swipingDirection.IsHorizontal())
            {
                _accumulatedOffsetX += swipeAmount.x * sensitivity;
            }
            else if (_swipingDirection.IsVertical())
            {
                _accumulatedOffsetY += swipeAmount.y * sensitivity;
            }

            _rotationJobHandle = new BlockRotationJob
            {
                logicalIndices  = _logicalIndices,
                logicalOffsetX  = _accumulatedOffsetX,
                logicalOffsetY  = _accumulatedOffsetY,
                xIndex          = _swipingDirection.IsVertical() ? _selectedLogicalX : -1,
                yIndex          = _swipingDirection.IsHorizontal() ? _selectedLogicalY : -1,
                gridWidth       = _grid.Width,
                gridHeight      = _grid.Height,
                delta_u         = _delta_u,
                delta_v         = _delta_v,
                angleOffset     = _angleOffset,
                radius          = _blockRadius,
                boardOffset     = boardOffset,
                cameraRotation  = cameraTransform.rotation,
            }.Schedule(_transformArray);
        }

        public int EndBlockSwiping()
        {
            int amount = _swipedAmount;
            SetSelectedBlocksOnLine(_swipingDirection, false);
            if (_swipingDirection.IsHorizontal()) ShiftBlockVisualHorizontal(_swipedAmount);
            else if (_swipingDirection.IsVertical()) ShiftBlockVisualVertical(_swipedAmount);
            if (_swipingDirection != Direction.None || _swipedAmount != 0)
                OnBlocksSwiped?.Invoke(_selectedGridX, _selectedGridY, _swipingDirection, _swipedAmount);
            _swipingDirection = Direction.None;
            _selectedLogicalX = -1;
            _selectedLogicalY = -1;
            _selectedGridX = -1;
            _selectedGridY = -1;
            _swipedAmount = 0;
            return amount;
        }

        public void AnimateMatchedBlocks(BlockType type, ReadOnlyMemory<(int x, int y)> blockPositions, (float x, float y) centerCoord, TaskCompletionSource<bool> tcs)
        {
            if (!type.CanClear())
            {
                tcs.SetCanceled();
                return;
            }
            float2 fixedCenter = BlockRotationJob.ComputeLogicalIndices(_rotateLogicalOffset, centerCoord.x, centerCoord.y, _grid.Width, _grid.Height);
            float3 localPosition = BlockRotationJob.ComputeWorldPosition(fixedCenter.x, fixedCenter.y, _grid.Width, _delta_u, _delta_v, _angleOffset, _blockRadius, boardOffset);
            Vector3 worldPosition = cameraTransform.TransformPoint(localPosition);
            Debug.Log($"[GridView] Animating matched blocks of type {type} at world position {worldPosition}, logical center {fixedCenter}, raw center {centerCoord}");
            switch (type)
            {
                case BlockType.Sunspot:
                    AnimateMatchedSunspotBlocks(blockPositions, worldPosition, tcs).Forget();
                    break;
                default:
                    tcs.SetCanceled();
                    return;
            }
        }

        private async UniTask AnimateMatchedSunspotBlocks(ReadOnlyMemory<(int x, int y)> blockPositions, Vector3 laserPosition, TaskCompletionSource<bool> tcs)
        {
            BlockTransitionData transitionData = transitionTable.GetTransitionOrDefault(BlockType.Sunspot, BlockType.Empty);
            HashSet<int> uniqueRows = new HashSet<int>(blockPositions.Length);
            HashSet<int> uniqueColumns = new HashSet<int>(blockPositions.Length);
            for (int i = 0; i < blockPositions.Length; i++)
            {
                var (x, y) = blockPositions.Span[i];
                uniqueRows.Add(y);
                if (x >= _grid.Width / 2)
                {
                    x = (x + _grid.Width / 2) % _grid.Width;
                }
                uniqueColumns.Add(x);
            }
            Vector2 chargeScale = new Vector2(
                Mathf.Max(1f, uniqueColumns.Count),
                Mathf.Max(1f, uniqueRows.Count)
            );
            Debug.Log($"[GridView] Animating matched sunspot blocks with laser at {laserPosition}, transition duration {transitionData.duration}s");
            try
            {
                await UniTask.WhenAll(
                    ApplyVisualChangesAsync(blockPositions),
                    DelayAsync(transitionData.duration / 4, async (CancellationToken ct) => await AnimateLaserCharge(laserPosition, chargeScale, ct), _transCts.Token)
                );

                await AnimateLaserFire(laserPosition, _transCts.Token);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GridView] Animation of matched sunspot blocks was canceled or failed: {ex.Message}");
                tcs.TrySetCanceled();
                return;
            }
            tcs.TrySetResult(true);
        }

        private async UniTask AnimateLaserCharge(Vector3 position, Vector2 scale, CancellationToken ct)
        {
            const string triggerName = "OnCharge";
            laserEnergyEffect.SetVector3("CenterPosition", position * 0.8f);
            laserEnergyEffect.SetVector3("TargetDirection", position * 2f);
            laserEnergyEffect.SetFloat("CircleMaxScaleX", scale.x);
            laserEnergyEffect.SetFloat("CircleMaxScaleY", scale.y);
            laserEnergyEffect.SetVector3("CameraUp", cameraTransform.up);
            laserEnergyEffect.SendEvent(triggerName);
            await UniTask.NextFrame(ct);
            await UniTask.WaitUntil(() => !laserEnergyEffect.HasAnySystemAwake(), cancellationToken: ct);
        }

        private async UniTask AnimateLaserFire(Vector3 position, CancellationToken ct)
        {
            const string triggerName = "OnFire";
            const float laserEnd = 10.0f;
            const int laserRadius = 3;
            laserBodyEffect.SetFloat("LaserLifetime", laserAppearanceSeconds);
            laserBodyEffect.SetFloat("LaserScaleSideDirection", laserRadius);
            laserBodyEffect.SetVector3("LaserSrcPosition", position * 0.9f);
            laserBodyEffect.SetVector3("LaserDstPosition", position * laserEnd);
            laserBodyEffect.SendEvent(triggerName);
            await UniTask.NextFrame(ct);
            float spentTime = 0;
            while (spentTime < laserAppearanceSeconds / 2)
            {
                if (ct.IsCancellationRequested)
                {
                    laserBodyEffect.SendEvent("OnStop");
                    return;
                }
                spentTime += Time.deltaTime;
                await UniTask.Yield(ct);
            }
            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>(false);
            await enemyView.AttackedEnemy(position, laserRadius, tcs, ct);
            while (laserBodyEffect.HasAnySystemAwake())
            {
                if (ct.IsCancellationRequested)
                {
                    laserBodyEffect.SendEvent("OnStop");
                    tcs.TrySetCanceled();
                    return;
                }
                await UniTask.Yield(ct);
            }
            tcs.TrySetResult(true);
        }

        private async UniTask DelayAsync(float delaySec, Func<CancellationToken, UniTask> asyncFunc, CancellationToken ct)
        {
            await UniTask.Delay(Mathf.RoundToInt(delaySec * 1000f), cancellationToken: ct);
            await asyncFunc.Invoke(ct);
        }

        private void RebuildVisualsFromModel(IReadOnlyGridData grid)
        {
            // Return all currently active visuals to the pool before rebuilding.
            foreach (var visual in _activeVisuals)
            {
                ReleaseVisual(visual);
            }

            Array.Clear(_activeVisuals, 0, _activeVisuals.Length);
            Array.Clear(_visualState, 0, _visualState.Length);
#if UNITY_EDITOR
            Debug.Log($"[GridView] Rebuilding visuals from model for grid size {grid.Width}x{grid.Height}");
#endif

            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    var type = grid.GetBlock(x, y);
                    var visual = GetOrCreateVisual(type, x, y);
                    visual.SetScale(cellSize);
                    _activeVisuals[y, x] = visual;
                    _visualState[y, x] = type;
                    _transforms[y * grid.Width + x] = visual.transform;
                    _logicalIndices[y * grid.Width + x] = new int2(x, y);
                }
            }
        }

        private void CheckVisualsFromModel(IReadOnlyGridData grid)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    var type = grid.GetBlock(x, y);
                    if (_visualState[y, x] != type)
                    {
                        Debug.LogWarning($"[GridView] Visual state mismatch at ({x}, {y}): expected {type}, found {_visualState[y, x]}");
                    }
                }
            }
        }

        public void ApplyVisualChanges(ReadOnlyMemory<(int x, int y)> changedPositions, TaskCompletionSource<bool> tcs)
        {
            ApplyVisualChangesAsync(changedPositions, tcs).Forget();
        }

        private async UniTask ApplyVisualChangesAsync(ReadOnlyMemory<(int x, int y)> changedPositions, TaskCompletionSource<bool> tcs = null)
        {
            UniTask[] tasks = new UniTask[changedPositions.Length];
            _transCts?.Cancel();
            _transCts?.Dispose();
            _transCts = new CancellationTokenSource();

            Debug.Log($"[GridView] Applying visual changes for {changedPositions.Length} changed positions.");
            for (int i = 0; i < changedPositions.Length; i++)
            {
                var position = changedPositions.Span[i];
                var (x, y) = position;
                var targetType = _grid.GetBlock(x, y);
                var previousType = _visualState.TryGetValue(position, out var cachedType)
                    ? cachedType
                    : BlockType.Empty;
                Debug.Log($"[GridView] Position ({x}, {y}): previous type = {previousType}, target type = {targetType}");

                if (previousType == targetType) continue;
                if (!transitionTable.TryGetTransition(previousType, targetType, out var transitionData)) continue;
                tasks[i] = transitionData.PlayTransitionAnimAsync(_activeVisuals[y, x], _transCts.Token, null);
                _visualState[y, x] = targetType;
                _visualTypeByObject[_activeVisuals[y, x].gameObject] = targetType;
            }

            await UniTask.WhenAll(tasks);
            Debug.Log($"[GridView] Visual changes applied.");
            CheckVisualsFromModel(_grid);
            tcs?.SetResult(true);
        }

        private BlockView GetOrCreateVisual(BlockType type, int x, int y)
        {
            var blockView = _blockPool.Get();
            var worldPosition = GetWorldPosition(x, y);
            blockView.Configure(type);
            blockView.SetTransform(
                worldPosition,
                Quaternion.LookRotation(-transform.position + worldPosition, Vector3.up),
                cellSize);
            _visualTypeByObject[blockView.gameObject] = type;
            blockView.name += $"_{x}_{y}";
            return blockView;
        }

        private void ReleaseVisual(BlockView visual)
        {
            if (visual == null)
                return;

            if (!_visualTypeByObject.TryGetValue(visual.gameObject, out var type))
            {
                type = BlockType.Empty;
            }

            var blockView = visual;
            blockView.SetParent(_poolRoot);
            blockView.ResetVisualState();

            _blockPool.Release(visual);
            _visualTypeByObject.Remove(visual.gameObject);
        }

        private Vector3 GetWorldPosition(int x, int y)
        {
            return GetWorldPosition((float)x, (float)y);
        }

        private Vector3 GetWorldPosition(float x, float y)
        {
            float3 pos = BlockRotationJob.ComputeWorldPosition(
                fx: x, fy: y,
                gridWidth: _grid.Width,
                delta_u: _delta_u, delta_v: _delta_v,
                angleOffset: _angleOffset,
                radius: _blockRadius,
                boardOffset: boardOffset);
            return pos;
        }

        private (int x, int y) GetGridCoordFromPosition(Vector3 position)
        {
            Vector3 localPos = position - boardOffset;

            float u = Mathf.Atan2(localPos.z, -localPos.x); // -π..π
            if (u < 0f) u += 2f * Mathf.PI; // Convert to 0..2π
            float v = Mathf.Atan2(localPos.z, -localPos.y); // -π..π
            if (v < 0f) v *= -1f; // Convert to 0..π

            int x = Mathf.Clamp(Mathf.FloorToInt((u / Mathf.PI - _angleOffset * (u > Mathf.PI ? 3 : 1)) / _delta_u), 0, _grid.Width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((v / Mathf.PI - _angleOffset) / _delta_v), 0, _grid.Height - 1);

            Debug.Log($"[GridView] World position {position} maps to surface of sphere {u}, {v}, and grid coordinates ({x}, {y})");

            return (x, y);
        }

        private void LateUpdate()
        {
            if (_rotationJobHandle != null && !_rotationJobHandle.IsCompleted)
            {
                _rotationJobHandle.Complete();
            }
        }

        private void OnDestroy()
        {
            _snapCts?.Cancel();
            _snapCts?.Dispose();
            _transCts?.Cancel();
            _transCts?.Dispose();

            _rotationJobHandle.Complete();
            if (_transformArray.isCreated)
            {
                _transformArray.Dispose();
            }
            if (_logicalIndices.IsCreated)
            {
                _logicalIndices.Dispose();
            }

            _blockPool.Dispose();

            OnDisposeAction?.Invoke();
        }
    }

    public static class Extension2DArray
    {
        public static bool TryGetValue<T>(this T[,] array, (int x, int y) pos, out T value)
        {
            value = default(T);

            if ((uint)pos.y >= (uint)array.GetLength(0))
                return false;
            if ((uint)pos.x >= (uint)array.GetLength(1))
                return false;
            
            value = array[pos.y, pos.x];
            return true;
        }
    }

    public static class ExtensionVector3
    {
        public static Vector3 Divide(this Vector3 divided, Vector3 divisor)
        {
            return new Vector3(
                divisor.x != 0f ? divided.x / divisor.x : 0f,
                divisor.y != 0f ? divided.y / divisor.y : 0f,
                divisor.z != 0f ? divided.z / divisor.z : 0f
            );
        }
    }
}