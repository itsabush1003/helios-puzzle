using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Cysharp.Threading.Tasks;
using HeliosHarmaElaseos.Model;

namespace HeliosHarmaElaseos.View
{
    public enum TransitionAnimType
    {
        Instant,        // 即座に変更
        Fade,           // アルファ/ディゾルブ
        PopAndMorph,    // 一度縮小してから拡大・変形
        Flip,           // 回転して裏返るように変化
        CustomEffect    // パーティクル等のVFXを伴う演出
    }

    [Serializable]
    public struct BlockTransitionData
    {
        public BlockType fromType;
        public BlockType toType;
        public TransitionAnimType animType;
        public float duration;
        public AnimationCurve easeCurve;
        public GameObject effectPrefab; // 変化時に発生させるパーティクルなど
        // 必要に応じてSE（AudioClip）なども

        public BlockTransitionData(BlockType from, BlockType to, TransitionAnimType anim, float dur, AnimationCurve curve = null, GameObject effect = null)
        {
            fromType = from;
            toType = to;
            animType = anim;
            duration = dur;
            easeCurve = curve ?? AnimationCurve.Linear(0, 0, 1, 1);
            effectPrefab = effect;
        }

        public async UniTask PlayTransitionAnimAsync(BlockView blockView, CancellationToken ct, Action onComplete = null)
        {
            // 実際のアニメーション処理はここで実装する
            switch (animType)
            {
                case TransitionAnimType.Instant:
                    blockView.Configure(toType); // 即座にタイプを変更
                    break;
                case TransitionAnimType.Fade:
                    await PlayFadeTransition(blockView, ct, onComplete);
                    break;
                case TransitionAnimType.PopAndMorph:
                    await PlayPopAndMorphTransition(blockView, ct, onComplete);
                    break;
                case TransitionAnimType.Flip:
                    // Flipアニメーションの実装
                    break;
                case TransitionAnimType.CustomEffect:
                    // CustomEffectアニメーションの実装
                    break;
            }
            // アニメーションが完了したらonComplete()を呼び出す
            onComplete?.Invoke();
        }

        private async UniTask PlayFadeTransition(BlockView blockView, CancellationToken ct, Action onComplete)
        {
            if (ct.IsCancellationRequested)
            {
                onComplete?.Invoke();
                return;
            }

            // ここでDOTweenやAnimatorを使ってクロスフェードアニメーションを実装する
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (ct.IsCancellationRequested)
                {
                    onComplete?.Invoke();
                    return;
                }

                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float easedT = easeCurve.Evaluate(t);

                // フェードの処理
                blockView.FadeBlockType(toType, easedT);

                await UniTask.Yield();
            }

            blockView.Configure(toType);

            // アニメーションが完了したらonComplete()を呼び出す
            onComplete?.Invoke();
        }

        private async UniTask PlayPopAndMorphTransition(BlockView blockView, CancellationToken ct, Action onComplete)
        {
            if (ct.IsCancellationRequested)
            {
                onComplete?.Invoke();
                return;
            }

            // 一度縮小してから拡大・変形するアニメーション
            float elapsed = 0f;
            float halfDuration = duration / 2f;
            while (elapsed < halfDuration)
            {
                if (ct.IsCancellationRequested)
                {
                    onComplete?.Invoke();
                    return;
                }

                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float easedT = easeCurve.Evaluate(t);

                // 縮小の処理
                blockView.SetScale(easedT);

                await UniTask.Yield();
            }
            // タイプを変更
            blockView.Configure(toType);
            elapsed = 0f;
            while (elapsed < halfDuration)
            {
                if (ct.IsCancellationRequested)
                {
                    onComplete?.Invoke();
                    return;
                }  

                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration + 0.5f);
                float easedT = easeCurve.Evaluate(t);

                // 拡大の処理
                blockView.SetScale(easedT);

                await UniTask.Yield();
            }
            // アニメーションが完了したらonComplete()を呼び出す
            onComplete?.Invoke();
        }

        private void OnValidate()
        {
            // デフォルトのイージングカーブを設定
            if (easeCurve == null || easeCurve.length == 0)
            {
                easeCurve = AnimationCurve.Linear(0, 0, 1, 1);
            }
        }
    }

    [CreateAssetMenu(fileName = "BlockTransitionTable", menuName = "HeliosHarmaElaseos/Block Transition Table")]
    public sealed class BlockTransitionTable : ScriptableObject
    {
        [SerializeField] private List<BlockTransitionData> _transitions = new();
        [SerializeField] private BlockTransitionData _defaultTransition = new()
        {
            animType = TransitionAnimType.PopAndMorph,
            duration = 0.25f
        };

        // 実行時に高速に検索するための Dictionary
        private Dictionary<(BlockType, BlockType), BlockTransitionData> _lookup;

        public void Initialize()
        {
            _lookup = new Dictionary<(BlockType, BlockType), BlockTransitionData>(_transitions.Count);
            foreach (var t in _transitions)
            {
                _lookup[(t.fromType, t.toType)] = t;
            }
        }

        /// <summary>
        /// 変化可能かどうかを判定し、設定データを取得
        /// </summary>
        public bool TryGetTransition(BlockType from, BlockType to, out BlockTransitionData data)
        {
            if (_lookup == null) Initialize();
            return _lookup.TryGetValue((from, to), out data);
        }

        /// <summary>
        /// 未定義の組み合わせでも汎用演出を返すフォールバック用
        /// </summary>
        public BlockTransitionData GetTransitionOrDefault(BlockType from, BlockType to)
        {
            if (TryGetTransition(from, to, out var data))
            {
                return data;
            }
            return _defaultTransition;
        }
    }
}