using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using Unity.InferenceEngine;

namespace CharacterChat
{
    [RequireComponent(typeof(ChatView))]
    [DefaultExecutionOrder(200)]
    public sealed class ChatConnection : MonoBehaviour
    {
        public TextAsset slavicArtists;
        [Serializable] sealed class ArtistList { public string[] artists; }
        string[] slavicNames = Array.Empty<string>();

        public string endpoint = "http://127.0.0.1:8081/v1/chat/completions";
        public string model = "qwen3-4b";
        public ModelAsset artistEncoder;
        public TextAsset artistCatalogue;
        [Min(32)] public int maxTokens = 512;
        [Range(0f, 2f)] public float temperature = 0.85f;
        public string characterId = "yuzu";
        public bool warmUpOnStart = true;
        [TextArea] public string introduction = "好きなバンドある？ 私ロックだけは詳しいんだ";

        public ArtistMemory Artists { get; private set; }
        readonly RecommendationSession session = new RecommendationSession();
        ChatView view;
        ConversationMemory conversation;
        ArtistNameIndex names;
        LlamaClient llm, warming;
        ArtistRecommender recommender;
        LocalServerManager servers;
        string persona;
        bool ready;

        void OnEnable()
        {
            view = GetComponent<ChatView>();
            if (view.profile == null) return;
            view.MessageSubmitted += Submit;
            view.ReactionSelected += React;
            view.AddArtistRequested += AddArtist;
            view.NextArtistRequested += NextArtist;
            view.ChatResetRequested += ResetChat;
            view.MemoryResetRequested += ResetMemory;
            StartCoroutine(Connect());
        }

        void OnDisable()
        {
            ready = false;
            StopAllCoroutines();
            llm?.Cancel();
            warming?.Cancel();
            recommender?.Dispose();
            recommender = null;

            servers?.Dispose();
            servers = null;

            if (view == null) return;
            view.MessageSubmitted -= Submit;
            view.ReactionSelected -= React;
            view.AddArtistRequested -= AddArtist;
            view.NextArtistRequested -= NextArtist;
            view.ChatResetRequested -= ResetChat;
            view.MemoryResetRequested -= ResetMemory;
            view.SetCapabilities(false, false);
            view.SetBusy(false);
        }

