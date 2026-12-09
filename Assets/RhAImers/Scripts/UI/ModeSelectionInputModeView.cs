using UnityEngine;
using UnityEngine.UI;

namespace RhAImers.UI
{
    [DisallowMultipleComponent]
    public sealed class ModeSelectionInputModeView : MonoBehaviour
    {
        [Header("Existing input setting")]
        [SerializeField] private Toggle _voiceSource;

        [Header("Exclusive options")]
        [SerializeField] private ToggleGroup _optionGroup;
        [SerializeField] private Toggle _voiceOption;
        [SerializeField] private Toggle _keyboardOption;
        [SerializeField] private RawImage _voiceArtwork;
        [SerializeField] private RawImage _keyboardArtwork;
        [SerializeField] private Outline _voiceGlow;
        [SerializeField] private Outline _keyboardGlow;

        [Header("Selection appearance")]
        [SerializeField] private Color _selectedColor = Color.white;
        [SerializeField] private Color _unselectedColor = new Color(.52f, .43f, .62f, .85f);
        [SerializeField] private float _selectedScale = 1.025f;
        [SerializeField] private float _unselectedScale = .97f;
        [SerializeField] private float _transitionSeconds = .15f;

        private bool _synchronizing;
        private float _voiceBlend;
        private float _targetVoiceBlend;

        public bool IsVoiceSelected => _voiceSource != null && _voiceSource.isOn;
        public Toggle VoiceOption => _voiceOption;
        public Toggle KeyboardOption => _keyboardOption;

        private void OnEnable()
        {
            if (_voiceSource == null || _voiceOption == null || _keyboardOption == null) return;
            _optionGroup.allowSwitchOff = false;
            _voiceOption.group = _optionGroup;
            _keyboardOption.group = _optionGroup;
            _voiceSource.onValueChanged.AddListener(HandleSourceChanged);
            _voiceOption.onValueChanged.AddListener(HandleVoiceChanged);
            _keyboardOption.onValueChanged.AddListener(HandleKeyboardChanged);
            Refresh(true);
        }

        private void OnDisable()
        {
            if (_voiceSource != null) _voiceSource.onValueChanged.RemoveListener(HandleSourceChanged);
            if (_voiceOption != null) _voiceOption.onValueChanged.RemoveListener(HandleVoiceChanged);
            if (_keyboardOption != null) _keyboardOption.onValueChanged.RemoveListener(HandleKeyboardChanged);
        }

        private void HandleSourceChanged(bool value) => Refresh(false);

        private void HandleVoiceChanged(bool selected)
        {
            if (selected && !_synchronizing) SelectVoice(true);
        }

        private void HandleKeyboardChanged(bool selected)
        {
            if (selected && !_synchronizing) SelectVoice(false);
        }

        public void SelectVoice(bool voice)
        {
            if (_voiceSource == null) return;
            // Keep the original Toggle as the source of truth for GameManager's existing event path.
            if (_voiceSource.isOn != voice) _voiceSource.isOn = voice;
            else Refresh(false);
        }

        public void Refresh(bool immediate = false)
        {
            if (_voiceSource == null || _voiceOption == null || _keyboardOption == null) return;
            bool voice = _voiceSource.isOn;
            _synchronizing = true;
            // Enable the next choice first so ToggleGroup never has to permit an empty selection.
            if (voice)
            {
                _voiceOption.SetIsOnWithoutNotify(true);
                _keyboardOption.SetIsOnWithoutNotify(false);
            }
            else
            {
                _keyboardOption.SetIsOnWithoutNotify(true);
                _voiceOption.SetIsOnWithoutNotify(false);
            }
            _synchronizing = false;
            _targetVoiceBlend = voice ? 1f : 0f;
            if (immediate) _voiceBlend = _targetVoiceBlend;
            ApplyAppearance();
        }

        private void LateUpdate()
        {
            _voiceBlend = _transitionSeconds <= 0f ? _targetVoiceBlend : Mathf.MoveTowards(
                _voiceBlend, _targetVoiceBlend, Time.unscaledDeltaTime / _transitionSeconds);
            ApplyAppearance();
        }

        private void ApplyAppearance()
        {
            ApplyArtwork(_voiceArtwork, _voiceBlend);
            ApplyArtwork(_keyboardArtwork, 1f - _voiceBlend);
            if (_voiceGlow != null) _voiceGlow.enabled = IsVoiceSelected;
            if (_keyboardGlow != null) _keyboardGlow.enabled = !IsVoiceSelected;
        }

        private void ApplyArtwork(RawImage artwork, float selected)
        {
            if (artwork == null) return;
            artwork.color = Color.Lerp(_unselectedColor, _selectedColor, selected);
            artwork.rectTransform.localScale = Vector3.one * Mathf.Lerp(_unselectedScale, _selectedScale, selected);
        }
    }
}
