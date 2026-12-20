using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Breakpoint.Telemetry;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Komut satırından verilen maçları sırayla oynatan ekransız yürütücü; MatchManager.Awake ekler.
    /// --queue + --results dosyadan, --worker-port 127.0.0.1 üzerindeki TCP sunucusundan maç alır.
    /// </summary>
    public sealed class HeadlessMatchRunner : MonoBehaviour
    {
        const int FlushTimeoutMs = 15000;

        [Serializable]
        class WorkerError
        {
            public bool ok;
            public string cmd;
            public string match_id;
            public string error;
        }

        /// <summary>Komut satırı ekransız yürütme istiyor mu.</summary>
        public static bool Requested => HasArg("--queue") || HasArg("--worker-port");

        MatchManager match;
        /// <summary>Son oynanan maçın sonucu; bekleyen coroutine okur.</summary>
        MatchResult result;
        TcpClient tcp;
        readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();
        volatile bool disconnected;

        static bool HasArg(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;

        static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static float FloatArg(string name, float fallback) =>
            float.TryParse(Arg(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : fallback;

        IEnumerator Start()
        {
            match = GetComponent<MatchManager>();
            match.MatchFinished += OnMatchFinished;
            ApplyTiming();
            yield return null; // sahnedeki diğer Start'lar tamamlansın
            yield return HasArg("--worker-port") ? RunWorker() : RunQueue();
        }

        void OnMatchFinished(MatchResult finished) => result = finished;

        static void ApplyTiming()
        {
            Application.runInBackground = true;
            Time.timeScale = FloatArg("--time-scale", 1f);
            float captureDt = FloatArg("--capture-dt", 0f);
            if (captureDt <= 0f && Time.timeScale <= 1f) return;

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            if (captureDt > 0f) Time.captureDeltaTime = captureDt;
        }

        /// <summary>Maçı kurar; hata olursa loglar, yarım kalanı siler ve mesajı döndürür.</summary>
        string TryStart(MatchSpec spec)
        {
            result = null;
            try
            {
                if (spec.players == null || spec.players.Length == 0) return "match_spec has no players";
                match.StartMatchFromSpec(spec);
                return null;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                match.ClearMatch();
                return ex.Message;
            }
        }

        static MatchSpec TryParse(string line, out string error)
        {
            error = null;
            try
            {
                var spec = JsonUtility.FromJson<MatchSpec>(line);
                if (spec == null) error = "empty match_spec";
                return spec;
            }
            catch (Exception ex)
            {
                error = "invalid JSON: " + ex.Message;
                return null;
            }
        }

        IEnumerator RunQueue()
        {
            string[] queue;
            StreamWriter results;
            try
            {
                string resultsPath = Arg("--results");
                if (string.IsNullOrEmpty(resultsPath)) throw new ArgumentException("--queue requires --results <path>");
                queue = File.ReadAllLines(Arg("--queue"));
                results = new StreamWriter(resultsPath, true, new UTF8Encoding(false)) { NewLine = "\n" };
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Headless] Queue could not be opened: {ex.Message}");
                Application.Quit(1);
                yield break;
            }

            using (results)
            {
                foreach (string line in queue)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    MatchSpec spec = TryParse(line, out string error);
                    if (error == null) error = TryStart(spec);
                    if (error == null)
                    {
                        while (result == null && match.Running) yield return null;
                        if (result == null) error = "match ended without a result";
                    }

                    if (error != null) Debug.LogError($"[Headless] Match {spec?.match_id} skipped: {error}");
                    else
                    {
                        results.WriteLine(JsonUtility.ToJson(result));
                        results.Flush();
                    }

                    match.ClearMatch();
                    yield return null; // eski nesnelerin OnDestroy temizliği
                }
            }

            TelemetryService.Flush(FlushTimeoutMs);
            Application.Quit(0);
        }

        IEnumerator RunWorker()
        {
            StreamReader reader;
            StreamWriter writer;
            try
            {
                tcp = new TcpClient("127.0.0.1", int.Parse(Arg("--worker-port"), CultureInfo.InvariantCulture));
                var stream = tcp.GetStream();
                reader = new StreamReader(stream, Encoding.UTF8);
                writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Headless] Worker connection failed: {ex.Message}");
                Application.Quit(1);
                yield break;
            }

            new Thread(() => ReadLines(reader)) { IsBackground = true }.Start();

            while (true)
            {
                if (!lines.TryDequeue(out string line))
                {
                    if (disconnected && lines.IsEmpty) break;
                    Thread.Sleep(5); // boşta işlemciyi yakma
                    yield return null;
                    continue;
                }
                if (string.IsNullOrWhiteSpace(line)) continue;

                MatchSpec spec = TryParse(line, out string error);
                string cmd = spec?.cmd;
                if (cmd == "quit") break;
                if (cmd == "flush")
                {
                    Send(writer, FlushAck());
                    continue;
                }

                if (error == null && !string.IsNullOrEmpty(cmd)) error = "unknown cmd: " + cmd;
                if (error == null) error = TryStart(spec);
                if (error == null)
                {
                    while (result == null && match.Running) yield return null;
                    if (result == null) error = "match ended without a result";
                }

                if (error != null)
                {
                    Debug.LogError($"[Headless] {error}");
                    Send(writer, JsonUtility.ToJson(new WorkerError { ok = false, cmd = cmd ?? "", match_id = spec?.match_id ?? "", error = error }));
                }
                else Send(writer, JsonUtility.ToJson(result));

                match.ClearMatch();
                yield return null; // eski nesnelerin OnDestroy temizliği
            }

            TelemetryService.Flush(FlushTimeoutMs);
            Send(writer, "{\"ok\":true,\"cmd\":\"quit\"}");
            tcp.Close();
            Application.Quit(0);
        }

        static string FlushAck()
        {
            TelemetryService.Flush(FlushTimeoutMs);
            var telemetry = TelemetryService.Instance;
            var ack = new WorkerAck { ok = true, cmd = "flush" };
            if (telemetry != null)
            {
                ack.emitted = telemetry.Emitted;
                ack.delivered = telemetry.Delivered;
                ack.failed = telemetry.Failed;
                ack.dropped = telemetry.Dropped;
            }
            return JsonUtility.ToJson(ack);
        }

        /// <summary>Arka plan iş parçacığı: gelen satırları kuyruğa koyar.</summary>
        void ReadLines(StreamReader reader)
        {
            try
            {
                string line;
                while ((line = reader.ReadLine()) != null) lines.Enqueue(line);
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                Debug.LogWarning($"[Headless] Worker connection lost: {ex.Message}");
            }
            finally
            {
                disconnected = true;
            }
        }

        void Send(StreamWriter writer, string json)
        {
            try
            {
                writer.WriteLine(json);
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                disconnected = true;
                Debug.LogWarning($"[Headless] Reply could not be sent: {ex.Message}");
            }
        }

        void OnDestroy() => tcp?.Close();
    }
}
