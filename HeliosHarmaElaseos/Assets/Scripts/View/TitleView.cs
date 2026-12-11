using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using HeliosHarmaElaseos.Model;

namespace HeliosHarmaElaseos.View
{
    /// <summary>
    /// Handles difficulty button events on TitleScene's UIDocument and transitions to MainScene.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class TitleView : MonoBehaviour
    {
        private const string TutorialButtonName = "TutorialButton";
        private const string EasyButtonName = "EasyButton";
        private const string NormalButtonName = "NormalButton";
        private const string HardButtonName = "HardButton";
        private const string EndlessButtonName = "EndlessButton";

        [Header("UI")]
        [SerializeField] private UIDocument uiDocument;

        [Header("Scene Transition")]
        [SerializeField] private string mainSceneName = "MainScene";

        [Header("Difficulty Settings")]
        [SerializeField] private GameDifficultySettings tutorialSettings;
        [SerializeField] private GameDifficultySettings easySettings;
        [SerializeField] private GameDifficultySettings normalSettings;
        [SerializeField] private GameDifficultySettings hardSettings;
        [SerializeField] private GameDifficultySettings endlessSettings;

        private readonly List<(Button button, Action handler)> _registeredButtons = new();
        private bool _isBound;
        private bool _isTransitioning;
        private Button _playButton;

        private void Reset()
        {
            uiDocument = GetComponent<UIDocument>();
        }

        private void Awake()
        {
            if (uiDocument == null)
            {
                uiDocument = GetComponent<UIDocument>();
            }
        }

        private void OnEnable()
        {
            _isTransitioning = false;
            GameLaunchContext.Clear();
            BindButtons();
        }

        private void Start()
        {
            // Fallback in case UIDocument.OnEnable ran after TitleView.OnEnable.
            if (!_isBound)
            {
                BindButtons();
            }
        }

        private void Update()
        {
            if (_playButton != null)
                _playButton.style.opacity = Mathf.PingPong(Time.time, 1f);
        }

        private void OnDisable()
        {
            UnbindButtons();
        }

        private void BindButtons()
        {
            if (_isBound || uiDocument == null)
            {
                return;
            }

            VisualElement root = uiDocument.rootVisualElement;
            if (root == null)
            {
                return;
            }

            foreach ((string buttonName, GameDifficultySettings settings) in GetButtonMappings())
            {
                Button button = root.Q<Button>(buttonName);
                if (button == null)
                {
                    Debug.LogWarning($"[{nameof(TitleView)}] Button '{buttonName}' was not found in UXML.", this);
                    continue;
                }

                Action clickHandler = () => OnDifficultyButtonClicked(buttonName, settings);
                button.clicked += clickHandler;
                _registeredButtons.Add((button, clickHandler));
            }

            _playButton = root.Q<Button>("TemporalPlayButton");
            if (_playButton != null)
            {
                Action clickHandlerPlay = () => OnDifficultyButtonClicked(EndlessButtonName, endlessSettings);
                _playButton.clicked += clickHandlerPlay;
                _registeredButtons.Add((_playButton, clickHandlerPlay));
            }

            _isBound = true;
        }

        private void UnbindButtons()
        {
            foreach ((Button button, Action handler) in _registeredButtons)
            {
                if (button != null)
                {
                    button.clicked -= handler;
                }
            }

            _registeredButtons.Clear();
            _isBound = false;
        }

        private (string buttonName, GameDifficultySettings settings)[] GetButtonMappings() => new[]
        {
            (TutorialButtonName, tutorialSettings),
            (EasyButtonName, easySettings),
            (NormalButtonName, normalSettings),
            (HardButtonName, hardSettings),
            (EndlessButtonName, endlessSettings),
        };

        private void OnDifficultyButtonClicked(string buttonName, GameDifficultySettings settings)
        {
            if (_isTransitioning)
            {
                return;
            }

            if (settings == null)
            {
                Debug.LogError($"[{nameof(TitleView)}] GameDifficultySettings is not assigned for '{buttonName}'.", this);
                return;
            }

            if (string.IsNullOrWhiteSpace(mainSceneName))
            {
                Debug.LogError($"[{nameof(TitleView)}] Target scene name is empty.", this);
                return;
            }

            if (!Application.CanStreamedLevelBeLoaded(mainSceneName))
            {
                Debug.LogError($"[{nameof(TitleView)}] Scene '{mainSceneName}' cannot be loaded. Verify it is added to Build Settings / Build Profiles.", this);
                return;
            }

            _isTransitioning = true;
            GameLaunchContext.SetDifficulty(settings);
            SceneManager.LoadScene(mainSceneName);
        }
    }
}
