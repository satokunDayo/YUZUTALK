using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Unity.InferenceEngine;

namespace CharacterChat
{
    [Serializable]
    public sealed class ArtistRecommendation
    {
        public string artist, based_on, source_url;
        public float similarity;
        public string[] shared_tags;
    }

    [Serializable]
    public sealed class ArtistRecommendationResponse
    {
        public bool ok;
        public string model_run, message;
        public string[] inputs, unknown;
        public ArtistRecommendation[] recommendations;
    }

    [Serializable]
    public sealed class ArtistAlias { public string alias, artist; }

    // Trained ONNX encoder + mean cosine ranking, all inside Unity.
    public sealed class ArtistRecommender : IDisposable
    {
        [Serializable]
        sealed class Catalogue
        {
            public int version = 0, latent = 0;
            public string run = null;
            public string[] vocabulary = null;
            public Artist[] artists = null;
            public ArtistAlias[] aliases = null;
        }

        [Serializable]
        sealed class Artist
        {
            public string artist = null, source_url = null;
            public int[] tag_indices = null;
            public float[] tag_values = null, embedding = null;
            [NonSerialized] public Dictionary<int, float> tags;
        }

        readonly Catalogue data;
        readonly Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Worker worker;
        public ArtistNameIndex Names { get; }

        public ArtistRecommender(ModelAsset encoder, TextAsset catalogue)
        {
            if (encoder == null || catalogue == null)
                throw new ArgumentException("InspectorにArtist EncoderとArtist Catalogueを設定してください。");
            data = JsonUtility.FromJson<Catalogue>(catalogue.text);
            if (data == null || data.version != 1 || data.latent < 1 || data.vocabulary == null
                || data.vocabulary.Length == 0 || data.artists == null || data.artists.Length == 0)
                throw new ArgumentException("推薦カタログの形式を確認してください。");
            for (int i = 0; i < data.artists.Length; i++)
            {
                var row = data.artists[i];
                if (row == null || string.IsNullOrWhiteSpace(row.artist) || row.embedding == null
                    || row.embedding.Length != data.latent || row.embedding.Any(x => !Finite(x))
                    || row.tag_indices == null || row.tag_values == null || row.tag_indices.Length != row.tag_values.Length)
                    throw new ArgumentException("推薦カタログのアーティスト情報を確認してください。");
                row.tags = new Dictionary<int, float>();
                for (int t = 0; t < row.tag_indices.Length; t++)
                {
                    int tag = row.tag_indices[t];
                    if (tag < 0 || tag >= data.vocabulary.Length || !Finite(row.tag_values[t]))
                        throw new ArgumentException("推薦カタログのタグ情報を確認してください。");
                    row.tags.Add(tag, row.tag_values[t]);
                }
                index.Add(row.artist, i);
            }
            Names = new ArtistNameIndex(data.artists.Select(x => x.artist), data.aliases);
            worker = new Worker(ModelLoader.Load(encoder), BackendType.CPU);
        }

        // This runs the trained network; the query is not a stored-vector lookup.
        public float[] EncodeArtist(string name)
        {
            if (worker == null) throw new ObjectDisposedException(nameof(ArtistRecommender));
            if (!Names.TryResolve(name, out string canonical)) throw new ArgumentException("登録されていない名前です。");
            var row = data.artists[index[canonical]];
            var values = new float[data.vocabulary.Length];
            foreach (var tag in row.tags) values[tag.Key] = tag.Value;
            using (var input = new Tensor<float>(new TensorShape(1, values.Length), values))
            {
                worker.Schedule(input);
                var output = worker.PeekOutput() as Tensor<float>;
                if (output == null) throw new InvalidOperationException("Encoderの出力がfloatではありません。");
                var encoded = output.DownloadToArray();
                if (encoded.Length != data.latent || encoded.Any(x => !Finite(x)))
                    throw new InvalidOperationException("Encoderとカタログの次元が一致しません。");
                double norm = Math.Sqrt(encoded.Sum(x => (double)x * x));
                for (int i = 0; i < encoded.Length; i++) encoded[i] = (float)(encoded[i] / Math.Max(norm, 1e-12));
                return encoded;
            }
        }