        IEnumerator Connect()
        {
            ready = false;
            view.SetCapabilities(false, false);
            view.ResetDisplay(introduction);
            view.SetBusy(true);
            view.SetStatus("■ Unity内の推薦モデルを読み込み中…");
            string error = null;
            try
            {
                if (string.IsNullOrWhiteSpace(characterId) || characterId.Any(c =>
                    !(c >= 'a' && c <= 'z') && !(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9') && c != '_' && c != '-'))
                    throw new ArgumentException("Character Idは半角英数字・_・-で指定してください。");
                string local = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "LocalAI"));
                persona = File.ReadAllText(Path.Combine(local, "persona", "system_prompt.txt"), Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(persona)) throw new IOException("ペルソナが空です。");
                string memory = Path.Combine(Application.persistentDataPath, "characters", characterId, "memory");
                Artists = new ArtistMemory(memory);
                conversation = new ConversationMemory(memory);
                recommender?.Dispose();
                recommender = new ArtistRecommender(artistEncoder, artistCatalogue);
                names = recommender.Names;

                session.Reset(clearLikes: true);

                foreach (string savedArtist in Artists.LikedArtists())
                {
                    if (names.TryResolve(savedArtist, out string canonical))
                        session.AddLikedArtist(canonical);
                }

                slavicNames = slavicArtists == null ? Array.Empty<string>()
                    : JsonUtility.FromJson<ArtistList>(slavicArtists.text)?.artists ?? 
                Array.Empty<string>();
                
                llm = new LlamaClient(endpoint, model, maxTokens, temperature);
                servers ??= new LocalServerManager(local, model,
                    Path.Combine(Application.persistentDataPath, "server-logs"));
                Debug.Log("記憶の保存先: " + memory, this);
            }
            catch (Exception exception) { error = exception.Message; }
            if (error == null)
                yield return servers.EnsureReady(endpoint, view.SetStatus, value => error = value);
            if (error == null) yield return llm.CheckConnection(value => error = value);
            if (error != null)
            {
                servers?.Dispose(); servers = null;
                recommender?.Dispose(); recommender = null;
                Debug.LogWarning(error, this);
                view.SetBusy(false);
                view.SetStatus(error + "。チャットリセットで再試行できます。");
                yield break;
            }
            if (warmUpOnStart)
            {
                view.SetStatus("■ Qwenの事前処理中…");
                warming = new LlamaClient(endpoint, model, 512);
                yield return warming.Send(new[]
                {
                    new ChatMessage("system", RecommendationFlow.SystemPrompt(persona)),
                    new ChatMessage("user", "準備確認。『準備できた』とだけ返して。")
                }, _ => { }, value => Debug.LogWarning("事前処理: " + value, this));
            }
            ready = true;
            view.SetCapabilities(true, true);
            ResetChat();
        }

        void Submit(string text)
        {
            if (!ready || session.Phase != RecommendationPhase.ArtistInput) return;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 25) { view.SetStatus("入力は25文字以内にしてください。"); return; }
            view.AppendMessage("user", text);
            if (RecommendationFlow.IsExplanationRequest(text))
            {
                if (session.Current != null && session.CancelAdding())
                    ExplainCurrent(text);
                else RecordSimple(text, "どのアーティストのこと？ 名前を教えてよ。");
                return;
            }
            string artist = null;
            string[] extracted = names.FindArtists(text);
            if (extracted.Length > 1) { RecordSimple(text, "一組ずつ教えてよ。まずはどっちから探す？"); return; }
            if (names.IsArtistOnly(text)) artist = extracted.FirstOrDefault();
            else if (names.TryReadStatement(text, out string found, out string fact) && (fact == "好き" || fact == "大好き")) artist = found;
            if (artist == null)
            {
                if (names.TryReadStatement(text, out string namedArtist, out string knowledge))
                {
                    if (knowledge == "知らない" && session.Current != null
                        && namedArtist.Equals(session.Current.artist, StringComparison.OrdinalIgnoreCase)
                        && session.CancelAdding()) ExplainCurrent(text);
                    else RecordSimple(text, "好きなバンドを一組、名前だけでも教えてよ。");
                }
                else if (extracted.Length == 1)
                    RecordSimple(text, "名前は分かったよ。好きなバンドとして追加するなら、名前だけで教えてよ。");
                else RecordSimple(text, RecommendationFlow.UnknownArtistReply);
                return;
            }
            try
            {
                // 「好きなバンド」の質問への回答として、正式名を確認した一組だけを記録する。
                Artists.SetPreference(artist, ArtistPreference.Like, "好きなバンド入力への回答: " + text);
            }
            catch (Exception exception) { StorageError(exception); return; }
            session.AddLikedArtist(artist);
            session.BeginRequest();
            ApplyMode();
            StartCoroutine(Recommend(text));
        }

        void AddArtist()
        {
            if (ready && session.CancelAdding())
            {
                view.ClearArtistInput();
                view.AppendMessage("user", "追加をやめる");
                RecordSimple("追加をやめる（対象: " + session.Current.artist + "）", "じゃ、さっきの候補の話に戻ろっか。");
                ApplyMode();
                return;
            }
            if (!ready || !session.BeginAdding()) return;
            view.AppendMessage("user", "追加する");
            RecordSimple("追加する", "ほかにも好きなバンドがあるんだ？ じゃあ教えてよ。");
            ApplyMode();
            view.FocusArtistInput();
        }

        void React(RecommendationReaction reaction)
        {
            if (ready && reaction == RecommendationReaction.Unfamiliar)
            {
                ExplainCurrent("知らない", true);
                return;
            }
            if (!ready || !session.TryReact(reaction, out var target, out string id)) return;
            string label = reaction == RecommendationReaction.Like ? "好き" : reaction == RecommendationReaction.Dislike ? "好みじゃない" : "知らない";
            view.AppendMessage("user", label);
            view.SetPortrait(reaction == RecommendationReaction.Dislike ? "frown" : "smirk", false);
            try
            {
                Artists.RecordReaction(id, reaction);
            }
            catch (Exception exception) { StorageError(exception); return; }
            ApplyMode();
            StartCoroutine(Recommend(label + "（対象: " + target.artist + "）"));
        }

