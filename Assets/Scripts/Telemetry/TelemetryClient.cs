using System;
using System.Threading;
using Confluent.Kafka;
using UnityEngine;

namespace Breakpoint.Telemetry
{
    /// <summary>
    /// Oyun döngüsünü hiç bekletmeden telemetri olaylarını JSON'a çevirip Kafka'ya gönderen üretici istemcisi.
    /// TelemetryService tarafından kurulup yönetilir; ağ gönderimini librdkafka'nın arka plan iş parçacığı yürütür.
    /// </summary>
    // Sends telemetry events to Kafka without ever blocking the game loop:
    // Produce() only enqueues into librdkafka's buffer, a background thread does the network work.
    public sealed class TelemetryClient : IDisposable
    {
        /// <summary>Mesajları tamponlayıp arka planda Kafka sunucusuna ileten Confluent.Kafka üreticisi.</summary>
        readonly IProducer<string, string> producer;
        /// <summary>Olayların gönderileceği Kafka konu (topic) adı.</summary>
        readonly string topic;
        /// <summary>Her mesaj teslim edildiğinde veya hata aldığında sayaçları güncelleyen geri çağırma işlevi.</summary>
        readonly Action<DeliveryReport<string, string>> deliveryHandler;

        /// <summary>Kafka'ya başarıyla teslim edilen toplam olay sayısı.</summary>
        long delivered;
        /// <summary>Teslim raporu hatayla dönen toplam olay sayısı.</summary>
        long failed;
        /// <summary>Tampon dolu olduğu veya üretim hatası oluştuğu için kuyruğa alınamayıp düşürülen olay sayısı.</summary>
        long dropped;
        /// <summary>Konsolu aynı Kafka hatasıyla doldurmamak için ilk hatanın yazdırılıp yazdırılmadığını tutan atomik bayrak.</summary>
        int errorLogged;

        /// <summary>Başarıyla teslim edilen olay sayısını iş parçacığı güvenli şekilde okur.</summary>
        public long Delivered => Interlocked.Read(ref delivered);
        /// <summary>Teslimi başarısız olan olay sayısını iş parçacığı güvenli şekilde okur.</summary>
        public long Failed => Interlocked.Read(ref failed);
        /// <summary>Kuyruğa alınamadan düşürülen olay sayısını iş parçacığı güvenli şekilde okur.</summary>
        public long Dropped => Interlocked.Read(ref dropped);
        /// <summary>Bu istemcinin yazdığı Kafka konu (topic) adını döndürür.</summary>
        public string Topic => topic;

        /// <summary>100 ms toplu gönderim, 64 KB yığın, Lz4 sıkıştırma ve 500.000 mesajlık tampon ayarlarıyla Kafka üreticisini oluşturur.</summary>
        public TelemetryClient(string bootstrapServers, string topic)
        {
            this.topic = topic;

            var config = new ProducerConfig
            {
                BootstrapServers = bootstrapServers,
                ClientId = "breakpoint-sim",
                LingerMs = 100,                          // batch for 100 ms, then send
                BatchSize = 64 * 1024,
                CompressionType = Confluent.Kafka.CompressionType.Lz4,
                Acks = Acks.Leader,
                QueueBufferingMaxMessages = 500_000,
                MessageTimeoutMs = 30_000,
            };

            producer = new ProducerBuilder<string, string>(config)
                .SetErrorHandler((_, e) => LogErrorOnce($"[Telemetry] Kafka error: {e.Reason}"))
                .Build();

            deliveryHandler = report =>
            {
                if (report.Error.IsError)
                {
                    Interlocked.Increment(ref failed);
                    LogErrorOnce($"[Telemetry] Delivery failed: {report.Error.Reason}");
                }
                else
                {
                    Interlocked.Increment(ref delivered);
                }
            };
        }

        /// <summary>Verilen telemetri olayını JSON'a çevirir ve aynı maçın olayları sırasını korusun diye match_id anahtarıyla üretici kuyruğuna ekler.</summary>
        // Key = match_id, so events of one match land in the same partition and stay ordered.
        public void Emit(TelemetryEvent e)
        {
            var message = new Message<string, string>
            {
                Key = e.match_id,
                Value = JsonUtility.ToJson(e),
            };

            try
            {
                producer.Produce(topic, message, deliveryHandler);
            }
            catch (ProduceException<string, string> ex)
            {
                Interlocked.Increment(ref dropped);
                LogErrorOnce($"[Telemetry] Event dropped: {ex.Error.Reason}");
            }
        }

        /// <summary>Kuyruktaki olaylar teslim edilene ya da süre dolana kadar bekler.</summary>
        public void Flush(int timeoutMs = 10000) => producer.Flush(TimeSpan.FromMilliseconds(timeoutMs));

        /// <summary>Kuyrukta bekleyen olayların gönderilmesi için en fazla 3 saniye bekler ve ardından Kafka üreticisini kapatır.</summary>
        public void Dispose()
        {
            // Henüz teslim yoksa kısa bir şans ver; yine yoksa sunucu kapalıdır: bekleme, üreticiyi arka planda kapat.
            if (Delivered == 0) Flush(500);
            if (Delivered == 0)
            {
                new Thread(producer.Dispose) { IsBackground = true }.Start();
                return;
            }
            producer.Flush(TimeSpan.FromSeconds(3));
            producer.Dispose();
        }

        /// <summary>Arka plan iş parçacığından gelen ilk Kafka hatasını yalnızca bir kez konsola yazarak log taşmasını önler.</summary>
        // librdkafka callbacks run on background threads; Debug.Log is thread-safe, but avoid flooding the console.
        void LogErrorOnce(string message)
        {
            if (Interlocked.Exchange(ref errorLogged, 1) == 0)
                Debug.LogError(message);
        }
    }
}
