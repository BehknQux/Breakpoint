using System.IO;
using UnityEngine;

namespace Breakpoint.Telemetry
{
    /// <summary>
    /// Confluent.Kafka paketinin Unity içinde kendi kendine bulamadığı yerel librdkafka kütüphanesini platforma göre arayıp yükler.
    /// TelemetryService, TelemetryClient oluşturmadan önce EnsureLoaded metodunu çağırır.
    /// </summary>
    // Confluent.Kafka cannot find librdkafka on its own inside Unity, so we point it at the native library explicitly.
    public static class KafkaNativeLoader
    {
        /// <summary>librdkafka kütüphanesinin bu oturumda başarıyla yüklenip yüklenmediğini önbellekte tutar.</summary>
        static bool loaded;

        /// <summary>Yerel Kafka kütüphanesi henüz yüklü değilse aday yollardan bulup yükler; başarılıysa veya zaten yüklüyse true, bulunamazsa false döndürür.</summary>
        public static bool EnsureLoaded()
        {
            if (loaded || Confluent.Kafka.Library.IsLoaded)
            {
                loaded = true;
                return true;
            }

            foreach (var path in CandidatePaths())
            {
                if (!File.Exists(path))
                    continue;

                Confluent.Kafka.Library.Load(path);
                loaded = true;
                Debug.Log($"[Telemetry] librdkafka {Confluent.Kafka.Library.VersionString} loaded from {path}");
                return true;
            }

            Debug.LogError("[Telemetry] librdkafka native library not found. Checked: " + string.Join(", ", CandidatePaths()));
            return false;
        }

        /// <summary>Çalışılan platforma göre (Windows editör, Windows veya Linux derlemesi) librdkafka dosyasının aranacağı klasör yollarını döndürür.</summary>
        static string[] CandidatePaths()
        {
            var data = Application.dataPath;
#if UNITY_EDITOR_WIN
            return new[] { Path.Combine(data, "Plugins", "Kafka", "Windows", "x86_64", "librdkafka.dll") };
#elif UNITY_STANDALONE_WIN
            return new[]
            {
                Path.Combine(data, "Plugins", "x86_64", "librdkafka.dll"),
                Path.Combine(data, "Plugins", "librdkafka.dll"),
            };
#elif UNITY_STANDALONE_LINUX
            return new[]
            {
                Path.Combine(data, "Plugins", "x86_64", "librdkafka.so"),
                Path.Combine(data, "Plugins", "librdkafka.so"),
            };
#else
            return new string[0];
#endif
        }
    }
}
