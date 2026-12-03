using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace CharacterChat
{
    // 直近25往復を保持。保存した全文と、LLMへ送る直近の会話は別に扱う。
    public sealed class ConversationMemory
    {
        const int Capacity = 25;
        readonly string path;
        readonly List<Turn> turns = new List<Turn>();
        string sessionId = Guid.NewGuid().ToString("N");

        public ConversationMemory(string folder)
        {
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, "chat_history.jsonl");
        }

        public void RecordTurn(string user, string assistant)
        {
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(assistant))
                throw new ArgumentException("会話の両方の発言が必要です。");
            var turn = new Turn
            {
                sessionId = sessionId,
                recordedAt = DateTime.UtcNow.ToString("O"),
                user = user,
                assistant = assistant
            };
            File.AppendAllText(path, JsonUtility.ToJson(turn) + "\n", new UTF8Encoding(false));
            turns.Add(turn);
            if (turns.Count > Capacity) turns.RemoveAt(0);
        }

        public ChatMessage[] RecentMessages(int count = 5)
        {
            if (count < 1 || count > Capacity) throw new ArgumentOutOfRangeException(nameof(count));
            var messages = new List<ChatMessage>();
            for (int i = Math.Max(0, turns.Count - count); i < turns.Count; i++)
            {
                messages.Add(new ChatMessage("user", turns[i].user));
                messages.Add(new ChatMessage("assistant", turns[i].assistant));
            }
            return messages.ToArray();
        }

        // チャットリセットでは、過去の保存ログは消さない。
        public void ResetChat()
        {
            turns.Clear();
            sessionId = Guid.NewGuid().ToString("N");
        }

        public void ClearSavedHistory()
        {
            if (File.Exists(path)) File.Delete(path);
            ResetChat();
        }

        [Serializable]
        sealed class Turn
        {
            public string sessionId, recordedAt, user, assistant;
        }
    }
}
