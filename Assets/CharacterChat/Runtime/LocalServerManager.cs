using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace CharacterChat
{
    // ChatConnectionが所有する。既に動いているサーバーは停止しない。
    public sealed class LocalServerManager : IDisposable
    {
        readonly string root, alias, logs;
        readonly List<ChildProcess> owned = new List<ChildProcess>();
        UnityWebRequest checking;
        bool disposed;

        public LocalServerManager(string localRoot, string modelAlias, string logFolder)
        {
            root = Path.GetFullPath(localRoot);
            alias = modelAlias;
            logs = logFolder;
        }

        public IEnumerator EnsureReady(string llmEndpoint, Action<string> status, Action<string> error)
        {
            Uri llm = null;
            string problem = null;
            try { llm = LocalUri(llmEndpoint); }
            catch (Exception exception) { problem = exception.Message; }
            if (problem != null) { error(problem); yield break; }

            yield return EnsureService("Qwen", llm, () =>
            {
                string executable = Path.Combine(root, "llm", "runtime-vulkan", "llama-server.exe");

                //string model = Path.Combine(root, "llm", "models", "Qwen3-4B-Q4_K_M.gguf");

                string model = Path.Combine(root, "llm", "models", "Qwen_Qwen3-4B-Instruct-2507-Q4_K_M.gguf");
                
                NeedFile(model);
                string arguments = "-m " + Quote(model) + " --alias " + Quote(alias)
                    + " --host 127.0.0.1 --port " + llm.Port
                    + " --device Vulkan0 -ngl 99 -c 4096 -np 1 -t 8 --jinja";
                return Start(executable, arguments, Path.GetDirectoryName(executable), "qwen.log");
            }, status, error);
        }

        IEnumerator EnsureService(string name, Uri endpoint, Func<ChildProcess> launch,
            Action<string> status, Action<string> error)
        {
            string health = endpoint.GetLeftPart(UriPartial.Authority) + "/health";
            long code = 0;
            status("■ " + name + "を確認中…");
            yield return Probe(health, value => code = value);
            if (disposed || code == 200) yield break;

            ChildProcess child = null;
            if (code == 0)
            {
                status("■ " + name + "を起動中…");
                string problem = null;
                try { child = launch(); }
                catch (Exception exception) { problem = name + "を起動できません: " + exception.Message; }
                if (problem != null) { error(problem); yield break; }
            }
            else if (code != 503)
            {
                error(name + "の準備確認に失敗しました (HTTP " + code + ")。");
                yield break;
            }

            status("■ " + name + "の準備を待っています…");
            var timer = Stopwatch.StartNew();
            while (!disposed && timer.Elapsed.TotalSeconds < 120)
            {
                if (child != null && child.Process.HasExited)
                {
                    error(name + "が終了しました (終了コード " + child.Process.ExitCode + ")。ログ: " + child.LogPath);
                    yield break;
                }
                yield return Probe(health, value => code = value);
                if (disposed || code == 200) yield break;
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (!disposed) error(name + "の起動待ちが120秒を超えました。ログ: " + logs);
        }

        IEnumerator Probe(string url, Action<long> result)
        {
            using (var request = UnityWebRequest.Get(url))
            {
                checking = request;
                request.timeout = 2;
                yield return request.SendWebRequest();
                if (!disposed) result(request.responseCode);
                checking = null;
            }
        }

        ChildProcess Start(string executable, string arguments, string directory, string logName)
        {
            NeedFile(executable);
            Directory.CreateDirectory(logs);
            var child = new ChildProcess(executable, arguments, directory, Path.Combine(logs, logName));
            owned.Add(child);
            return child;
        }

        static Uri LocalUri(string address)
        {
            var uri = new Uri(address);
            if (uri.Scheme != "http" || uri.Host != "127.0.0.1")
                throw new ArgumentException("自動起動の接続先は http://127.0.0.1:ポート番号/… にしてください。");
            return uri;
        }

        static void NeedFile(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("ファイルが見つかりません: " + path);
        }

        static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Contains("\""))
                throw new ArgumentException("起動パスとモデル名を確認してください。");
            return "\"" + value + "\"";
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { checking?.Abort(); checking?.Dispose(); }
            catch (ObjectDisposedException) { }
            checking = null;
            foreach (var child in owned) child.Dispose();
            owned.Clear();
        }

        sealed class ChildProcess : IDisposable
        {
            public readonly Process Process;
            public readonly string LogPath;
            readonly StreamWriter writer;
            bool closed;

            public ChildProcess(string executable, string arguments, string directory, string logPath)
            {
                LogPath = logPath;
                writer = new StreamWriter(logPath, false, new UTF8Encoding(false)) { AutoFlush = true };
                Process = new Process { StartInfo = new ProcessStartInfo
                {
                    FileName = executable, Arguments = arguments, WorkingDirectory = directory,
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                }};
                Process.OutputDataReceived += WriteLog;
                Process.ErrorDataReceived += WriteLog;
                try
                {
                    if (!Process.Start()) throw new InvalidOperationException("プロセスを起動できません。");
                    Process.BeginOutputReadLine();
                    Process.BeginErrorReadLine();
                }
                catch { Dispose(); throw; }
            }

            void WriteLog(object sender, DataReceivedEventArgs args)
            {
                if (args.Data == null) return;
                lock (writer)
                    if (!closed)
                        try { writer.WriteLine(args.Data); }
                        catch (IOException) { }
            }

            public void Dispose()
            {
                lock (writer)
                {
                    if (closed) return;
                    closed = true;
                }
                try
                {
                    if (!Process.HasExited) { Process.Kill(); Process.WaitForExit(1000); }
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                finally { Process.Dispose(); writer.Dispose(); }
            }
        }
    }
}
