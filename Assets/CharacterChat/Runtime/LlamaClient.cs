using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace CharacterChat
{
    [Serializable]
    public sealed class ChatMessage
    {
        public string role, content;
        public ChatMessage(string role, string content)
        {
            this.role = role;
            this.content = content;
        }
    }

    // HTTP通信だけを担当。人物像・会話履歴・画面は呼び出し側が管理する。
    public sealed class LlamaClient
    {
        readonly string endpoint, healthUrl, model;
        readonly int maxTokens;
        readonly float temperature;
        UnityWebRequest active;

        public LlamaClient(string endpoint, string model, int maxTokens, float temperature = 0.85f)
        {
            this.endpoint = endpoint;
            this.model = model;
            this.maxTokens = maxTokens;
            this.temperature = Mathf.Clamp(temperature, 0f, 2f);
            healthUrl = new Uri(endpoint).GetLeftPart(UriPartial.Authority) + "/health";
        }

        public IEnumerator CheckConnection(Action<string> onError)
        {
            using (var request = UnityWebRequest.Get(healthUrl))
            {
                active = request;
                request.timeout = 5;
                yield return request.SendWebRequest();
                active = null;
                if (request.result != UnityWebRequest.Result.Success)
                    onError($"LLM未接続・準備中 (HTTP {request.responseCode})");
            }
        }

        public IEnumerator Send(ChatMessage[] messages, Action<string> onReply, Action<string> onError)
        {
            var body = new ChatRequest { model = model, messages = messages, max_tokens = maxTokens, temperature = temperature };
            Debug.Log("LLM送信:\n" + JsonUtility.ToJson(body, true));
            using (var request = UnityWebRequest.Post(endpoint, JsonUtility.ToJson(body), "application/json"))
            {
                active = request;
                request.timeout = 180;
                yield return request.SendWebRequest();
                active = null;
                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError($"LLM通信に失敗しました (HTTP {request.responseCode})");
                    yield break;
                }
                ChatResponse response = null;
                try { response = JsonUtility.FromJson<ChatResponse>(request.downloadHandler.text); }
                catch (ArgumentException) { }
                var choice = response?.choices != null && response.choices.Length > 0
                    ? response.choices[0] : null;

                if (choice?.finish_reason == "length")
                {
                    Debug.LogWarning("LLMの途中出力: " + request.downloadHandler.text);
                    onError("返答が生成上限で途中終了しました。");
                    yield break;
                }
                string reply = choice?.message?.content;
                if (string.IsNullOrWhiteSpace(reply))
                {
                    onError("LLMから有効な返答を取得できませんでした。");
                    yield break;
                }
                onReply(reply.Trim());
            }
        }

        public void Cancel()
        {
            if (active == null) return;
            active.Abort();
            active.Dispose();
            active = null;
        }

        [Serializable]
        sealed class ChatRequest
        {
            public string model;
            public ChatMessage[] messages;
            public int max_tokens;
            public bool stream = false, cache_prompt = true;
            public float temperature, top_p = 0.9f, min_p = 0f;
            public int top_k = 20;
            public TemplateOptions chat_template_kwargs = new TemplateOptions();
        }

        [Serializable]
        sealed class TemplateOptions { public bool enable_thinking = false; }

        [Serializable]
        sealed class ChatResponse { public Choice[] choices = null; }

        [Serializable]
        sealed class Choice
        {
            public ChatMessage message = null;
            public string finish_reason = null;
        }
    }
}
