using System;
using UnityEngine;
using HeliosHarmaElaseos.Model;

namespace HeliosHarmaElaseos.View
{
    [DisallowMultipleComponent]
    public sealed class BlockView : MonoBehaviour
    {
        public enum TextureAnimType
        {
            None,       // アニメーションしない
            Scroll,     // UVスクロール（水流やエネルギーのウネウネなど）
            Flipbook    // コマ送りアニメーション（キャラの瞬きやエフェクトなど）
        }

        // シェーダのプロパティIDをキャッシュ（高速化のため）
        private static readonly int ColorID = Shader.PropertyToID("_Color");
        private static readonly int TopLeftID = Shader.PropertyToID("_TopLeft");
        private static readonly int TopRightID = Shader.PropertyToID("_TopRight");
        private static readonly int BottomLeftID = Shader.PropertyToID("_BottomLeft");
        private static readonly int BottomRightID = Shader.PropertyToID("_BottomRight");
        private static readonly int UVOverrideID = Shader.PropertyToID("_MainTex_ST_Override");

        private static readonly int OutlineColorID = Shader.PropertyToID("_OutlineColor");
        private static readonly int OutlineWidthID = Shader.PropertyToID("_OutlineWidth");

        private static readonly Vector4 DefaultUVST = new Vector4(1, 1, 0, 0); // デフォルトのUVタイリングとオフセット

        private const float AdjustCellSizeRatio = 0.9f; // ブロックのサイズをセルサイズより少し小さくする比率（隙間を作る）

        public static Transform GridRoot { get; set; } = null;
        public static float CellHalfWidthDeg { get; set; } = 18f; // セル幅 / 2
        public static float CellHalfHeightDeg { get; set; } = 18f; // セル高さ / 2
        public static float ThresholdForVisibility { get; set; } = Mathf.Cos(Mathf.Deg2Rad * 90f); // カメラの視野角の半分（ブロックがカメラの裏側に回り込む閾値）
        public static Color PhotoSphereColor { get; set; } = Color.red;
        public static Color SunspotColor { get; set; } = Color.black;

        // 現在の輪郭線の太さ（アニメーション用）
        private float _currentOutlineWidth = 0.0f;
        private float _targetOutlineWidth = 0.0f;

        // アニメーションの目標値
        private Vector3 _targetTopLeft;
        private Vector3 _targetTopRight;
        private Vector3 _targetBottomLeft;
        private Vector3 _targetBottomRight;

        [Header("アニメーションスピード")]
        public float moveSpeed = 10f;
        public float morphSpeed = 10f;

        [Header("テクスチャアニメーション")]
        public TextureAnimType animType = TextureAnimType.None;
        
        [Tooltip("Scroll時の速度")]
        public Vector2 scrollSpeed = new Vector2(0.5f, 0.0f);

        [Tooltip("Flipbook用: タイルの分割数（X列, Y行）")]
        public Vector2Int flipbookSize = new Vector2Int(4, 4);
        [Tooltip("Flipbook用: 1秒間のコマ数")]
        public float fps = 12f;

        // 内部的なUVタイリングとオフセット
        private Vector4 _uvST = DefaultUVST;
        private float _animTimer = 0f;

        [Header("輪郭線設定")]
        [Tooltip("選択時の輪郭線の太さ")]
        public float activeOutlineWidth = 0.3f;
        [Tooltip("輪郭線の色")]
        public Color outlineColor = Color.white;
        public float outlineFadeSpeed = 15f;

        [Header("参照")]
        [SerializeField] private Renderer _blockRenderer;
        [SerializeField] private GameObject _blockVisualObject;

        private MaterialPropertyBlock _propertyBlock;
        private BlockType _currentBlockType = BlockType.Empty;
        private Camera _mainCamera;

        public BlockType CurrentType => _currentBlockType;

