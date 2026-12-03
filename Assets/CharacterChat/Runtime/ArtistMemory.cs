using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Linq;
using UnityEngine;

namespace CharacterChat
{
    public enum ArtistPreference { Unconfirmed, Like, Dislike }
    public enum RecommendationReaction { Unconfirmed, Like, Dislike, Unfamiliar }

    // ユーザーが確認した情報だけを保存。LLMの返答から好みを推測しない。
    public sealed class ArtistMemory
    {
        readonly string path;
        MemoryData data;

        public ArtistMemory(string folder)
        {
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, "user_memory.json");
            data = File.Exists(path)
                ? JsonUtility.FromJson<MemoryData>(File.ReadAllText(path, Encoding.UTF8))
                : Empty();
            if (data == null || data.version != 1 || data.artists == null || data.recommendations == null)
                throw new InvalidDataException("user_memory.json の形式を確認してください。");
        }

        // artist には、アーティストDBと照合した正式名を渡す。

        public void SetPreference(string artist, ArtistPreference preference, string sourceText = null)
        {
            CheckEnum(preference);
            var next = Copy();
            var entry = FindOrAdd(next, artist);
            ApplyPreference(entry, preference);
            entry.sourceText = sourceText;
            Save(next);
        }

        // 推薦を実際に画面へ表示した後で呼ぶ。同じIDの二重登録はしない。
        public void RecordRecommendationShown(string recommendationId, string artist)
        {
            if (string.IsNullOrWhiteSpace(recommendationId))
                throw new ArgumentException("推薦IDが必要です。", nameof(recommendationId));
            artist = Canonical(artist);
            var previous = data.recommendations.Find(x => x.id == recommendationId);
            if (previous != null)
            {
                if (!SameArtist(previous.artist, artist))
                    throw new ArgumentException("同じ推薦IDを別のアーティストには使えません。");
                return;
            }
            var next = Copy();
            FindOrAdd(next, artist);
            next.recommendations.Add(new Recommendation
            {
                id = recommendationId,
                artist = artist,
                shownAt = DateTime.UtcNow.ToString("O"),
                reaction = "unconfirmed"
            });
            Save(next);
        }

        public void RecordReaction(string recommendationId, RecommendationReaction reaction)
        {
            CheckEnum(reaction);
            var next = Copy();
            var recommendation = next.recommendations.Find(x => x.id == recommendationId);
            if (recommendation == null) throw new ArgumentException("表示済みの推薦IDが見つかりません。");
            recommendation.reaction = Code(reaction);
            recommendation.reactedAt = DateTime.UtcNow.ToString("O");
            var entry = FindOrAdd(next, recommendation.artist);
            entry.sourceText = "推薦へのユーザーの反応: " + Code(reaction);
            if (reaction == RecommendationReaction.Like) ApplyPreference(entry, ArtistPreference.Like);
            if (reaction == RecommendationReaction.Dislike) ApplyPreference(entry, ArtistPreference.Dislike);
            if (reaction == RecommendationReaction.Unfamiliar)
            {
                entry.knowledge = "unfamiliar";
                entry.preference = "unconfirmed";
                entry.updatedAt = recommendation.reactedAt;
            }
            Save(next);
        }

        // 関連する正式名だけを指定。全1000組や全推薦履歴をプロンプトへ入れない。
        public string BuildContext(IEnumerable<string> artists)
        {
            var rows = new List<ContextRow>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (artists != null)
                foreach (string name in artists)
                {
                    string artist = Canonical(name);
                    if (!seen.Add(artist)) continue;
                    var entry = data.artists.Find(x => SameArtist(x.artist, artist));
                    if (entry == null) continue;
                    var history = data.recommendations.FindAll(x => SameArtist(x.artist, artist));
                    var last = history.Count == 0 ? null : history[history.Count - 1];
                    rows.Add(new ContextRow
                    {
                        artist = entry.artist,
                        knowledge = entry.knowledge,
                        preference = entry.preference,
                        sourceText = entry.sourceText ?? "",
                        recommendationCount = history.Count,
                        lastRecommendedAt = last?.shownAt ?? "",
                        lastReaction = last?.reaction ?? "unconfirmed"
                    });
                    if (rows.Count == 4) break;
                }
            if (rows.Count == 0) return "該当するユーザー記憶なし。未確認を知らない・嫌いと決めつけない。";
            return "ユーザーの確認済み情報。unconfirmed=未確認、known=知っている、unfamiliar=知らない、"
                + "like=好き、dislike=嫌い。推薦しただけでは、聴いた・知っているとは扱わない。\n"
                + JsonUtility.ToJson(new ContextData { artists = rows });
        }
        public string[] LikedArtists()
        {
            return data.artists
                .Where(x => x != null && x.preference == "like"
                    && !string.IsNullOrWhiteSpace(x.artist))
                .OrderBy(x => x.updatedAt, StringComparer.Ordinal)
                .Select(x => x.artist)
                .ToArray();
        }

        public void Clear() { Save(Empty()); }

        public string[] ExcludedArtists()
        {
            return data.artists.Where(x => x.preference == "dislike").Select(x => x.artist)
                .Concat(data.recommendations.Select(x => x.artist)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        MemoryData Copy() { return JsonUtility.FromJson<MemoryData>(JsonUtility.ToJson(data)); }
        static MemoryData Empty()
        {
            return new MemoryData { version = 1, artists = new List<ArtistEntry>(), recommendations = new List<Recommendation>() };
        }

        void Save(MemoryData next)
        {
            string temporary = path + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonUtility.ToJson(next, true), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                data = next;
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        static ArtistEntry FindOrAdd(MemoryData memory, string artist)
        {
            artist = Canonical(artist);
            var entry = memory.artists.Find(x => SameArtist(x.artist, artist));
            if (entry != null) return entry;
            entry = new ArtistEntry { artist = artist, knowledge = "unconfirmed", preference = "unconfirmed" };
            memory.artists.Add(entry);
            return entry;
        }

        static void ApplyPreference(ArtistEntry entry, ArtistPreference preference)
        {
            entry.preference = Code(preference);
            if (preference != ArtistPreference.Unconfirmed) entry.knowledge = "known";
            entry.updatedAt = DateTime.UtcNow.ToString("O");
        }

        static string Canonical(string artist)
        {
            if (string.IsNullOrWhiteSpace(artist)) throw new ArgumentException("正式なアーティスト名が必要です。");
            return artist.Trim().Normalize(NormalizationForm.FormC);
        }

        static bool SameArtist(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        static string Code<T>(T value) { return value.ToString().ToLowerInvariant(); }
        static void CheckEnum<T>(T value)
        {
            if (!Enum.IsDefined(typeof(T), value)) throw new ArgumentException("未定義の記憶の値です。");
        }

        [Serializable] sealed class MemoryData
        {
            public int version;
            public List<ArtistEntry> artists;
            public List<Recommendation> recommendations;
        }

        [Serializable] sealed class ArtistEntry
        {
            public string artist, knowledge, preference, updatedAt, sourceText;
        }

        [Serializable] sealed class Recommendation
        {
            public string id, artist, shownAt, reaction, reactedAt;
        }

        [Serializable] sealed class ContextData { public List<ContextRow> artists; }

        [Serializable] sealed class ContextRow
        {
            public string artist, knowledge, preference, lastRecommendedAt, lastReaction, sourceText;
            public int recommendationCount;
        }
    }
}
