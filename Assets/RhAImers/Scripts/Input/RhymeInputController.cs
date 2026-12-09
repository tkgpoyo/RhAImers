using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using RhAImers.Input.Voice;
using RhAImers.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RhAImers.Input
{
    public class RhymeInputController : MonoBehaviour
    {
        [Header("UI References")]
        [SerializeField] private TMP_InputField _rhymeInputField;
        [SerializeField] private Button _submitButton;
        [SerializeField] private UIManager _uiManager;

        [Header("Voice Input Settings")]
        [SerializeField, Tooltip("キーボード入力と音声入力を切り替えるフラグ．trueで音声入力モード，falseでキーボード入力モード．")]
        private bool _useVoiceInput = true;

        [SerializeField, Tooltip("音声入力の方式．trueでリアルタイム文字起こし (gpt-live-transcribe)，falseで録音ファイル送信 (gpt-transcribe)．")]
        private bool _useLiveTranscription = true;

        [SerializeField, Tooltip("OpenAI APIキーを取得する環境変数名．")]
        private string _apiKeyEnvironmentVariable = "OPENAI_API_KEY";

        [Header("Submit Event")]
        [SerializeField] private bool _notifySubmitRequested = true;

        [Header("Input Focus")]
        [SerializeField] private bool _refocusInputAfterAdd = true;
        [SerializeField] private bool _keepInputFieldFocused = true;

        [Header("Debug")]
        [SerializeField] private bool _logRhymeInputDebug = false;

        private readonly List<string> _rhymes = new();

        private bool _allowInput;
        private Coroutine _refocusCoroutine;

        private int _lastAddedFrame = -1;
        private string _lastAddedWord = string.Empty;
        private string _theme = string.Empty;

        // 音声入力関連の内部状態
        private readonly MicrophoneRecorder _microphoneRecorder = new();
        private OpenAiLiveTranscriptionSession _liveSession;
        private CancellationTokenSource _voiceCts;
        private bool _isVoiceRecording;
        private bool _isTranscribing;
        private string _completedLiveTranscript = string.Empty;
        private CancellationTokenSource _voiceStandbyCts;
        private int _voiceGeneration;
        private bool _inputPaused;
        private bool _fieldWasInteractable;
        private bool _submitWasInteractable;
        private string _pausedDraft;

        public bool IsInputPaused => _inputPaused;
        public bool IsInputActive => _allowInput;

        public event Action SubmitRequested;
        public event Action<IReadOnlyList<string>> Submitted;
        public event Action<string> RhymeAdded;
        public event Action<string> RhymeRemoved;

        public IReadOnlyList<string> Rhymes => _rhymes.AsReadOnly();

        public bool UseVoiceInput
        {
            get => _useVoiceInput;
            set
            {
                _useVoiceInput = value;
                if (_rhymeInputField != null)
                {
                    _rhymeInputField.readOnly = _useVoiceInput;
                    if (_useVoiceInput)
                    {
                        _rhymeInputField.DeactivateInputField();
                    }
                }
            }
        }

        public bool UseLiveTranscription
        {
            get => _useLiveTranscription;
            set => _useLiveTranscription = value;
        }

        private void Awake()
        {
            if (_rhymeInputField != null)
            {
                // Legacy InputFieldからの移行後も、TMP_InputFieldが入力領域全体を
                // Viewportとして使えるように構成を正規化する。
                _rhymeInputField.textViewport = _rhymeInputField.transform as RectTransform;
                _rhymeInputField.lineType = TMP_InputField.LineType.SingleLine;
                _rhymeInputField.shouldActivateOnSelect = true;

                if (_rhymeInputField.textComponent != null)
                {
                    TMP_Text inputText = _rhymeInputField.textComponent;
                    float inputFontSize = Mathf.Max(1f, inputText.fontSize);
                    Color inputTextColor = new Color32(50, 50, 50, 255);

                    inputText.raycastTarget = false;
                    inputText.color = inputTextColor;
                    inputText.alpha = 1f;
                    inputText.textWrappingMode = TextWrappingModes.NoWrap;
                    inputText.overflowMode = TextOverflowModes.Overflow;
                    inputText.enabled = true;
                    inputText.canvasRenderer.SetAlpha(1f);
                    inputText.SetAllDirty();

                    // TMP_InputFieldはフォーカス時に自身のPoint SizeをTextへ反映するため、
                    // 移行前のTextサイズと同期しておく。
                    _rhymeInputField.pointSize = inputFontSize;
                    _rhymeInputField.customCaretColor = true;
                    _rhymeInputField.caretColor = inputTextColor;
                }

                if (_rhymeInputField.placeholder is UnityEngine.UI.Graphic placeholderGraphic)
                {
                    placeholderGraphic.raycastTarget = false;
                }

                _rhymeInputField.readOnly = _useVoiceInput;
                if (_useVoiceInput)
                {
                    _rhymeInputField.DeactivateInputField();
                }
            }

            if (_submitButton != null)
            {
                Navigation navigation = _submitButton.navigation;
                navigation.mode = Navigation.Mode.None;
                _submitButton.navigation = navigation;
            }
        }

        private void OnEnable()
        {
            if (_rhymeInputField != null)
            {
                _rhymeInputField.onValueChanged.AddListener(HandleInputValueChanged);
                _rhymeInputField.onEndEdit.AddListener(HandleInputEnded);
            }

            if (_submitButton != null)
            {
                _submitButton.onClick.AddListener(SubmitInput);
            }

            if (_uiManager != null)
            {
                _uiManager.InputRhymeRemoveAtRequested += HandleInputRhymeRemoveAtRequested;
            }
        }

        private void OnDisable()
        {
            CancelVoiceInput();

            if (_rhymeInputField != null)
            {
                _rhymeInputField.onValueChanged.RemoveListener(HandleInputValueChanged);
                _rhymeInputField.onEndEdit.RemoveListener(HandleInputEnded);
            }

            if (_submitButton != null)
            {
                _submitButton.onClick.RemoveListener(SubmitInput);
            }

            if (_uiManager != null)
            {
                _uiManager.InputRhymeRemoveAtRequested -= HandleInputRhymeRemoveAtRequested;
            }

            StopRefocusCoroutine();
        }

        private void OnDestroy()
        {
            CancelVoiceInput();
        }

        private void Update()
        {
            if (_inputPaused || !_allowInput || !_useVoiceInput)
            {
                return;
            }

            if (GetSpaceKeyDown())
            {
                OnSpaceKeyDown();
            }
            else if (GetSpaceKey())
            {
                OnSpaceKeyHold();
            }
            else if (GetSpaceKeyUp())
            {
                OnSpaceKeyUp();
            }
        }

        private void LateUpdate()
        {
            if (_inputPaused) return;
            if (_useVoiceInput)
            {
                // 音声入力モード時はキーボードフォーカスの強制を抑制する
                return;
            }

            if (!_keepInputFieldFocused)
            {
                return;
            }

            if (!_allowInput || _rhymeInputField == null || !_rhymeInputField.interactable)
            {
                return;
            }

            if (!_rhymeInputField.isFocused || IsAnotherObjectSelected())
            {
                FocusInputField();
            }
        }

        public void SetNotifySubmitRequested(bool notify)
        {
            _notifySubmitRequested = notify;
        }

        public void StartInput(string theme)
        {
            StopRefocusCoroutine();
            CancelVoiceInput();
            _inputPaused = false;

            _allowInput = true;
            _rhymes.Clear();
            _lastAddedFrame = -1;
            _lastAddedWord = string.Empty;

            _theme = theme;

            _uiManager?.ShowInputRhymes(_theme, _rhymes);

            if (_rhymeInputField != null)
            {
                _rhymeInputField.SetTextWithoutNotify(string.Empty);
                _rhymeInputField.interactable = true;
                _rhymeInputField.readOnly = _useVoiceInput;
                if (_useVoiceInput)
                {
                    _rhymeInputField.DeactivateInputField();
                }
            }

            if (_submitButton != null)
            {
                _submitButton.interactable = true;
            }

            if (_useVoiceInput)
            {
                StartVoiceStandby();
            }
            else
            {
                RequestFocusInputFieldNextFrame();
            }
        }

        public void AddRhyme(string word)
        {
            TryAddRhyme(word);
        }

        public void SetInputPaused(bool paused)
        {
            if (_inputPaused == paused) return;
            _inputPaused = paused;
            if (paused)
            {
                StopRefocusCoroutine();
                _fieldWasInteractable = _rhymeInputField != null && _rhymeInputField.interactable;
                _submitWasInteractable = _submitButton != null && _submitButton.interactable;
                _pausedDraft = !_useVoiceInput && _rhymeInputField != null ? _rhymeInputField.text : string.Empty;
                CancelVoiceInput();
                if (_rhymeInputField != null)
                {
                    _rhymeInputField.DeactivateInputField();
                    _rhymeInputField.interactable = false;
                }
                if (_submitButton != null) _submitButton.interactable = false;
                return;
            }
            if (_rhymeInputField != null)
            {
                _rhymeInputField.SetTextWithoutNotify(_pausedDraft ?? string.Empty);
                _rhymeInputField.interactable = _allowInput && _fieldWasInteractable;
            }
            if (_submitButton != null) _submitButton.interactable = _allowInput && _submitWasInteractable;
            if (!_allowInput) return;
            if (_useVoiceInput) StartVoiceStandby();
            else RequestFocusInputFieldNextFrame();
        }

        public void CancelInput()
        {
            _allowInput = false;
            _inputPaused = false;
            StopRefocusCoroutine();
            CancelVoiceInput();
            if (_rhymeInputField != null)
            {
                _rhymeInputField.DeactivateInputField();
                _rhymeInputField.interactable = false;
            }
            if (_submitButton != null) _submitButton.interactable = false;
        }

        private void StartVoiceStandby()
        {
            _voiceStandbyCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            _microphoneRecorder.InitializeAndStartStandby(sampleRate: 24000);
            if (_useLiveTranscription) StartLiveTranscriptionSessionAsync(_voiceStandbyCts.Token).Forget();
        }

        public void RemoveRhyme(string word)
        {
            if (_inputPaused || !_allowInput || string.IsNullOrWhiteSpace(word))
            {
                return;
            }

            string trimmedWord = word.Trim();
            bool removed = _rhymes.Remove(trimmedWord);

            if (!removed)
            {
                return;
            }

            _uiManager?.ShowInputRhymes(_theme, _rhymes);
            RhymeRemoved?.Invoke(trimmedWord);

            if (!_useVoiceInput && _refocusInputAfterAdd)
            {
                RequestFocusInputFieldNextFrame();
            }
        }

        public void RemoveRhymeAt(int index)
        {
            if (_inputPaused || !_allowInput || index < 0 || index >= _rhymes.Count)
            {
                return;
            }

            string removedWord = _rhymes[index];
            _rhymes.RemoveAt(index);
            _uiManager?.ShowInputRhymes(_theme, _rhymes);
            RhymeRemoved?.Invoke(removedWord);

            if (!_useVoiceInput && _refocusInputAfterAdd)
            {
                RequestFocusInputFieldNextFrame();
            }
        }

        public IReadOnlyList<string> Submit()
        {
            _allowInput = false;
            StopRefocusCoroutine();
            CancelVoiceInput();

            if (_rhymeInputField != null)
            {
                _rhymeInputField.DeactivateInputField();
                _rhymeInputField.interactable = false;
            }

            if (_submitButton != null)
            {
                _submitButton.interactable = false;
            }

            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            return new List<string>(_rhymes);
        }

        public void SubmitInput()
        {
            if (_inputPaused || !_allowInput)
            {
                return;
            }

            if (!_useVoiceInput)
            {
                AddCurrentInputText();
            }

            IReadOnlyList<string> submittedRhymes = Submit();

            Submitted?.Invoke(submittedRhymes);

            if (_notifySubmitRequested)
            {
                SubmitRequested?.Invoke();
            }
        }

        #region 音声入力処理 (Space長押し)
        public void SetVoiceInput(bool useVoiceInput)
        {
            _useVoiceInput = useVoiceInput;
        }
        private void OnSpaceKeyDown()
        {
            if (_isTranscribing || _isVoiceRecording)
            {
                return;
            }

            _isVoiceRecording = true;
            _completedLiveTranscript = string.Empty;

            _voiceCts?.Cancel();
            _voiceCts?.Dispose();
            _voiceCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken,
                _voiceStandbyCts != null ? _voiceStandbyCts.Token : default);

            if (_rhymeInputField != null)
            {
                _rhymeInputField.text = _useLiveTranscription ? "..." : "[録音中... 話してください]";
            }

            _microphoneRecorder.BeginVoiceCapture();

            if (_useLiveTranscription)
            {
                if (_liveSession == null || !_liveSession.IsConnected)
                {
                    StartLiveTranscriptionSessionAsync(_voiceCts.Token).Forget();
                }
                else
                {
                    _liveSession.PrepareForNewSpeech();
                }
            }
        }

        private void OnSpaceKeyHold()
        {
            if (!_isVoiceRecording || !_useLiveTranscription || _liveSession == null)
            {
                return;
            }

            byte[] pcmChunk = _microphoneRecorder.GetNewAudioPcmChunk();
            if (pcmChunk != null && pcmChunk.Length > 0)
            {
                _liveSession.SendAudioChunkAsync(pcmChunk, _voiceCts.Token).Forget();
            }
        }

        private void OnSpaceKeyUp()
        {
            if (!_isVoiceRecording)
            {
                return;
            }

            _isVoiceRecording = false;

            if (_useLiveTranscription)
            {
                FinishLiveTranscriptionAsync(_voiceCts.Token).Forget();
            }
            else
            {
                FinishFileTranscriptionAsync(_voiceCts.Token).Forget();
            }
        }

        private async UniTaskVoid StartLiveTranscriptionSessionAsync(CancellationToken ct)
        {
            int generation = _voiceGeneration;
            if (ct.IsCancellationRequested || _inputPaused || !_allowInput) return;
            string apiKey = GetOpenAiApiKey();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                Debug.LogError($"[RhymeInputController] 環境変数 '{_apiKeyEnvironmentVariable}' が設定されていません．");
                if (_rhymeInputField != null)
                {
                    _rhymeInputField.text = "[APIキー未設定]";
                }
                return;
            }

            DisposeLiveSession();
            _liveSession = new OpenAiLiveTranscriptionSession(
                onDeltaReceived: liveText =>
                {
                    if (generation == _voiceGeneration && !_inputPaused && _allowInput
                        && _rhymeInputField != null && (_isVoiceRecording || _isTranscribing))
                    {
                        _rhymeInputField.text = liveText;
                    }
                },
                onCompleted: finalTranscript =>
                {
                    if (generation == _voiceGeneration && !_inputPaused) _completedLiveTranscript = finalTranscript;
                }
            );

            try
            {
                await _liveSession.ConnectAsync(apiKey, MicrophoneRecorder.TargetStreamingSampleRate, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested || generation != _voiceGeneration) return;
                Debug.LogError($"[RhymeInputController] gpt-live-transcribe 接続エラー: {ex.Message}");
                if (_rhymeInputField != null)
                {
                    _rhymeInputField.text = "[接続エラー]";
                }
            }
        }

        private async UniTaskVoid FinishFileTranscriptionAsync(CancellationToken ct)
        {
            int generation = _voiceGeneration;
            _isTranscribing = true;
            if (_rhymeInputField != null)
            {
                _rhymeInputField.text = "[文字起こし中...]";
            }

            try
            {
                float[] samples = _microphoneRecorder.EndVoiceCapture();
                if (samples == null || samples.Length == 0)
                {
                    ClearInputField();
                    return;
                }

                byte[] wavBytes = AudioClipToWav.EncodeToWav(samples, _microphoneRecorder.Channels, _microphoneRecorder.SampleRate);
                //string apiKey = GetOpenAiApiKey();
                string apiKey = ApiKeyConfig.Instance.ApiKey;

                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    Debug.LogError($"[RhymeInputController] 環境変数 '{_apiKeyEnvironmentVariable}' が設定されていません．");
                    if (_rhymeInputField != null)
                    {
                        _rhymeInputField.text = "[APIキー未設定]";
                    }
                    return;
                }

                string recognizedText = await OpenAiVoiceClient.TranscribeAudioAsync(
                    wavBytes,
                    apiKey,
                    model: "gpt-transcribe",
                    language: "ja",
                    ct: ct);

                if (!ct.IsCancellationRequested && generation == _voiceGeneration) HandleRecognizedText(recognizedText);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested || generation != _voiceGeneration) return;
                Debug.LogError($"[RhymeInputController] gpt-transcribe エラー: {ex}");
                if (_rhymeInputField != null)
                {
                    _rhymeInputField.text = "[認識エラー]";
                }
            }
            finally
            {
                if (generation == _voiceGeneration)
                {
                    _isTranscribing = false;
                    ClearInputField();
                }
            }
        }

        private async UniTaskVoid FinishLiveTranscriptionAsync(CancellationToken ct)
        {
            int generation = _voiceGeneration;
            _isTranscribing = true;
            try
            {
                if (_liveSession != null)
                {
                    byte[] remainingPcm = _microphoneRecorder.GetNewAudioPcmChunk();
                    if (remainingPcm != null && remainingPcm.Length > 0)
                    {
                        await _liveSession.SendAudioChunkAsync(remainingPcm, ct);
                    }

                    string resultText = await _liveSession.CommitAudioAndWaitResultAsync(timeoutSec: 3.0f, ct: ct);
                    if (!ct.IsCancellationRequested && generation == _voiceGeneration) HandleRecognizedText(resultText);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested || generation != _voiceGeneration) return;
                Debug.LogError($"[RhymeInputController] gpt-live-transcribe エラー: {ex}");
            }
            finally
            {
                if (generation == _voiceGeneration)
                {
                    _microphoneRecorder.EndVoiceCapture();
                    _isTranscribing = false;
                    ClearInputField();
                }
            }
        }

        private void HandleRecognizedText(string rawText)
        {
            if (_inputPaused || !_allowInput) return;
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return;
            }

            string[] tokens = rawText.Split(new[] { ' ', '　', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string token in tokens)
            {
                string sanitized = SanitizeText(token);
                if (!string.IsNullOrWhiteSpace(sanitized))
                {
                    TryAddRhyme(sanitized);
                }
            }
        }

        private static string SanitizeText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            var sb = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsPunctuation(c) || char.IsSymbol(c) || char.IsWhiteSpace(c))
                {
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private void CancelVoiceInput()
        {
            _voiceGeneration++;
            _isVoiceRecording = false;
            _isTranscribing = false;
            _voiceStandbyCts?.Cancel();
            _voiceStandbyCts?.Dispose();
            _voiceStandbyCts = null;

            _voiceCts?.Cancel();
            _voiceCts?.Dispose();
            _voiceCts = null;

            _microphoneRecorder.StopStandby();
            DisposeLiveSession();
        }

        private void DisposeLiveSession()
        {
            if (_liveSession != null)
            {
                _liveSession.Dispose();
                _liveSession = null;
            }
        }

        private string GetOpenAiApiKey()
        {
            string varName = string.IsNullOrWhiteSpace(_apiKeyEnvironmentVariable)
                ? "OPENAI_API_KEY"
                : _apiKeyEnvironmentVariable;

            string key = Environment.GetEnvironmentVariable(varName);
            if (string.IsNullOrWhiteSpace(key))
            {
                key = Environment.GetEnvironmentVariable(varName, EnvironmentVariableTarget.User);
            }
            if (string.IsNullOrWhiteSpace(key))
            {
                key = Environment.GetEnvironmentVariable(varName, EnvironmentVariableTarget.Machine);
            }
            return key;
        }

        private bool GetSpaceKeyDown()
        {
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null)
            {
                return UnityEngine.InputSystem.Keyboard.current.spaceKey.wasPressedThisFrame;
            }
#endif
            return UnityEngine.Input.GetKeyDown(KeyCode.Space);
        }

        private bool GetSpaceKey()
        {
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null)
            {
                return UnityEngine.InputSystem.Keyboard.current.spaceKey.isPressed;
            }