        public ArtistRecommendationResponse Recommend(string[] names, string[] excluded, int limit = 3)
        {
            if (worker == null) throw new ObjectDisposedException(nameof(ArtistRecommender));
            if (names == null || names.Length < 1 || names.Length > 10 || limit < 1 || limit > 10)
                throw new ArgumentException("好みは1～10組、推薦件数は1～10件です。");
            if (names.Any(name => string.IsNullOrWhiteSpace(name) || name.Length > 200))
                throw new ArgumentException("空の名前や長すぎる名前は指定できません。");
            var inputs = new List<string>();
            var unknown = new List<string>();
            foreach (string name in names)
                if (Names.TryResolve(name, out string canonical))
                { if (!inputs.Contains(canonical)) inputs.Add(canonical); }
                else if (!unknown.Contains(name)) unknown.Add(name);
            var result = new ArtistRecommendationResponse
            {
                ok = inputs.Count > 0, model_run = data.run, inputs = inputs.ToArray(), unknown = unknown.ToArray(),
                message = unknown.Count > 0 ? "辞書にない名前: " + string.Join(" / ", unknown) : "",
                recommendations = Array.Empty<ArtistRecommendation>()
            };
            if (!result.ok) return result;

            var used = new HashSet<string>(inputs, StringComparer.OrdinalIgnoreCase);
            foreach (string name in excluded ?? Array.Empty<string>())
                if (Names.TryResolve(name, out string canonical)) used.Add(canonical);
            var similarities = new float[inputs.Count][];
            for (int a = 0; a < inputs.Count; a++)
            {
                float[] query = EncodeArtist(inputs[a]);
                similarities[a] = data.artists.Select(row => Dot(query, row.embedding)).ToArray();
            }
            // Each confirmed liked artist has equal weight.
            float[] scores = Enumerable.Range(0, data.artists.Length)
                .Select(i => (float)similarities.Average(row => (double)row[i])).ToArray();
            int[] order = Enumerable.Range(0, scores.Length).OrderByDescending(i => scores[i]).ToArray();
            var chosen = new List<ArtistRecommendation>();
            foreach (int i in order)
            {
                var candidate = data.artists[i];
                if (used.Contains(candidate.artist)) continue;
                foreach (int anchor in Enumerable.Range(0, inputs.Count).OrderByDescending(a => similarities[a][i]))
                {
                    var source = data.artists[index[inputs[anchor]]];
                    string[] shared = candidate.tags.Keys.Where(source.tags.ContainsKey)
                        .OrderByDescending(tag => Math.Min(candidate.tags[tag], source.tags[tag]))
                        .ThenBy(tag => data.vocabulary[tag], StringComparer.Ordinal)
                        .Take(5).Select(tag => data.vocabulary[tag]).ToArray();
                    if (shared.Length == 0) continue;
                    chosen.Add(new ArtistRecommendation
                    {
                        artist = candidate.artist, based_on = source.artist, shared_tags = shared,
                        similarity = scores[i], source_url = candidate.source_url
                    });
                    used.Add(candidate.artist);
                    break;
                }
                if (chosen.Count == limit) break;
            }
            result.recommendations = chosen.ToArray();
            if (chosen.Count == 0) result.message += "\n共通タグを持つ推薦候補がありません。";
            return result;
        }

        static float Dot(float[] left, float[] right)
        {
            double sum = 0;
            for (int i = 0; i < left.Length; i++) sum += (double)left[i] * right[i];
            return (float)Math.Max(-1, Math.Min(1, sum));
        }

        static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }

        public void Dispose() { worker?.Dispose(); worker = null; }
    }
}
