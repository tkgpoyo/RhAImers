using Cysharp.Threading.Tasks;
using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using UnityEngine;
using RhAImers.Core;

namespace RhAImers.VerseGeneration
{
    /// <summary>
    /// Calls the OpenAI (ChatGPT) Chat Completions API.
    /// </summary>
    public class LlmClient
    {
        // 既定の Timeout は 100 秒．通信断で応答が返らないとその間ずっと待ち続けるため短くする
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

        private const string Endpoint = "https://api.openai.com/v1/chat/completions";

        private const string DefaultModel = "gpt-6-luna";

        // レイテンシ削減のため推論を無効化する．
        // 指定できる値はモデルによって異なる (例: gpt-5 は "minimal"，新しいモデルは "none")．
        // 推論非対応モデル (gpt-4.1 系など) を使う場合は null にすること．
        private const string DefaultReasoningEffort = "none";

        private const string ApiKeyEnvironmentVariable = "OPENAI_API_KEY";

        private readonly string _apiKey;
        private readonly string _model;
        private readonly string _reasoningEffort;

        private LlmClient(string apiKey, string model = DefaultModel, string reasoningEffort = DefaultReasoningEffort)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new ArgumentException("API key must not be empty.", nameof(apiKey));
            _apiKey          = apiKey;
            _model           = model;
            _reasoningEffort = reasoningEffort;
        }

        /// <summary>
        /// Builds a client using the OpenAI API key stored in <see cref="ApiKeyConfig"/>.
        /// </summary>
        public static LlmClient CreateFromEnvironment(string model = DefaultModel, string reasoningEffort = DefaultReasoningEffort)
        {
            //var apiKey = Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable, EnvironmentVariableTarget.User);
            var apiKey = ApiKeyConfig.Instance.ApiKey;          // 2026/07/04 ota Change to use ScriptableObject for API key storage instead of environment variable
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException(
                    "OpenAI API key is not set. " +
                    "Set it in Resources/Configs/ApiKeyConfig before starting the game.");
            }

            return new LlmClient(apiKey, model, reasoningEffort);
        }

        public async UniTask<string> Request(string prompt, CancellationToken ct = default)
        {
            await BattlePauseClock.WaitAsync(ct);
            // オフラインなら接続を試みずに即失敗させる
            if (Application.internetReachability == NetworkReachability.NotReachable)
                throw new HttpRequestException("[LlmClient] Network is not reachable.");

            var body    = BuildRequestBody(prompt);
            var content = new StringContent(body, Encoding.UTF8, "application/json");

            using (var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = content })
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

                using var response = await Http.SendAsync(request, ct);
                var responseBody = await response.Content.ReadAsStringAsync();
                await BattlePauseClock.WaitAsync(ct);

                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException($"[LlmClient] API error {(int)response.StatusCode}: {responseBody}");
                }

                return ExtractText(responseBody);
            }
        }

        private string BuildRequestBody(string prompt)
        {
            var reasoning = string.IsNullOrEmpty(_reasoningEffort)
                ? string.Empty
                : $",\"reasoning_effort\":\"{_reasoningEffort}\"";

            // {"model":"...","messages":[{"role":"user","content":"..."}],"reasoning_effort":"..."}
            return $"{{\"model\":\"{Escape(_model)}\"," +
                   $"\"messages\":[{{\"role\":\"user\",\"content\":\"{Escape(prompt)}\"}}]" +
                   $"{reasoning}}}";
        }

        private static string Escape(string s)
        {
            return s
                .Replace("\\", "\\\\")
                .Replace("\"",  "\\\"")
                .Replace("\n",  "\\n")
                .Replace("\r",  "\\r")
                .Replace("\t",  "\\t");
        }

        private static string ExtractText(string json)
        {
            var response = JsonUtility.FromJson<ChatCompletionResponse>(json);
            if (response?.choices == null || response.choices.Length == 0)
                return string.Empty;

            return response.choices[0]?.message?.content ?? string.Empty;
        }

        // ---- OpenAI Chat Completions response shape ----

        [Serializable]
        private class ChatCompletionResponse
        {
            public Choice[] choices;
        }

        [Serializable]
        private class Choice
        {
            public Message message;
        }

        [Serializable]
        private class Message
        {
            public string content;
        }
    }
}
