using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using HeliosHarmaElaseos.Model;
using HeliosHarmaElaseos.View;

namespace HeliosHarmaElaseos.Controller
{
    [DisallowMultipleComponent]
    public sealed class PlayerInputController : MonoBehaviour
    {

        private enum PointerPhase
        {
            None,
            Began,
            Moved,
            Stationary,
            Ended,
            Canceled
        }

        [Header("References")]
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private Transform boardSurface;
        [SerializeField] private Collider boardCollider;
        [SerializeField] private GridView gridView;

        [Header("Input")]
        [SerializeField, Min(0.01f)] private float longPressDuration = 0.5f;
        [SerializeField, Min(1f)] private float dragThresholdPixels = 12f;
        [SerializeField, Min(0.01f)] private float cameraRotationSensitivity = 0.1f;
        [SerializeField, Min(0.01f)] private float sphereRotationSensitivity = 0.2f;
        [SerializeField, Min(0.01f)] private float blockSwipeSensitivity = 0.05f;
        [SerializeField, Range(0.01f, 1.0f)] private float rotation2BlockSensitivityRatio = 0.1f;
        [SerializeField] private LayerMask raycastMask = -1;

        private TurnManager _turnManager;
        private GridData _gridModel;

        private PointerPhase _pointerPhase = PointerPhase.None;
        private Vector3 _selectedPositionOnSphere;
        private Vector2 _pressPosition;
        private Vector2 _dragPosition;
        private float _pressStartTime;
        private bool _beganOnBlock;
        private bool _isBlockManipulationActive;
        private bool _isSphereRotationActive;
        private bool _swipeConsumedThisGesture;
        private CancellationTokenSource _snapCts = new CancellationTokenSource();

        private void Awake()
        {
            if (_turnManager == null || _gridModel == null || gridView == null)
            {
                this.enabled = false; // Disable until a grid is registered
            }
        }

        private void Update()
        {
            if (!CanProcessInput())
            {
                if (_pointerPhase != PointerPhase.None)
                {
                    ResetGesture();
                }

                return;
            }

            if (!TryReadPrimaryPointer(out Vector2 screenPosition, out PointerPhase phase))
            {
                return;
            }

            switch (phase)
            {
                case PointerPhase.Began:
                    BeginGesture(screenPosition);
                    break;

                case PointerPhase.Moved:
                case PointerPhase.Stationary:
                    UpdateGesture(screenPosition);
                    break;

                case PointerPhase.Ended:
                case PointerPhase.Canceled:
                    EndGesture();
                    break;
            }
        }

        private bool CanProcessInput()
        {
            return _turnManager != null &&
                   _turnManager.IsPlayablePhase();
        }

        private void BeginGesture(Vector2 screenPosition)
        {
            _pointerPhase = PointerPhase.Began;
            _pressPosition = screenPosition;
            _dragPosition = screenPosition;
            _pressStartTime = Time.time;
            _isBlockManipulationActive = false;
            _isSphereRotationActive = false;
            _swipeConsumedThisGesture = false;

            // First, resolve which block the player touched.
            // This is the bridge from screen-space input to the model grid.
            _beganOnBlock = TryGetSurfacePositionFromScreenPoint(screenPosition, out _selectedPositionOnSphere);
        }

        private void UpdateGesture(Vector2 screenPosition)
        {
            if (_pointerPhase == PointerPhase.None)
            {
                return;
            }

            if (_pointerPhase == PointerPhase.Began)
            {
                _pointerPhase = PointerPhase.Moved;
            }

            // Default behavior: camera rotation.
            // If the player keeps holding long enough over a valid block,
            // we transition into block manipulation mode.
            if (_isBlockManipulationActive)
            {
                HandleBlockManipulation(screenPosition);
                return;
            }

            Vector2 delta = screenPosition - _dragPosition;

            if (_isSphereRotationActive)
            {
                ApplySphereRotation(delta);
                _dragPosition = screenPosition;
                return;
            }

            if (delta.sqrMagnitude < dragThresholdPixels * dragThresholdPixels)
            {
                if (Time.time - _pressStartTime >= longPressDuration && _beganOnBlock)
                {
                    EnterBlockManipulationMode();
                }

                return;
            }

            // Before the long-press threshold, the gesture behaves like camera rotation.
            if (Time.time - _pressStartTime < longPressDuration)
            {
                // _dragPositionがboardSurface上ならApplySphereRotationを呼ぶ、そうでなければApplyCameraRotationを呼ぶ
                if (boardSurface != null && _beganOnBlock)
                {
                    ApplySphereRotation(delta);
                    _isSphereRotationActive = true;
                }
                else
                {
                    ApplyCameraRotation(delta);
                }
                _dragPosition = screenPosition;
                return;
            }

            // Once the threshold is reached, the same gesture becomes block manipulation.
            if (_beganOnBlock)
            {
                EnterBlockManipulationMode();
                HandleBlockManipulation(screenPosition);
            }
            else
            {
                ApplyCameraRotation(delta);
            }

            _dragPosition = screenPosition;
        }

