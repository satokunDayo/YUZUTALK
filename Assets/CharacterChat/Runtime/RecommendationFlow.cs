using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.IO;
using UnityEngine;

namespace CharacterChat
{
    public static class RecommendationFlow
    {
        public const string UnknownArtistReply = "ごめん、私それ知らないや。";

        public static string SystemPrompt(string persona)
        {
            string path = Path.Combine(
                Application.dataPath, "..", "LocalAI", "persona", "reply_rules.txt");

            return persona + "\n\n" + File.ReadAllText(path);
        }

        public static ChatMessage[] BuildMessages(
            string persona,
            string userEvent,
            string[] inputs,
            ArtistRecommendation candidate,
            string[] recentReplies = null)
        {
            bool choice = userEvent.StartsWith("好き（", StringComparison.Ordinal)
                || userEvent.StartsWith("好みじゃない（", StringComparison.Ordinal)
                || userEvent.StartsWith("次の候補（", StringComparison.Ordinal);
            string direction = choice
                ? "今回はボタン操作。"
                : "今回はアーティスト入力。";
            return new[]
            {
                new ChatMessage("system", SystemPrompt(persona)),

                new ChatMessage("user",
                    "ユーザーが好きだと申告したアーティスト："
                    + string.Join("、", inputs)
                    + "\n締めの一文：" + candidate.artist + "はどう？")
            };
        }


        public static bool IsExplanationRequest(string text)
        {
            return Regex.IsMatch((text ?? "").Trim(), @"^(?:知らない|なにそれ|何それ|それなに|それ何|どんなバンド|どんなアーティスト)(?:です|なの|だよ)?[？?。!！]*$");
        }

        public static string GenreLabel(string tag)
        {
            switch (tag)
            {
                case "rock": return "ロック";
                case "punk rock": return "パンク・ロック";
                case "punk": return "パンク";
                case "pop punk": case "pop-punk": return "ポップ・パンク";
                case "alternative rock": return "オルタナティブ・ロック";
                case "alternative": return "オルタナティブ";
                case "grunge": return "グランジ";
                case "post-punk": return "ポストパンク";
                case "new wave": return "ニューウェーブ";
                case "classic rock": return "クラシック・ロック";
                case "hard rock": return "ハードロック";
                case "folk rock": return "フォーク・ロック";
                case "indie rock": return "インディー・ロック";
                case "progressive rock": return "プログレッシブ・ロック";
                case "psychedelic rock": return "サイケデリック・ロック";
                case "soviet rock": return "ソ連ロック";
                case "russian rock": return "ロシアンロック";
                case "j-rock": return "日本のロック";
                case "j-pop": return "J-POP";
                case "jazz": return "ジャズ";
                default: return tag;
            }
        }

        public static string DescribeCurrent(ArtistRecommendation candidate)
        {
            if (candidate == null) return "どのアーティストのこと？";
            string genre = GenreLabel(candidate.shared_tags?.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)));
            string reply = string.IsNullOrEmpty(genre)
                ? candidate.artist + "のことだよ。詳しい情報は今は分からないや。"
                : candidate.artist + "は、" + genre + "系のアーティストだよ。今はその共通点から候補にしたんだ。";
            return reply.Length <= 150 ? reply : candidate.artist + "のことだよ。";
        }

        public static bool ValidCandidate(ArtistRecommendation candidate, string[] inputs, ArtistNameIndex names)
        {
            return candidate != null && candidate.artist != null && candidate.artist.Length <= 140 && names.IsArtistOnly(candidate.artist)
                && inputs.Contains(candidate.based_on, StringComparer.OrdinalIgnoreCase)
                && !inputs.Contains(candidate.artist, StringComparer.OrdinalIgnoreCase)
                && candidate.shared_tags != null && candidate.shared_tags.Length > 0;
        }

        public static string ExpressionFor(string text)
        {
            text = text ?? "";
            bool Has(params string[] words) { return words.Any(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0); }
            if (Has("むっ", "ちょっと待", "困る", "合わない")) return "frown";
            if (Has("知らないや", "分からない", "どのアーティスト", "一組ずつ")) return "neutral";
            if (Has("ふふ", "いいね", "いいじゃん", "好きそう", "どう？", "どう?", "試して", "聴いてみ", "気になるんじゃ")) return "smirk";
            return "neutral";
        }
    }
}
