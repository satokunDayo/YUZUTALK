using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace CharacterChat
{
    // 表示と操作通知だけを担当。推薦先や記憶の更新はChatConnectionが管理する。
    [RequireComponent(typeof(UIDocument))]
    [DefaultExecutionOrder(100)]
    public sealed class ChatView : MonoBehaviour
    {

        public CharacterProfile profile;
        public event Action<string> MessageSubmitted;
        public event Action<RecommendationReaction> ReactionSelected;
        public event Action AddArtistRequested;
        public event Action NextArtistRequested;
        public event Action ChatResetRequested, MemoryResetRequested, ExitRequested;
        VisualElement root, dialog, inputFrame;
        ScrollView log;
        TextField input;
        Image portrait;
        Label status, memory;
        Button send, resetChat, resetMemory, exit, cancel, confirm;
        Button like, dislike, unknown, add;
        Font runtimeFont;
        bool canChat, canRemember, busy, hasHistory;
        bool acceptingArtist = true, choicesAvailable, addingArtist;
        bool explanationShown;
        string idleStatus = "準備中…";

        void OnEnable()
        {
            root = GetComponent<UIDocument>().rootVisualElement;
            if (profile == null || root.Q<VisualElement>("app") == null)
            {
                Debug.LogError("ChatView requires a profile and Chat.uxml on its UIDocument.", this);
                return;
            }
            root.style.flexGrow = 1;

            root.Query<VisualElement>(className: "pixel-panel")
                .ForEach(PixelFrame.Attach);

            root.Q<Label>("app-title").text = profile.DisplayTitle;
            root.Q<Label>("character-name").text = profile.characterName;
            log = root.Q<ScrollView>("chat-log");
            input = root.Q<TextField>("message-input");
            input.maxLength = -1;
            inputFrame = root.Q<VisualElement>("input-frame");
            portrait = root.Q<Image>("portrait");
            status = root.Q<Label>("status-text");
            memory = root.Q<Label>("memory-status");
            dialog = root.Q<VisualElement>("reset-dialog");
            send = root.Q<Button>("send");
            resetChat = root.Q<Button>("reset-chat");
            resetMemory = root.Q<Button>("reset-memory");
            exit = root.Q<Button>("end-chat");
            cancel = root.Q<Button>("cancel-reset");
            confirm = root.Q<Button>("confirm-reset");
            like = root.Q<Button>("choice-like");
            dislike = root.Q<Button>("choice-dislike");
            unknown = root.Q<Button>("choice-unknown");
            add = root.Q<Button>("choice-add");

            send.clicked += Send;
            resetChat.clicked += ResetChat;
            resetMemory.clicked += ShowResetDialog;
            exit.clicked += RequestExit;
            cancel.clicked += HideResetDialog;
            confirm.clicked += ConfirmReset;
            like.clicked += ChooseLike;
            dislike.clicked += ChooseDislike;
            unknown.clicked += ChooseUnknown;
            add.clicked += AddArtist;
            var font = profile.font;
            if (font == null)
            {
                runtimeFont = Font.CreateDynamicFontFromOSFont(new[] { "MS Gothic", "Yu Gothic", "Arial" }, 28);
                font = runtimeFont;
            }
            if (font != null) root.style.unityFontDefinition = FontDefinition.FromFont(font);
            log.verticalScroller.lowButton.text = "▲";
            log.verticalScroller.highButton.text = "▼";
            busy = false;
            ResetDisplay();
            SetCapabilities(false, false);
        }

        void OnDisable()
        {
            if (send != null) send.clicked -= Send;
            if (resetChat != null) resetChat.clicked -= ResetChat;
            if (resetMemory != null) resetMemory.clicked -= ShowResetDialog;
            if (exit != null) exit.clicked -= RequestExit;
            if (cancel != null) cancel.clicked -= HideResetDialog;
            if (confirm != null) confirm.clicked -= ConfirmReset;
            if (like != null) like.clicked -= ChooseLike;
            if (dislike != null) dislike.clicked -= ChooseDislike;
            if (unknown != null) unknown.clicked -= ChooseUnknown;
            if (add != null) add.clicked -= AddArtist;
            if (runtimeFont != null) Destroy(runtimeFont);
        }

        public void SetCapabilities(bool chat, bool persistentMemory)
        {
            canChat = chat;
            canRemember = persistentMemory;
            Refresh();
        }

        public void SetBusy(bool value)
        {
            busy = value;
            Refresh();
        }

        public void SetStatus(string text)
        {
            idleStatus = text;
            if (status != null) status.text = text;
        }

        public void SetRecommendationMode(bool acceptingInput, bool canChoose, bool isAdding = false, bool hasExplanation = false)
        {
            acceptingArtist = acceptingInput;
            choicesAvailable = canChoose;
            addingArtist = isAdding;
            explanationShown = hasExplanation;
            Refresh();
        }

        public void FocusArtistInput() { if (canChat && !busy && acceptingArtist) input.Focus(); }

        public void ClearArtistInput()
        {
            input.Blur();
            input.SelectRange(0, 0);
            input.SetValueWithoutNotify("");
        }

        public void SetPortrait(string expression, bool drunk)
        {
            if (portrait != null && profile != null)
                portrait.image = profile.Portrait(expression, drunk) ?? profile.neutralNormal;
        }

        public void AppendMessage(string role, string text)
        {
            if (log == null || string.IsNullOrWhiteSpace(text)) return;
            if (role != "user" && role != "assistant") return;
            bool user = role == "user";
            var row = new VisualElement();
            row.AddToClassList("message-row");
            if (user) row.AddToClassList("user");
            var bubble = new VisualElement();
            bubble.AddToClassList("bubble");
            bubble.AddToClassList("pixel-panel");
            PixelFrame.Attach(bubble);
            var tail = new VisualElement();
            tail.AddToClassList("bubble-tail");
            PixelFrame.Tail(tail, user);
            var label = new Label(text) { enableRichText = false };
            label.AddToClassList("message-text");
            var underline = new VisualElement();
            underline.AddToClassList("bubble-underline");
            bubble.Add(tail);
            bubble.Add(label);
            bubble.Add(underline);
            row.Add(bubble);
            log.Add(row);
            if (user) hasHistory = true;
            log.schedule.Execute(() =>
                {
                    if (row.parent == log.contentContainer)
                        log.ScrollTo(row);
                }).ExecuteLater(1);
            
            RefreshMemory();
        }

        public void AppendReply(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;

            const int MaxBubbleLength = 150;

            while (text.Length > MaxBubbleLength)
            {
                int cut = MaxBubbleLength;

                // 後ろから探して、最後の句点・改行を使う
                for (int i = MaxBubbleLength - 1; i >= 0; i--)
                {
                    if (text[i] == '。' || text[i] == '\n')
                    {
                        cut = i + 1;
                        break;
                    }
                }

                // 絵文字などのサロゲートペアを途中で切らない
                if (char.IsHighSurrogate(text[cut - 1])
                    && char.IsLowSurrogate(text[cut]))
                    cut--;

                AppendMessage("assistant", text.Substring(0, cut));
                text = text.Substring(cut);
            }

            // 残りの150文字以内を表示
            AppendMessage("assistant", text);
        }


        public void ResetDisplay(string greeting = null)
        {
            log.Clear();
            input.Blur();
            input.SelectRange(0, 0);
            input.SetValueWithoutNotify("");
            hasHistory = false;
            HideResetDialog();
            SetPortrait("smirk", false);
            AppendReply(greeting ?? profile.greeting);
        }

        void Send()
        {
            if (!canChat || busy || !acceptingArtist
                || MessageSubmitted == null) return;

            if (!string.IsNullOrEmpty(Input.compositionString))
            {
                SetStatus("日本語の変換を確定してから送信してください。");
                return;
            }

            string message = input.value.Trim();
            if (message.Length == 0) return;

            if (message.Length > 25)
            {
                SetStatus("入力は25文字以内にしてください。");
                return;
            }

            input.Blur();
            input.SelectRange(0, 0);
            input.SetValueWithoutNotify("");
            MessageSubmitted.Invoke(message);
        }

        void ChooseLike() { Choose(RecommendationReaction.Like); }
        void ChooseDislike() { Choose(RecommendationReaction.Dislike); }
        void ChooseUnknown()
        {
            if (explanationShown)
            {
                if (canChat && !busy && choicesAvailable) NextArtistRequested?.Invoke();
            }
            else Choose(RecommendationReaction.Unfamiliar);
        }
        void Choose(RecommendationReaction reaction)
        {
            if (canChat && !busy && choicesAvailable) ReactionSelected?.Invoke(reaction);
        }
        void AddArtist()
        {
            if (!canChat || busy) return;
            if (choicesAvailable || addingArtist) AddArtistRequested?.Invoke();
        }

        void ResetChat()
        {
            if (busy) return;
            if (ChatResetRequested != null) ChatResetRequested.Invoke();
            else ResetDisplay();
        }

        void ShowResetDialog() { if (canRemember && !busy) dialog.RemoveFromClassList("hidden"); }
        void HideResetDialog() { if (dialog != null) dialog.AddToClassList("hidden"); }
        void ConfirmReset() { HideResetDialog(); if (canRemember && !busy) MemoryResetRequested?.Invoke(); }

        void RequestExit()
        {
            if (busy) return;
            if (ExitRequested != null) { ExitRequested.Invoke(); return; }
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void Refresh()
        {
            if (send == null) return;
            bool enabledInput = canChat && !busy && acceptingArtist;
            input.SetEnabled(enabledInput);
            send.SetEnabled(enabledInput);
            inputFrame?.EnableInClassList("input-locked", !enabledInput);
            input.textEdition.placeholder = enabledInput ? "アーティスト名を入力…"
                : "アーティストを追加する場合は「追加する」を押してください";
            if (like != null) like.SetEnabled(canChat && !busy && choicesAvailable);
            if (dislike != null) dislike.SetEnabled(canChat && !busy && choicesAvailable);
            if (unknown != null)
            {
                unknown.SetEnabled(canChat && !busy && choicesAvailable);
                unknown.Q<Label>().text = explanationShown ? "次の候補" : "知らない";
                unknown.tooltip = explanationShown ? "別の候補を見たい時に押してください" : "表示中のアーティストを短く説明します";
            }
            if (add != null)
            {
                add.SetEnabled(canChat && !busy && (choicesAvailable || addingArtist));
                add.EnableInClassList("is-selected", addingArtist);
                add.tooltip = addingArtist ? "もう一度押すと、元の候補への選択に戻ります" : "好きなアーティストをもう一組追加します";
            }
            resetChat.SetEnabled(!busy);
            resetMemory.SetEnabled(canRemember && !busy);
            exit.SetEnabled(!busy);
            status.text = busy ? "■ " + profile.thinkingMessage : idleStatus;
            RefreshMemory();
        }

        void RefreshMemory()
        {
            if (memory != null) memory.text = $"メモリ: {(canRemember ? "ON" : "OFF")} ｜ 会話履歴: {(hasHistory ? "あり" : "なし")}";
        }
    }
}