        private void EndGesture()
        {
            var (remainX, remainY) = gridView?.CommitRotationOffset() ?? (0f, 0f);
            Vector2 snapDelta = new Vector2(-remainX / rotation2BlockSensitivityRatio, -remainY / rotation2BlockSensitivityRatio);
            _snapCts.Cancel();
            _snapCts.Dispose();
            _snapCts = new CancellationTokenSource();
            if (_isBlockManipulationActive)
            {
                gridView?.SetBlockSelected(_selectedPositionOnSphere, false);
                int swipedAmount = gridView?.EndBlockSwiping() ?? 0;
                if (swipedAmount != 0)
                {
                    _turnManager?.EndPlayerPhase();
                }
            }
            else if (_isSphereRotationActive)
            {
                SnapSphereAsync(snapDelta, _snapCts.Token).Forget();
            }
            else
            {
                SnapCameraAsync(snapDelta, _snapCts.Token).Forget();
            }
            _pointerPhase = PointerPhase.None;
            _isBlockManipulationActive = false;
            _isSphereRotationActive = false;
            _swipeConsumedThisGesture = false;
            _beganOnBlock = false;
        }

        private void ResetGesture()
        {
            gridView?.ResetRotationOffset();
            if (_isBlockManipulationActive)
            {
                gridView?.SetBlockSelected(_selectedPositionOnSphere, false);
                gridView?.EndBlockSwiping();
            }
            _pointerPhase = PointerPhase.None;
            _isBlockManipulationActive = false;
            _isSphereRotationActive = false;
            _swipeConsumedThisGesture = false;
            _beganOnBlock = false;
        }

        private void EnterBlockManipulationMode()
        {
            if (_isBlockManipulationActive)
            {
                return;
            }

            _isBlockManipulationActive = true;
            _swipeConsumedThisGesture = false;
            _dragPosition = _pressPosition;
            gridView?.SetBlockSelected(_selectedPositionOnSphere, true);
        }

        private void HandleBlockManipulation(Vector2 screenPosition)
        {
            Vector2 delta = screenPosition - _dragPosition;

            if (delta.sqrMagnitude < dragThresholdPixels * dragThresholdPixels)
            {
                return;
            }

            Direction direction = GetSwipeDirection(delta);
            if (direction == Direction.None)
            {
                _dragPosition = screenPosition;
                return;
            }

            // Only trigger one move per gesture to keep the interaction predictable.
            if (_swipeConsumedThisGesture)
            {
                gridView?.HandleBlockSwipeing(direction, delta, blockSwipeSensitivity);
                _dragPosition = screenPosition;
                return;
            }

            _swipeConsumedThisGesture = true;
            gridView?.StartBlockSwiping(direction);

            _dragPosition = screenPosition;
        }

        private void ApplySphereRotation(Vector2 deltaPixels)
        {
            if (boardSurface == null)
            {
                return;
            }

            float yaw = deltaPixels.x * sphereRotationSensitivity;
            float pitch = -deltaPixels.y * sphereRotationSensitivity;

            boardSurface.rotation = cameraPivot.rotation * Quaternion.Euler(pitch, yaw, 0f) * Quaternion.Inverse(cameraPivot.rotation) * boardSurface.rotation;

            // スクリーンデルタをGridViewに渡す（GridView側で論理座標オフセットに変換する）
            gridView?.RotateBlocksAlongSphere(deltaPixels * sphereRotationSensitivity, rotation2BlockSensitivityRatio);
        }

        private void ApplyCameraRotation(Vector2 deltaPixels)
        {
            if (cameraPivot == null)
            {
                return;
            }

            float yaw = -deltaPixels.x * cameraRotationSensitivity;
            float pitch = deltaPixels.y * cameraRotationSensitivity;

            // スクリーンデルタをGridViewに渡す（GridView側で論理座標オフセットに変換する）
            gridView?.RotateBlocksAlongSphere(deltaPixels * cameraRotationSensitivity, rotation2BlockSensitivityRatio);
            cameraPivot.rotation *= Quaternion.Euler(pitch, yaw, 0f);
        }

