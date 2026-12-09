using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace RhAImers.UI
{
    [DisallowMultipleComponent]
    public sealed class BattlePauseMenuView : MonoBehaviour
    {
        [SerializeField] private Button _settingsButton;
        [SerializeField] private CanvasGroup _overlay;
        [SerializeField] private RectTransform _panel;
        [SerializeField] private Button _resumeButton;
        [SerializeField] private Button _modeSelectionButton;
        [SerializeField] private float _fadeSeconds = .25f;
        [SerializeField] private float _riseDistance = 16f;

        private Func<bool> _tryPauseBattle;
        private Action _resumeBattle;
        private Action _returnToModeSelection;
        private Coroutine _animation;
        private Vector2 _panelPosition;
        private bool _pausedByThisMenu;
        private bool _leaving;

        public bool IsOpen { get; private set; }

        private void Awake()
        {
            _panelPosition = _panel.anchoredPosition;
            _overlay.alpha = 0f;
            _overlay.blocksRaycasts = false;
            _overlay.interactable = false;
            _overlay.gameObject.SetActive(false);
            RefreshControls();
        }

        private void OnEnable()
        {
            _settingsButton.onClick.AddListener(Open);
            _resumeButton.onClick.AddListener(Resume);
            _modeSelectionButton.onClick.AddListener(ReturnToModeSelection);
        }

        private void OnDisable()
        {
            _settingsButton.onClick.RemoveListener(Open);
            _resumeButton.onClick.RemoveListener(Resume);
            _modeSelectionButton.onClick.RemoveListener(ReturnToModeSelection);
            if (_animation != null) StopCoroutine(_animation);
            if (_pausedByThisMenu && !_leaving) _resumeBattle?.Invoke();
            _pausedByThisMenu = false;
            IsOpen = false;
        }

        // The battle owner must pause timers, input, async progression and audio before returning true.
        public void Bind(Func<bool> tryPauseBattle, Action resumeBattle, Action returnToModeSelection)
        {
            _tryPauseBattle = tryPauseBattle;
            _resumeBattle = resumeBattle;
            _returnToModeSelection = returnToModeSelection;
            RefreshControls();
        }

        public void Open()
        {
            if (IsOpen || _tryPauseBattle == null || _resumeBattle == null) return;
            if (!_tryPauseBattle()) return;
            _pausedByThisMenu = true;
            OpenVisuals();
        }

        [ContextMenu("Preview Pause Menu (Play Mode Only)")]
        public void Preview()
        {
            if (!Application.isPlaying || IsOpen || _tryPauseBattle != null) return;
            OpenVisuals();
        }

        private void OpenVisuals()
        {
            IsOpen = true;
            _leaving = false;
            _settingsButton.interactable = false;
            _overlay.gameObject.SetActive(true);
            _overlay.blocksRaycasts = true;
            _overlay.interactable = false;
            if (_animation != null) StopCoroutine(_animation);
            _animation = StartCoroutine(Fade(true));
        }

        public void Resume()
        {
            if (!IsOpen || _leaving || !_overlay.interactable) return;
            _overlay.interactable = false;
            if (_animation != null) StopCoroutine(_animation);
            _animation = StartCoroutine(Fade(false));
        }

        private void ReturnToModeSelection()
        {
            if (!IsOpen || _leaving || _returnToModeSelection == null) return;
            _leaving = true;
            _overlay.interactable = false;
            _returnToModeSelection.Invoke();
        }

        private IEnumerator Fade(bool opening)
        {
            float from = _overlay.alpha;
            float target = opening ? 1f : 0f;
            float elapsed = 0f;
            while (elapsed < _fadeSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / _fadeSeconds));
                ApplyAlpha(Mathf.Lerp(from, target, t));
                yield return null;
            }
            ApplyAlpha(target);
            _animation = null;
            if (opening)
            {
                _overlay.interactable = true;
                RefreshControls();
                yield break;
            }
            _overlay.blocksRaycasts = false;
            _overlay.gameObject.SetActive(false);
            IsOpen = false;
            if (_pausedByThisMenu)
            {
                _pausedByThisMenu = false;
                _resumeBattle?.Invoke();
            }
            RefreshControls();
        }

        private void ApplyAlpha(float alpha)
        {
            _overlay.alpha = alpha;
            _panel.anchoredPosition = _panelPosition + Vector2.down * (_riseDistance * (1f - alpha));
        }

        private void RefreshControls()
        {
            _settingsButton.interactable = !IsOpen && _tryPauseBattle != null && _resumeBattle != null;
            _resumeButton.interactable = true;
            _modeSelectionButton.interactable = _returnToModeSelection != null;
            SetButtonOpacity(_settingsButton);
            SetButtonOpacity(_modeSelectionButton);
        }

        private static void SetButtonOpacity(Button button)
        {
            CanvasGroup group = button.GetComponent<CanvasGroup>();
            if (group != null) group.alpha = button.interactable ? 1f : .4f;
        }
    }
}
