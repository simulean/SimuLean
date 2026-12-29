# Traffic zones

A **traffic zone** is a group of nodes of a transport network that holds at most a number of vehicles at once: a
one-lane bridge or aisle used both ways, a station's loop, a narrow aisle one vehicle picks in at a time, an AMR
crossing. It applies to teams under traffic control (*Traffic* on, *Network* travel) on a network whose nodes are
reserved (*Node Capacity* 1).

## Setting one up

On the *Transport Network*, under **Zones**, add an entry:

- **Id** — its name (unique, not a node's or a track's; no `.` or `:`).
- **Nodes** — the network's nodes it covers.
- **Capacity** — the vehicles in it at once (1 or more), an idle one too while another in it works.

A vehicle enters a zone only when there is room, and a vehicle with a length and a gap only with its whole body inside
or nothing left behind on the way in. Without room it waits at the zone's edge in the state **TRAFFIC_ZONE_WAIT**
(busy); the oldest waiting vehicle goes first. It holds the zone until its tail has left the last of its nodes. A vehicle
standing idle in a zone is driven past, as on a node, when all those in it are idle. Deadlock avoidance (*Traffic Deadlocks* = *Avoid*) takes each zone
as one resource.

From an agent: `simulean_set object=Net key=zones[0].id value=Bridge`, then `zones[0].nodes value=B0,B1,B2,B3` and
`zones[0].capacity value=1`.

## Results and studies

Each zone reports `traffic.zone:<id>:entries`, `waits`, `wait_total`, `occupancy_avg` and `occupancy_max`. Its capacity
is a study factor: `network:<id>.capacity`.

## Where a zone helps

- **A two-way stretch between junctions** (a one-lane bridge, an aisle open at both ends): as a zone of capacity 1 no
  two vehicles meet head-on on it. Under *Avoid* the run stays at 0 forced resolutions and 0 uncertified entries, and
  under *Resolve* the forced resolutions on the stretch disappear. *Validate* no longer warns about the stretch.
- **Narrow aisles one vehicle works in at a time**: a zone per aisle keeps the others out while one picks.
- **A station's loop** that should hold only so many vehicles.

## Give every zone a place to wait

A vehicle waits for a zone on the node before it. If that node is on the main lane, and the vehicle inside the zone
needs it to come out (a dead-end aisle entered straight from a ring), the waiting vehicle blocks the one it waits for:
the traffic forces resolutions. Give the zone its own way in from a side node off the main lane, and a way out of its
own. With such a waiting bay and a separate exit, a block of dead-end aisles runs with nothing forced and every entry
certified.

## What a zone costs

- **Run time:** about 2 to 5 times a run without zones, mostly the look-ahead of *Avoid*.
- **Throughput:** a zone of capacity 1 makes vehicles wait at its edge (a one-lane bridge takes longer than two lanes).
- **Crossings where vehicles turn** (an AMR crossing as a box of four nodes): with capacity 1, a vehicle in the box that
  waits for the node past it holds the whole box. *Avoid* then cannot certify some entries, and a few resolutions are
  forced. A one-way grid with reserved nodes is free of deadlocks without box zones. Use a zone there only to model the
  floor's own rule, at capacity 2 or 3 if the rule allows it.

Watch `traffic.uncertified_entries` and `traffic.deadlocks_resolved` in a run with zones: 0 and 0 is the aim.
