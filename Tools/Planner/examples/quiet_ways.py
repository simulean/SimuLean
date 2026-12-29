"""Ways that keep clear of the jams: who does what is the team's own batch (optimal_assignment.py), and each vehicle takes the
way that gets it there first, counting on the others.

Every track has a diary: when the vehicles on the move will be on it, and those that got their way before in this same plan.
A search (Dijkstra's, over the time of arrival) finds the first arrival: before each track it waits for a gap in the
diary, or for as long as vehicles wait there lately, if that is more. Old waits fade: a track that was jammed once is
tried again.

A sketch to start from: it does not know what a vehicle does after its present move, nor who holds a node while it loads."""

import heapq
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from optimal_assignment import optimal_assignment
from simulean_planner import Go, Plan, serve


class Diary:
    """When each track will be taken (its two directions are one track)."""

    def __init__(self, state):
        self.tracks, self.nodes, self.now = state.traffic.tracks, state.traffic.nodes, state.now
        self.time_on = state.traffic.time
        self.fade, self.taken = state.params["fade"], {}

    def entry(self, a, b, at, time):
        """When a vehicle that is at ``a`` at the time ``at`` can enter the track to ``b``, which takes it ``time``."""
        track = self.tracks[a][b]
        lately = (track["wait"] or 0.0) * math.exp((track["wait_at"] - self.now) / self.fade) if track["wait"] else 0.0
        taken, room, start = self.taken.get(frozenset((a, b)), ()), track["capacity"] or math.inf, at
        if len(taken) >= room:
            for start in sorted([at] + [end for _, end in taken if end > at]):
                if sum(begin < start + time and end > start for begin, end in taken) < room:
                    break
        return max(start, at + lately)

    def write(self, way, at, speed):
        """A vehicle goes by ``way`` from the time ``at``; returns when it is there."""
        for a, b in zip(way, way[1:]):
            if b not in self.tracks.get(a, {}):                    # of another team, by tracks this one does not use
                break
            time = self.time_on(a, b, speed)
            start = self.entry(a, b, at, time)
            self.taken.setdefault(frozenset((a, b)), []).append((start, start + time))
            at = start + time
        return at

    def way(self, start, end, at, speed):
        """The way from ``start`` to ``end`` that arrives first, and when (None: no way, or no such place on the network)."""
        if start not in self.tracks or end not in self.tracks:
            return None, None
        best, before, done, queue = {start: (at, 0.0)}, {}, set(), [(at, 0.0, start)]
        while queue:
            at, length, a = heapq.heappop(queue)
            if a in done:
                continue
            if a == end:
                way = [end]
                while way[-1] != start:
                    way.append(before[way[-1]])
                return way[::-1], at
            done.add(a)
            for b, track in self.tracks[a].items():
                if self.nodes[b]["closed"]:                        # it would wait there until it opens
                    continue
                time = self.time_on(a, b, speed)
                there = (self.entry(a, b, at, time) + time, length + track["length"])   # among equals, the shortest
                if b not in done and there < best.get(b, (math.inf, 0.0)):
                    best[b], before[b] = there, a
                    heapq.heappush(queue, (*there, b))
        return None, None


def quiet_ways(state):
    plan = optimal_assignment(state)
    if state.traffic is None:
        return plan
    diary = Diary(state)
    for v in state.traffic.vehicles.values():
        if v.way and v.id not in plan.tasks:
            begin = v.next_at if v.next_at is not None else state.now
            diary.write(v.way if v.next else [v.at] + v.way, begin, v.speed_loaded if v.loaded else v.speed)
    ways = {}
    for id, given in plan.tasks.items():
        m, t, v = state.member(id), state.task(given[0]), state.traffic.vehicles[id]
        at, empty, loaded = m.free_at, None, None
        if m.free_place != t.pickup:
            empty, _ = diary.way(m.free_place, t.pickup, at, v.speed)
            if empty:
                at = diary.write(empty, at, v.speed)
        if t.drop and t.drop != t.pickup:
            there, whole = state.empty_time(m, t.drop, start=t.pickup), state.duration(m, t)
            handling = max(0.0, (whole or 0.0) - (there or 0.0) * v.speed / v.speed_loaded)      # half before it sets out
            loaded, _ = diary.way(t.pickup, t.drop, at + handling / 2, v.speed_loaded)
            if loaded:
                diary.write(loaded, at + handling / 2, v.speed_loaded)
        ways[id] = [Go(t, empty, loaded)]
    return Plan(ways)


if __name__ == "__main__":
    serve(quiet_ways, parameters={"fade": 120.0}, reads=["traffic"])
