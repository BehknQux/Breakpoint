"""Değiştirilebilir eşleştirme stratejisi."""

import random

from .presets import Player

TEAMS = 4
TEAM_SIZE = 3
LOBBY_SIZE = TEAMS * TEAM_SIZE


class SemiSkillMatchmaker:
    """Gürültülü beceri sırasına göre lobi kurar.

    Her lobi 12 oyunculuk bir listedir; `lobby[3*t : 3*t+3]` t numaralı takımdır.
    12'ye tamamlanmayan artık oyuncular hiçbir lobiye girmez.
    """

    def form_matches(
        self, candidates: list[Player], rng: random.Random, bad_matchmaking_severity: float = 0.0,
    ) -> list[list[Player]]:
        jitter = 0.14 + 0.40 * bad_matchmaking_severity
        keyed = [(player.skill + rng.gauss(0, jitter), rng.random(), player) for player in candidates]
        ranked = [player for _, _, player in sorted(keyed, key=lambda item: item[:2], reverse=True)]
        return [
            self._split_teams(ranked[start:start + LOBBY_SIZE], rng, bad_matchmaking_severity)
            for start in range(0, len(ranked) - LOBBY_SIZE + 1, LOBBY_SIZE)
        ]

    def _split_teams(self, lobby, rng, severity):
        ordered = sorted(lobby, key=lambda player: player.skill, reverse=True)
        teams = [[] for _ in range(TEAMS)]
        for index, player in enumerate(ordered):
            turn, seat = divmod(index, TEAMS)
            teams[seat if turn % 2 == 0 else TEAMS - 1 - seat].append(player)
        if severity > 0 and rng.random() < min(1.0, 2.0 * severity):
            # Kısmi dengesizlik: en iyi üç oyuncu aynı takımda toplanır.
            stacked = ordered[:TEAM_SIZE]
            rest = ordered[TEAM_SIZE:]
            rng.shuffle(rest)
            teams = [stacked] + [rest[i:i + TEAM_SIZE] for i in range(0, len(rest), TEAM_SIZE)]
        rng.shuffle(teams)
        return [player for team in teams for player in team]
