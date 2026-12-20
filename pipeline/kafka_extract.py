"""Kafka `game-events` topic'ini dünya başına ham JSONL dosyasına döker.

Her çalıştırma topic'i baştan okur ve dünya dosyasını yeniden yazar (replay).
"""

import argparse
import json
import os
import re
import time
from pathlib import Path

_SAFE_WORLD_ID = re.compile(r"[A-Za-z0-9_\-][A-Za-z0-9._\-]*")


def extract_from_kafka(bootstrap_servers, topic, out_dir, world_ids=None, timeout_ms=3000) -> dict:
    """Topic'i başlangıçtaki son offset'e kadar okur; `{world_id: olay_sayısı}` döndürür.

    `timeout_ms` boyunca hiç mesaj gelmezse ve son offset'e ulaşılamamışsa hata verir;
    yarım veri dosyaya yazılmaz.
    """
    from kafka import KafkaConsumer, TopicPartition

    wanted = set(world_ids) if world_ids is not None else None
    out_dir = Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    consumer = KafkaConsumer(
        bootstrap_servers=bootstrap_servers,
        group_id=None,
        auto_offset_reset="earliest",
        enable_auto_commit=False,
    )
    files, counts, seen = {}, {}, set()
    complete = False
    try:
        partitions = consumer.partitions_for_topic(topic)
        if not partitions:
            raise RuntimeError(f"Kafka topic bulunamadi: {topic}")
        assignment = [TopicPartition(topic, p) for p in sorted(partitions)]
        consumer.assign(assignment)
        consumer.seek_to_beginning(*assignment)
        end_offsets = consumer.end_offsets(assignment)

        last_message = time.monotonic()
        while any(consumer.position(tp) < end_offsets[tp] for tp in assignment):
            batches = consumer.poll(timeout_ms=500, max_records=5000)
            if not batches:
                if (time.monotonic() - last_message) * 1000 > timeout_ms:
                    raise TimeoutError(f"{timeout_ms} ms boyunca mesaj gelmedi; topic sonuna ulasilamadi")
                continue
            last_message = time.monotonic()
            for records in batches.values():
                for record in records:
                    _write_record(record.value, out_dir, wanted, files, counts, seen)
        complete = True
    finally:
        consumer.close()
        for handle in files.values():
            handle.close()

    if complete:
        for world_id in files:
            os.replace(out_dir / f"{world_id}.jsonl.tmp", out_dir / f"{world_id}.jsonl")
    for world_id in wanted or ():
        counts.setdefault(world_id, 0)
    return counts


def _write_record(value, out_dir, wanted, files, counts, seen):
    if value is None:
        return
    try:
        event = json.loads(value.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError):
        return
    if not isinstance(event, dict):
        return
    world_id, event_id = event.get("world_id"), event.get("event_id")
    # world_id dosya adı olur: yol karakteri içerenler reddedilir.
    if not isinstance(world_id, str) or not _SAFE_WORLD_ID.fullmatch(world_id):
        return
    if wanted is not None and world_id not in wanted:
        return
    if event_id:
        if event_id in seen:
            return
        seen.add(event_id)
    handle = files.get(world_id)
    if handle is None:
        handle = files[world_id] = open(out_dir / f"{world_id}.jsonl.tmp", "w", encoding="utf-8", newline="\n")
    handle.write(json.dumps(event, ensure_ascii=False) + "\n")
    counts[world_id] = counts.get(world_id, 0) + 1


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bootstrap", default="localhost:9092")
    parser.add_argument("--topic", default="game-events")
    parser.add_argument("--out", default="data/raw_events")
    parser.add_argument("--worlds", help="virgülle ayrılmış world_id listesi (boş: hepsi)")
    parser.add_argument("--timeout-ms", type=int, default=3000)
    args = parser.parse_args(argv)
    worlds = [w.strip() for w in args.worlds.split(",") if w.strip()] if args.worlds else None
    counts = extract_from_kafka(args.bootstrap, args.topic, args.out, worlds, args.timeout_ms)
    for world_id, count in sorted(counts.items()):
        print(f"{world_id}: {count} olay")
    print(f"toplam: {sum(counts.values())} olay, {len(counts)} dunya")


if __name__ == "__main__":
    main()
