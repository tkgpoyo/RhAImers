using RhAImers.Input;
using TMPro;
using UnityEngine;

namespace RhAImers.UI
{
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class RhymeInputFieldPresentation : MonoBehaviour
    {
        [SerializeField] private RhymeInputController _controller;
        [SerializeField] private TMP_InputField _field;
        [SerializeField] private float _maximumTextSize = 60f;
        [SerializeField] private float _hintTextSize = 32f;
        [SerializeField] private string _voiceHint = "SPACE長押しで録音";
        [SerializeField] private string _keyboardHint = "Enter text...";

        private TMP_Text _placeholder;

        private void Awake()
        {
            if (_field == null) _field = GetComponent<TMP_InputField>();
            if (_field == null) return;
            _placeholder = _field.placeholder as TMP_Text;
            ConfigureText();
        }

        private void LateUpdate()
        {
            if (_field == null || _controller == null) return;
            ConfigureText();
            if (_placeholder != null)
            {
                string hint = _controller.UseVoiceInput ? _voiceHint : _keyboardHint;
                if (_placeholder.text != hint) _placeholder.text = hint;
            }
        }

        private void ConfigureText()
        {
            TMP_Text text = _field.textComponent;
            if (text != null)
            {
                text.enableAutoSizing = true;
                text.fontSizeMin = 0f;
                text.fontSizeMax = _maximumTextSize;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
                text.margin = new Vector4(16f, 6f, 16f, 6f);
            }
            if (_placeholder != null)
            {
                _placeholder.enableAutoSizing = true;
                _placeholder.fontSizeMin = 0f;
                _placeholder.fontSizeMax = _hintTextSize;
                _placeholder.fontSize = _hintTextSize;
                _placeholder.fontStyle = FontStyles.Normal;
                _placeholder.color = new Color32(80, 80, 80, 255);
                _placeholder.alignment = TextAlignmentOptions.MidlineLeft;
                _placeholder.textWrappingMode = TextWrappingModes.NoWrap;
                _placeholder.overflowMode = TextOverflowModes.Ellipsis;
                _placeholder.margin = new Vector4(16f, 6f, 16f, 6f);
            }
        }
    }
}
