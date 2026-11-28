using System;
using System.Threading;
using Confluent.Kafka;
using UnityEngine;

namespace Breakpoint.Telemetry
{
    // Sends telemetry events to Kafka without ever blocking the game loop:
    // Produce() only enqueues into librdkafka's buffer, a background thread does the network work.
    public sealed class TelemetryClient : IDisposable
    {
        readonly IProducer<string, string> producer;
        readonly string topic;
        readonly Action<DeliveryReport<string, string>> deliveryHandler;

        long delivered;
        long failed;
        long dropped;
        int errorLogged;

        public long Delivered => Interlocked.Read(ref delivered);
        public long Failed => Interlocked.Read(ref failed);
        public long Dropped => Interlocked.Read(ref dropped);
        public string Topic => topic;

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

        public void Dispose()
        {
            producer.Flush(TimeSpan.FromSeconds(3));
            producer.Dispose();
        }

        // librdkafka callbacks run on background threads; Debug.Log is thread-safe, but avoid flooding the console.
        void LogErrorOnce(string message)
        {
            if (Interlocked.Exchange(ref errorLogged, 1) == 0)
                Debug.LogError(message);
        }
    }
}
