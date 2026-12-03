using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace CharacterChat
{
    // 名前の照合と、確実に読める短い自己申告だけを扱う。LLMは呼ばない。
    public sealed class ArtistNameIndex
    {
        readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly string[] longestFirst;
        static readonly Regex Statement = new Regex(
            @"^(?:(?:私は|僕は|俺は|あちきは)\s*)?(?<artist>.+?)(?:が|は)?\s*(?<fact>大好き|好き|嫌い|知らない|知ってる|知っている)\s*(?:です(?:よね|ね|よ)?|だ(?:よね|よ|ね|な)?|なんです(?:ね|よ)?|なんだ(?:ね|よ)?)?[。!！]*$",
            RegexOptions.CultureInvariant);

        public ArtistNameIndex(IEnumerable<string> artists, IEnumerable<ArtistAlias> aliases)
        {
            if (artists == null) throw new ArgumentException("名前一覧がありません。");
            foreach (string artist in artists)
            {
                if (string.IsNullOrWhiteSpace(artist)) throw new ArgumentException("空のアーティスト名があります。");
                names[Normalize(artist)] = artist;
            }
            if (names.Count == 0) throw new ArgumentException("名前一覧が空です。");
            if (aliases != null)
                foreach (var alias in aliases)
                    if (alias != null && !string.IsNullOrWhiteSpace(alias.alias)
                        && names.TryGetValue(Normalize(alias.artist), out string canonical)
                        && !names.ContainsKey(Normalize(alias.alias)))
                        names.Add(Normalize(alias.alias), canonical);
            longestFirst = names.Keys.OrderByDescending(x => x.Length).ToArray();
        }

        public bool TryResolve(string text, out string artist) { return names.TryGetValue(Normalize(text), out artist); }

        public string[] FindArtists(string text, int limit = 4)
        {
            if (limit < 1 || limit > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
            text = Normalize(text);
            var found = new List<string>();
            var occupied = new bool[text.Length];
            foreach (string name in longestFirst)
            {
                int start = text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
                while (start >= 0)
                {
                    int end = start + name.Length;
                    bool overlap = false;
                    for (int i = start; i < end; i++) if (occupied[i]) overlap = true;
                    bool bounded = (start == 0 || !Word(text[start - 1]) || !Word(name[0]))
                        && (end == text.Length || !Word(text[end]) || !Word(name[name.Length - 1]));
                    if (!overlap && bounded)
                    {
                        if (!found.Contains(names[name])) found.Add(names[name]);
                        for (int i = start; i < end; i++) occupied[i] = true;
                    }
                    start = text.IndexOf(name, start + 1, StringComparison.OrdinalIgnoreCase);
                }
            }
            return found.Take(limit).ToArray();
        }

        public bool IsArtistOnly(string text) { return names.ContainsKey(Normalize(text)); }

        public bool TryReadStatement(string text, out string artist, out string fact)
        {
            artist = fact = null;
            string normalized = Normalize(text);
            if (normalized.IndexOfAny(new[] { '?', '？', '「', '」', '『', '』', '"' }) >= 0) return false;
            var match = Statement.Match(normalized);
            if (!match.Success || !names.TryGetValue(Normalize(match.Groups["artist"].Value), out artist)) return false;
            fact = match.Groups["fact"].Value;
            return true;
        }

        static bool Word(char c)
        {
            return c <= 127 && char.IsLetterOrDigit(c) || c >= '\u0400' && c <= '\u052f';
        }
        static string Normalize(string text)
        {
            return Regex.Replace((text ?? "").Normalize(NormalizationForm.FormKC), @"\s+", " ").Trim();
        }

    }
}