        private void Awake()
        {
            if (GridRoot == null)
            {
                Debug.LogError("[BlockView] Grid Root not set.");
                throw new InvalidOperationException("Grid Root must be assigned from Initializer.");
            }
            if (_blockRenderer == null)
            {
                Debug.LogError("[BlockView] Block Renderer not set.");
                throw new InvalidOperationException("Block Renderer must be assigned in the inspector.");
            }
            if (_blockVisualObject == null)
            {
                Debug.LogError("[BlockView] Block Visual Object not set.");
                throw new InvalidOperationException("Block Visual Object must be assigned in the inspector.");
            }
            _propertyBlock = new MaterialPropertyBlock();
        }

        private void Start()
        {
            _mainCamera = Camera.main;
        }

        public void Configure(BlockType type)
        {
            if (type == _currentBlockType) return;

            if (type == BlockType.PhotoSphere)
            {
                animType = TextureAnimType.Scroll;
                scrollSpeed = new Vector2(0.5f, 0.5f);
            }
            else if (type == BlockType.Empty)
            {
                SetVisible(false);
            }
            else
            {
                animType = TextureAnimType.None;
            }
            _currentBlockType = type;

            Color color = GetColorForType(type);
            SetColor(color);
        }

        // 外部から選択状態を切り替えるメソッド
        public void SetSelected(bool isSelected)
        {
            _targetOutlineWidth = isSelected ? activeOutlineWidth : 0.0f;
        }

        public void SetTransform(Vector3 worldPosition, Quaternion worldRotation, float uniformScale)
        {
            transform.SetPositionAndRotation(worldPosition, worldRotation);
            transform.localScale = Vector3.one * uniformScale;
        }

        public void SetParent(Transform parent)
        {
            transform.SetParent(parent, false);
        }

        public void SetScale(float uniformScale)
        {
            transform.localScale = Vector3.one * uniformScale;
        }

        public void SetVisible(bool visible)
        {
            _blockVisualObject.SetActive(visible);
        }

        public void ResetVisualState()
        {
            transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            transform.localScale = Vector3.one;
            SetVisible(false);
        }

        public void FadeBlockType(BlockType newType, float t)
        {
            if (_currentBlockType != newType)
            {
                Color currentColor = GetColorForType(_currentBlockType);
                Color targetColor = GetColorForType(newType);
                Color blendedColor = Color.Lerp(currentColor, targetColor, t);
                SetColor(blendedColor);
                if (t >= 1.0f) Configure(newType);
            }
        }

        void Update()
        {
            if (Vector3.Dot(transform.position.normalized, _mainCamera.transform.forward) < ThresholdForVisibility)
            {
                // カメラの裏側に回り込んだ場合は非表示にする
                SetVisible(false);
            }
            else
            {
                if (_currentBlockType != BlockType.Empty)
                    SetVisible(true);
                Quaternion targetRotation = Quaternion.FromToRotation(_mainCamera.transform.forward, transform.position.normalized);
                CalculateQuadPoints(targetRotation, transform.position.magnitude, CellHalfWidthDeg * AdjustCellSizeRatio, CellHalfHeightDeg * AdjustCellSizeRatio, Vector3.zero);
            }
            
            // 輪郭線の太さを滑らかにアニメーション
            _currentOutlineWidth = Mathf.Lerp(_currentOutlineWidth, _targetOutlineWidth, Time.deltaTime * outlineFadeSpeed);

            // 2. テクスチャアニメーションの計算
            UpdateTextureAnimation();

            // 3. MaterialPropertyBlock を使ってシェーダに値を安全に送る（GPUインスタンシング維持）
            _blockRenderer.GetPropertyBlock(_propertyBlock);
            
            _propertyBlock.SetVector(TopLeftID, _targetTopLeft);
            _propertyBlock.SetVector(TopRightID, _targetTopRight);
            _propertyBlock.SetVector(BottomLeftID, _targetBottomLeft);
            _propertyBlock.SetVector(BottomRightID, _targetBottomRight);
            _propertyBlock.SetVector(UVOverrideID, _uvST);
        
            // 輪郭線用の値をセット
            _propertyBlock.SetColor(OutlineColorID, outlineColor);
            _propertyBlock.SetFloat(OutlineWidthID, _currentOutlineWidth);
            
            _blockRenderer.SetPropertyBlock(_propertyBlock);
        }