        void ExplainCurrent(string userText, bool appendUser = false)
        {
            if (!session.TryReact(RecommendationReaction.Unfamiliar, out var target, out string id)) return;
            if (appendUser) view.AppendMessage("user", userText);
            try { Artists.RecordReaction(id, RecommendationReaction.Unfamiliar); }
            catch (Exception exception) { StorageError(exception); return; }
            RecordSimple(userText + "（対象: " + target.artist + "）", RecommendationFlow.DescribeCurrent(target));
            ApplyMode();
        }

        void NextArtist()
        {
            if (!ready || !session.TryNext(out var target, out _)) return;
            view.AppendMessage("user", "次の候補");
            ApplyMode();
            StartCoroutine(Recommend("次の候補（前の対象: " + target.artist + "）"));
        }

        IEnumerator Recommend(string userEvent)
        {
            view.SetBusy(true);
            var anchors = session.Anchors;
            ArtistRecommendationResponse response = null;
            try { response = recommender.Recommend(anchors, Artists.ExcludedArtists(),5); }
            catch (Exception exception) { RequestFailed(exception.Message); yield break; }
            if (!response.ok) { RequestFailed(response.message); yield break; }
            string[] inputs = response.inputs ?? anchors;


            var candidates = response.recommendations.Take(5)
                .Where(item => RecommendationFlow.ValidCandidate(item, inputs, names)).ToArray();

            var candidate = candidates.FirstOrDefault(item => 
            slavicNames.Contains(item.artist))
                ?? candidates.FirstOrDefault();

            if (candidate == null)
            {
                RequestFailed("■ 候補なし：別のアーティストを追加できます");
                yield break;
            }
            var recentReplies = conversation.RecentMessages(2)
                .Where(message => message.role == "assistant")
                .Select(message => message.content)
                .ToArray();

            var messages = RecommendationFlow.BuildMessages(
                persona, userEvent, inputs, candidate);

            llm = new LlamaClient(endpoint, model, maxTokens, temperature);

            string reply = null;
            string error = null;

            yield return llm.Send(messages.ToArray(), value => reply = value, value => error = value);
            if (error != null) { RequestFailed(error); yield break; }

            ShowReply(reply);
            view.AppendMessage("assistant", "今回の候補：" + candidate.artist);

            try
            {
                string id = Guid.NewGuid().ToString("N");
                Artists.RecordRecommendationShown(id, candidate.artist);
                conversation.RecordTurn(userEvent, reply);
                session.Show(candidate, id);
            }
            catch (Exception exception) { StorageError(exception); yield break; }
            ApplyMode();
        }

        void RecordSimple(string userEvent, string reply)
        {
            ShowReply(reply);
            try { conversation.RecordTurn(userEvent, reply); }
            catch (Exception exception) { StorageError(exception); }
        }

        void ShowReply(string reply)
        {
            view.SetPortrait(RecommendationFlow.ExpressionFor(reply), false);
            view.AppendReply(reply);
        }

        void RequestFailed(string error)
        {
            session.RetryInput();
            ApplyMode();
            if (ready) view.SetStatus(error);
            view.FocusArtistInput();
        }

        void ApplyMode()
        {
            if (!ready) return;
            view.SetRecommendationMode(session.Phase == RecommendationPhase.ArtistInput,
                session.Phase == RecommendationPhase.Choosing, session.Adding, session.Explained);
            view.SetStatus("■ 推薦モデル: Ready");
            view.SetBusy(session.Phase == RecommendationPhase.Busy);
        }

        void ResetChat()
        {
            if (!ready) { StartCoroutine(Connect()); return; }
            session.Reset(clearLikes: false);
            conversation.ResetChat();
            view.ResetDisplay(introduction);
            ApplyMode();
            view.FocusArtistInput();
        }

        void ResetMemory()
        {
            if (!ready) return;
            try { Artists.Clear(); conversation.ClearSavedHistory(); }
            catch (Exception exception) { StorageError(exception); return; }
            session.Reset(clearLikes: true);
            ResetChat();
        }

        void StorageError(Exception exception)
        {
            ready = false;
            view.SetCapabilities(false, false);
            view.SetBusy(false);
            view.SetStatus("記憶の読み書きに失敗しました。保存先を確認してください。");
            Debug.LogWarning(exception.Message, this);
        }
    }
}
