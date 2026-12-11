namespace HeliosHarmaElaseos.View
{
    using System;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using UnityEngine.UIElements;

    public class UIView : MonoBehaviour
    {
        [SerializeField] private UIDocument _uiDocument;

        private Label _countNumLabel;
        private Label _scoreNumLable;
        private VisualElement _gameOverVisual;
        private Button _retryButton;

        public event Action OnDisposeAction;

        public void Initialize(int initialTurnCount = 0)
        {
            // UXMLから "CountNum" ラベルを取得
            _countNumLabel = _uiDocument.rootVisualElement.Q<Label>("CountNum");
            _scoreNumLable = _uiDocument.rootVisualElement.Q<Label>("ScoreNumLabel");
            _gameOverVisual = _uiDocument.rootVisualElement.Q<VisualElement>("GameOverElements");
            _retryButton = _uiDocument.rootVisualElement.Q<Button>("RetryButton");
            if (_retryButton != null)
            {
                _retryButton.clicked += Retry;
            }

            // 初期値を反映
            UpdateCountNum(initialTurnCount);
        }

        public void UpdateCountNum(int turnCount)
        {
            if (_countNumLabel != null)
                _countNumLabel.text = turnCount.ToString();
            if (_scoreNumLable != null)
                _scoreNumLable.text = turnCount.ToString();
        }

        public void ShowGameOver()
        {
            if (_gameOverVisual != null)
                _gameOverVisual.visible = true;
        }

        private void Retry()
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        private void OnDestroy()
        {
            if (_retryButton != null)
                _retryButton.clicked -= Retry;

            OnDisposeAction?.Invoke();
        }
    }
}