using System;
using System.Collections.Generic;
using System.Linq;

namespace CharacterChat
{
    public enum RecommendationPhase { ArtistInput, Busy, Choosing }

    // 画面やLLMに依存しない進行状態。選択は、現在表示している推薦IDにだけ作用する。
    public sealed class RecommendationSession
    {
        readonly List<string> liked = new List<string>();
        public RecommendationPhase Phase { get; private set; } = RecommendationPhase.ArtistInput;
        public ArtistRecommendation Current { get; private set; }
        public string CurrentId { get; private set; }
        public bool Adding { get; private set; }
        public bool Explained { get; private set; }
        public string[] Anchors { get { return liked.AsEnumerable().Reverse().Take(10).ToArray(); } }

        public void Reset(bool clearLikes = true)
        {
            if (clearLikes)
            {
                liked.Clear();
            }

            Current = null;
            CurrentId = null;
            Adding = false;
            Explained = false;
            Phase = RecommendationPhase.ArtistInput;
        }

        public bool BeginAdding()
        {
            if (Phase != RecommendationPhase.Choosing) return false;
            Adding = true;
            Phase = RecommendationPhase.ArtistInput;
            return true;
        }

        public bool CancelAdding()
        {
            if (Phase != RecommendationPhase.ArtistInput || !Adding || Current == null || CurrentId == null) return false;
            Adding = false;
            Phase = RecommendationPhase.Choosing;
            return true;
        }

        public void AddLikedArtist(string artist)
        {
            if (string.IsNullOrWhiteSpace(artist)) throw new ArgumentException("アーティスト名が必要です。");
            liked.RemoveAll(x => x.Equals(artist, StringComparison.OrdinalIgnoreCase));
            liked.Add(artist);
        }

        public void BeginRequest()
        {
            Current = null;
            CurrentId = null;
            Adding = false;
            Explained = false;
            Phase = RecommendationPhase.Busy;
        }

        public void Show(ArtistRecommendation candidate, string id)
        {
            if (Phase != RecommendationPhase.Busy || candidate == null || string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("処理中の有効な推薦だけを表示できます。");
            Current = candidate;
            CurrentId = id;
            Adding = false;
            Explained = false;
            Phase = RecommendationPhase.Choosing;
        }

        public bool TryReact(RecommendationReaction reaction, out ArtistRecommendation candidate, out string id)
        {
            candidate = null;
            id = null;
            if (Phase != RecommendationPhase.Choosing || Current == null || CurrentId == null) return false;
            if (reaction != RecommendationReaction.Like && reaction != RecommendationReaction.Dislike
                && reaction != RecommendationReaction.Unfamiliar) return false;
            candidate = Current;
            id = CurrentId;
            if (reaction == RecommendationReaction.Unfamiliar)
            {
                // 説明依頼。推薦先もIDも変えず、次の候補を検索しない。
                Explained = true;
                return true;
            }
            string artist = candidate.artist;
            if (reaction == RecommendationReaction.Like) AddLikedArtist(candidate.artist);
            if (reaction == RecommendationReaction.Dislike)
                liked.RemoveAll(x => x.Equals(artist, StringComparison.OrdinalIgnoreCase));
            BeginRequest();
            return true;
        }

        public bool TryNext(out ArtistRecommendation candidate, out string id)
        {
            candidate = Current;
            id = CurrentId;
            if (Phase != RecommendationPhase.Choosing || Current == null || CurrentId == null || !Explained) return false;
            BeginRequest();
            return true;
        }

        public void RetryInput()
        {
            Current = null;
            CurrentId = null;
            Explained = false;
            Adding = false;
            Phase = RecommendationPhase.ArtistInput;
        }
    }
}