        private async UniTaskVoid SnapSphereAsync(Vector2 totalDelta, CancellationToken ct)
        {
            const float snapDuration = 0.12f;  // GridView側と揃える
            float elapsed = 0f;
            Quaternion startRot = boardSurface.rotation;
            // totalDelta を sphereRotation として適用した最終Rotation
            float yaw = totalDelta.x;
            float pitch = -totalDelta.y;
            Quaternion targetRot = cameraPivot.rotation
                * Quaternion.Euler(pitch, yaw, 0f)
                * Quaternion.Inverse(cameraPivot.rotation)
                * startRot;
            while (elapsed < snapDuration)
            {
                if (ct.IsCancellationRequested) return;
                await UniTask.Yield(PlayerLoopTiming.PreLateUpdate, ct);
                elapsed += Time.deltaTime;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / snapDuration));
                boardSurface.rotation = Quaternion.Slerp(startRot, targetRot, t);
            }
            boardSurface.rotation = targetRot;
        }
        private async UniTaskVoid SnapCameraAsync(Vector2 totalDelta, CancellationToken ct)
        {
            const float snapDuration = 0.12f;
            float elapsed = 0f;
            Quaternion startRot = cameraPivot.rotation;
            float yaw = -totalDelta.x;
            float pitch = totalDelta.y;
            Quaternion targetRot = startRot * Quaternion.Euler(pitch, yaw, 0f);
            while (elapsed < snapDuration)
            {
                if (ct.IsCancellationRequested) return;
                await UniTask.Yield(PlayerLoopTiming.PreLateUpdate, ct);
                elapsed += Time.deltaTime;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / snapDuration));
                cameraPivot.rotation = Quaternion.Slerp(startRot, targetRot, t);
            }
            cameraPivot.rotation = targetRot;
        }

        private bool TryGetSurfacePositionFromScreenPoint(Vector2 screenPosition, out Vector3 surfacePosition)
        {
            surfacePosition = Vector3.zero;

            if (Camera.main == null)
            {
                return false;
            }

            Ray ray = Camera.main.ScreenPointToRay(screenPosition);
            if (!Physics.Raycast(ray, out RaycastHit hit, 100f, raycastMask))
            {
                return false;
            }

            if (Vector3.Distance(hit.point, hit.collider.transform.position) > 1f)
            {
                Debug.LogWarning($"[PlayerInputController] Hit point {hit.point} is too far from the collider's position {hit.collider.transform.position}. Ignoring this hit.");
                return false;
            }

            // Transform surfaceTransform = boardSurface != null ? boardSurface : hit.collider.transform;
            // Bounds bounds = ResolveBounds(surfaceTransform, hit.collider);

            // Vector3 localPoint = cameraPivot.InverseTransformPoint(hit.point);
            bool isHitBlock = hit.collider.gameObject.layer == LayerMask.NameToLayer("Block");
            surfacePosition = isHitBlock ? hit.collider.transform.position : hit.point;
            if (surfacePosition.sqrMagnitude > 1f)
            {
                surfacePosition.z = Mathf.Sqrt(Mathf.Max(0f, 1f - surfacePosition.x * surfacePosition.x - surfacePosition.y * surfacePosition.y));
            }
#if UNITY_EDITOR
            Debug.Log($"[PlayerInputController] Raycasting from screen position {screenPosition}, hit point {hit.point}, mapped to surface position {surfacePosition}.");
#endif
            return true;
        }

        private Bounds ResolveBounds(Transform surfaceTransform, Collider hitCollider)
        {
            if (boardCollider != null)
            {
                return boardCollider.bounds;
            }

            if (surfaceTransform != null && surfaceTransform.TryGetComponent<Renderer>(out Renderer renderer))
            {
                return renderer.bounds;
            }

            if (hitCollider != null)
            {
                return hitCollider.bounds;
            }

            return new Bounds(surfaceTransform != null ? surfaceTransform.position : Vector3.zero, Vector3.one);
        }

        private Direction GetSwipeDirection(Vector2 delta)
        {
            if (Mathf.Abs(delta.x) > Mathf.Abs(delta.y))
            {
                return delta.x > 0f ? Direction.Right : Direction.Left;
            }

            if (delta.y > 0f)
            {
                return Direction.Up;
            }

            if (delta.y < 0f)
            {
                return Direction.Down;
            }

            return Direction.None;
        }

        private bool TryReadPrimaryPointer(out Vector2 screenPosition, out PointerPhase phase)
        {
            screenPosition = Vector2.zero;
            phase = PointerPhase.None;

            if (Input.touchCount > 0)
            {
                Touch touch = Input.GetTouch(0);
                screenPosition = touch.position;

                switch (touch.phase)
                {
                    case TouchPhase.Began:
                        phase = PointerPhase.Began;
                        break;
                    case TouchPhase.Moved:
                        phase = PointerPhase.Moved;
                        break;
                    case TouchPhase.Stationary:
                        phase = PointerPhase.Stationary;
                        break;
                    case TouchPhase.Ended:
                        phase = PointerPhase.Ended;
                        break;
                    case TouchPhase.Canceled:
                        phase = PointerPhase.Canceled;
                        break;
                }

                return true;
            }

            if (Input.GetMouseButtonDown(0))
            {
                screenPosition = Input.mousePosition;
                phase = PointerPhase.Began;
                return true;
            }

            if (Input.GetMouseButtonUp(0))
            {
                screenPosition = Input.mousePosition;
                phase = PointerPhase.Ended;
                return true;
            }

            if (Input.GetMouseButton(0))
            {
                screenPosition = Input.mousePosition;
                phase = PointerPhase.Moved;
                return true;
            }

            return false;
        }

        public void Initialize(GridData gridModel, TurnManager turnManager, GridView gridView)
        {
            if (this.enabled) return;

            if (gridModel == null)
            {
                throw new ArgumentNullException(nameof(gridModel));
            }

            if (turnManager == null)
            {
                throw new ArgumentNullException(nameof(turnManager));
            }

            if (gridView == null)
            {
                throw new ArgumentNullException(nameof(gridView));
            }

            _gridModel = gridModel;
            _turnManager = turnManager;
            this.gridView = gridView;
            this.enabled = true; // Enable input processing now that a grid is registered
        }
    }
}