#endif
            return UnityEngine.Input.GetKey(KeyCode.Space);
        }

        private bool GetSpaceKeyUp()
        {
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null)
            {
                return UnityEngine.InputSystem.Keyboard.current.spaceKey.wasReleasedThisFrame;
            }
#endif
            return UnityEngine.Input.GetKeyUp(KeyCode.Space);
        }
        #endregion

        private void HandleInputSubmitted(string word)
        {
            if (_useVoiceInput)
            {
                return;
            }
            TryAddRhyme(word);
        }

        private void HandleInputValueChanged(string value)
        {
            if (_rhymeInputField == null || _rhymeInputField.textComponent == null)
            {
                return;
            }

            TMP_Text inputText = _rhymeInputField.textComponent;
            inputText.color = new Color32(50, 50, 50, 255);
            inputText.alpha = 1f;
            inputText.enabled = true;
            inputText.canvasRenderer.SetAlpha(1f);
            inputText.SetAllDirty();
            inputText.ForceMeshUpdate(ignoreActiveState: true, forceTextReparsing: true);
        }

        private void HandleInputEnded(string word)
        {
            if (_inputPaused || !_allowInput || _useVoiceInput)
            {
                return;
            }
            TryAddRhyme(word);
        }

        private void HandleInputRhymeRemoveAtRequested(int index)
        {
            RemoveRhymeAt(index);
        }

        private void AddCurrentInputText()
        {
            if (_useVoiceInput || _rhymeInputField == null)
            {
                return;
            }

            TryAddRhyme(_rhymeInputField.text);
        }

        private void TryAddRhyme(string word)
        {
            if (_inputPaused) return;
            if (!_allowInput || string.IsNullOrWhiteSpace(word))
            {
                _uiManager?.ShowRhymeInvalidInputVibration().Forget();   // TODO: キャンセル処理諸々ちゃんと考える
                if (!_useVoiceInput) RequestFocusInputFieldNextFrame();
                return;
            }

            string trimmedWord = word.Trim();

            if (_lastAddedFrame == Time.frameCount && _lastAddedWord == trimmedWord)
            {
                _uiManager?.ShowRhymeInvalidInputVibration().Forget();   // TODO: キャンセル処理諸々ちゃんと考える
                if (!_useVoiceInput) RequestFocusInputFieldNextFrame();
                return;
            }

            // 2026/07/11 ADD アルファベットが含まれる場合は除去
            if (!IsNonAlphabeticLettersOnly(trimmedWord))
            {
                _uiManager?.ShowRhymeInvalidInputVibration().Forget();   // TODO: キャンセル処理諸々ちゃんと考える
                if (!_useVoiceInput) RequestFocusInputFieldNextFrame();
                return;
            }

            _lastAddedFrame = Time.frameCount;
            _lastAddedWord = trimmedWord;

            _rhymes.Add(trimmedWord);

            if (_logRhymeInputDebug)
            {
                Debug.Log($"Rhyme added: {trimmedWord}. Count={_rhymes.Count}");
            }

            _uiManager?.ShowInputRhymes(_theme, _rhymes);
            RhymeAdded?.Invoke(trimmedWord);

            ClearInputField();

            if (!_useVoiceInput && _refocusInputAfterAdd)
            {
                RequestFocusInputFieldNextFrame();
            }
        }

        private void ClearInputField()
        {
            if (_rhymeInputField == null)
            {
                return;
            }

            _rhymeInputField.SetTextWithoutNotify(string.Empty);
        }

        private bool IsAnotherObjectSelected()
        {
            if (EventSystem.current == null || _rhymeInputField == null)
            {
                return false;
            }

            GameObject selectedObject = EventSystem.current.currentSelectedGameObject;
            return selectedObject != null && selectedObject != _rhymeInputField.gameObject;
        }

        private void RequestFocusInputFieldNextFrame()
        {
            if (_inputPaused || _useVoiceInput || !_allowInput || _rhymeInputField == null)
            {
                return;
            }

            StopRefocusCoroutine();
            _refocusCoroutine = StartCoroutine(FocusInputFieldNextFrame());
        }

        private IEnumerator FocusInputFieldNextFrame()
        {
            yield return null;

            if (!_inputPaused && _allowInput && !_useVoiceInput)
            {
                FocusInputField();
            }

            _refocusCoroutine = null;
        }

        private void FocusInputField()
        {
            if (_inputPaused || _useVoiceInput || _rhymeInputField == null || !_rhymeInputField.interactable)
            {
                return;
            }

            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(_rhymeInputField.gameObject);
            }

            _rhymeInputField.Select();
            _rhymeInputField.ActivateInputField();
        }

        private void StopRefocusCoroutine()
        {
            if (_refocusCoroutine == null)
            {
                return;
            }

            StopCoroutine(_refocusCoroutine);
            _refocusCoroutine = null;
        }

        /// <summary>
        /// 入力文字列が，ASCII英字を除くUnicode上の文字のみで構成されているかを返します．
        /// </summary>
        /// <param name="word">判定する文字列</param>
        /// <returns>
        /// ひらがな，カタカナ，漢字などの文字だけならtrue，
        /// 英字，数字，記号，空白，絵文字などを含む場合はfalse
        /// </returns>
        private static bool IsNonAlphabeticLettersOnly(string word)
        {
            /* MEMO 
                C#では string を char[] で扱えるが， 文字コードを UTF-16 で扱うらしい （出典： https://learn.microsoft.com/en-us/dotnet/standard/base-types/character-encoding-introduction ） 
                UTF-16 は 2byte または 4byte の可変長文字コードであり， 4byte の場合は2つ連続した char として扱う 
                ここで， 4byte のとき surrogate pairs によって文字を表現し， high surrogate と low surrogate に分けられる
            */
            if (string.IsNullOrEmpty(word))
            {
                return false;
            }

            // 「が」と「か + 結合濁点」などの表現を可能な限り統一する
            word = word.Normalize(NormalizationForm.FormC);

            for (int i = 0; i < word.Length;)
            {
                int codePoint;

                if (char.IsHighSurrogate(word[i]))
                {
                    if (i + 1 >= word.Length || !char.IsLowSurrogate(word[i + 1]))
                    {
                        return false;
                    }

                    codePoint = char.ConvertToUtf32(word[i], word[i + 1]);
                }
                else if (char.IsLowSurrogate(word[i]))
                {
                    return false;
                }
                else
                {
                    codePoint = word[i];
                }

                // ASCII英字を除外する
                if (codePoint is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
                {
                    return false;
                }

                UnicodeCategory category =
                    CharUnicodeInfo.GetUnicodeCategory(word, i);

                if (!IsLetterCategory(category))
                {
                    return false;
                }

                i += codePoint > 0xFFFF ? 2 : 1;
            }

            return true;

            bool IsLetterCategory(UnicodeCategory category)
            {
                return category is
                    //UnicodeCategory.UppercaseLetter or
                    //UnicodeCategory.LowercaseLetter or
                    UnicodeCategory.TitlecaseLetter or
                    UnicodeCategory.ModifierLetter or
                    UnicodeCategory.OtherLetter;
            }
        }
    }
}