        private void UpdateTextureAnimation()
        {
            switch (animType)
            {
                case TextureAnimType.None:
                    // アニメーションしない場合は等倍固定
                    _uvST = DefaultUVST;
                    break;

                case TextureAnimType.Scroll:
                    // 時間経過でUVのオフセット（Z, W）をズラしていく
                    _animTimer += Time.deltaTime;
                    _uvST.x = 1f;
                    _uvST.y = 1f;
                    _uvST.z = (_animTimer * scrollSpeed.x * GridRoot.InverseTransformDirection(transform.position).x) % 1.0f;
                    _uvST.w = (_animTimer * scrollSpeed.y * GridRoot.InverseTransformDirection(transform.position).y) % 1.0f;
                    break;

                case TextureAnimType.Flipbook:
                    // 1枚のテクスチャにグリッド状に並んだ画像をコマ送りする
                    _animTimer += Time.deltaTime;
                    int totalFrames = flipbookSize.x * flipbookSize.y;
                    int currentFrame = Mathf.FloorToInt(_animTimer * fps) % totalFrames;

                    // 1コマのサイズ
                    float sizeX = 1f / flipbookSize.x;
                    float sizeY = 1f / flipbookSize.y;

                    // 現在のコマの行・列の位置
                    int col = currentFrame % flipbookSize.x;
                    int row = flipbookSize.y - 1 - (currentFrame / flipbookSize.x); // 左上スタートを想定

                    _uvST.x = sizeX;
                    _uvST.y = sizeY;
                    _uvST.z = col * sizeX;
                    _uvST.w = row * sizeY;
                    break;
            }
        }

        private void CalculateQuadPoints(Quaternion q, float radius, float thetaU, float thetaV, Vector3 sphereCenter = default)
        {
            Vector3 axisU = Vector3.Cross(_mainCamera.transform.right, transform.position.normalized).normalized; // 水平方向の軸
            Vector3 axisV = Vector3.Cross(_mainCamera.transform.up, transform.position.normalized).normalized; // 垂直方向の軸

            // 1. 各軸の回転クォータニオンを作成
            Quaternion rotRightPlus  = Quaternion.AngleAxis(-thetaU, axisU);
            Quaternion rotRightMinus = Quaternion.AngleAxis(thetaU, axisU);
            Quaternion rotUpPlus     = Quaternion.AngleAxis(-thetaV, axisV);
            Quaternion rotUpMinus    = Quaternion.AngleAxis(thetaV, axisV);

            // 2. ローカル空間での4つの交点方向ベクトルを計算
            // (回転の組み合わせにより、大円の交点をシミュレート)
            Vector3 localForward = -_mainCamera.transform.forward;

            // 右上、右下、左下、左上
            Vector3 dirTR = rotRightPlus  * rotUpPlus  * localForward;
            Vector3 dirBR = rotRightPlus  * rotUpMinus * localForward;
            Vector3 dirBL = rotRightMinus * rotUpMinus * localForward;
            Vector3 dirTL = rotRightMinus * rotUpPlus  * localForward;

            // 3. ワールド回転 Q を適用し、半径と中心位置を考慮して座標に変換
            _targetTopRight = transform.InverseTransformPoint(q * dirTR * radius + sphereCenter); // 右上
            _targetBottomRight = transform.InverseTransformPoint(q * dirBR * radius + sphereCenter); // 右下
            _targetBottomLeft = transform.InverseTransformPoint(q * dirBL * radius + sphereCenter); // 左下
            _targetTopLeft = transform.InverseTransformPoint(q * dirTL * radius + sphereCenter); // 左上
        }

        private void SetColor(Color color)
        {
            _blockRenderer.GetPropertyBlock(_propertyBlock);
            _propertyBlock.SetColor(ColorID, color);
            _blockRenderer.SetPropertyBlock(_propertyBlock);
        }

        private static Color GetColorForType(BlockType type)
        {
            return type switch
            {
                BlockType.PhotoSphere => PhotoSphereColor,
                BlockType.Sunspot => SunspotColor,
                BlockType.Special => Color.blue,
                BlockType.Empty => Color.clear,
                _ => Color.white
            };
        }
    }
}
