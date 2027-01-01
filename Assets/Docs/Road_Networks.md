# Roads: speed limits, the fastest way, and networks from a map

The tutorial *Roads from a Map* (*SimuLean ▸ Tutorials*) brings in a small map with you.

For transport between sites (a depot and its customers, plants and suppliers) and for slow zones inside one. To see it work,
place *Road Deliveries* (Library, pack *Roads*, *Templates*): a depot, three customers, four lorries and a small invented network. The example
`Assets/SimuLean.Packs/Roads/Scenes/Road_Map.unity` delivers on a network imported from a map file, with its study in the card, and
`Europe_Stores.unity`, beside it, between twelve cities on the main roads of Europe. `Shop_Rounds.unity` serves fifteen shops from one
warehouse, several orders a lorry ([rounds](Planners.md#rounds-several-loads-per-trip)). To start
your own, the same pack has *Road Network* (the classes of road with their limits) and *Lorries*, which take the fastest way of it.

## Speed limits

On the *Transport Network*, a track has a **Max Speed** in **m/s** (0 = none), whatever time unit the model uses. A lorry at
22 m/s takes a track limited to 14 m/s at 14. To give many tracks one limit, add an entry under **Profiles** (a kind of
road, a slow zone) and write its name in the *Profile* of each of them. A track's own limit goes first, so changing the profile's does
nothing to that track; those of a map usually have one. A study says how many it leaves out.

A profile also has a **Speed Factor**, which multiplies the limits of its tracks. In a study, *the same day with the main roads a
fifth slower* is one factor: `network:primary.speedFactor` = `1|0.8`. It is not a percentage: 80 would take the limits away (a warning says so).

A limit that nobody reaches changes nothing.

## The shortest way or the fastest

*Route By*, in a team that travels by *Network*: **Distance** (the default) takes the shortest way, **Time** the one that takes
the least time at the speed the vehicle has. Empty and loaded may take different ways: a lorry that is slow when loaded gains
less by the motorway. Distances in the results are those driven.

`Time` counts the limits, not the queues: it does not know that a road is full. *Calibrated* travel keeps the times it was
measured with: limits do not change them, and a message says so.

## A network from a map

The module in `Assets/SimuLean.Gis` reads roads and places from a file and makes a network of them. The model keeps the
network, not the map: it runs without the file, the module or a connection.

**The file**, in longitude and latitude (WGS84):

- **GeoJSON** — what a GIS program or a public data service exports. Its lines are the roads, its points the places (or, if you say a tag,
  the points and the outlines that have it).
- **OpenStreetMap XML** (`.osm`). Its roads are the ways with a `highway` tag; you say which tag marks a place (`shop`, or
  `amenity=hospital`). A place drawn as an outline is taken at the middle of it.

Each file may have a tag of its own: the shops of an `.osm`, and every point of your own layer. Of a GeoJSON file, the import names the
points it left out for lacking the tag (five a file). Of an `.osm`, whose points are mostly the bends of its roads, it does not: when no tag was given, or
nothing in the file has the one given, it says so, with the shops and amenities there are.
A new tag for all the files replaces those of an earlier import; only a file that was given none keeps having none.

The text is read in the encoding the file declares, or else in UTF-8: another one is refused, not guessed.

**From the editor:** *SimuLean window ▸ Build ▸ From a file ▸ Roads from a Map…*. Add the files; the window looks at them and shows what they do not
say (below). *Import* when it has its answers. The roads
are saved in an asset beside the model (a copy of the model has its own), not as thousands of objects; each place is a *Transport Node* to give as the *Location*
of an element; the roads are painted on the floor by class. Import a corrected file on the same network and the roads are
replaced and the places moved. The import says which places moved and how far, and the kilometres of each class of road before and after. A class's limit that you
changed in the roads' asset goes back to that of the import, and it says which and from what to what. A place keeps the height you gave it. The elements on a place
keep it as their *Location* but stay where you drew them (at another scale too): it names those left away from their place, for you to move them. The roads are saved at once: leaving the scene without saving does not bring the former ones back.
A map of somewhere else, or with latitude and longitude the wrong way round, is told when it goes over another. From an agent: `simulean_import_roads file=roads.geojson;customers.geojson`.

### A layer of your own (QGIS and others)

Export it as **GeoJSON** in **EPSG:4326** (in QGIS: right click on the layer ▸ *Export* ▸ *Save Features As…*). Its columns may have any
name. The window asks only what the data lack:

| It asks | For instance |
|---|---|
| Which column says the class of a road, its limit, whether it is one-way, the name of a place | `kind`, `limit`, `dir`, `customer` |
| What to do with each class it does not know | `A-road` 90 km/h; `Toll` as a motorway (one-way, no places on it); `Farm` left out |
| The speed to assume where the data say no limit | 70 km/h on the 12 km of `primary` without one |
| What a direction code means | `H`: one-way as the road is drawn |
| Roads that end beside another (within 1 m), or cross it, without a common point | join them, or one passes over the other |

A road that ends beside itself, or crosses itself, counts too. A wider gap is not joined: the window says how many ends stop within 25 m of another road, how far and where (`joinReach` = the metres to join, 1 by default).
A bridge or a tunnel is known by the columns of OpenStreetMap (`bridge`, `tunnel` = `yes`): give yours those names, or the crossing is among those asked about.
The way between a place and its road is driven at 20 km/h (class `access`; `network:access.speedFactor` changes it).

*assumed* is a proposal: change it, or accept them all with *Import with These Assumptions*. *needs an answer* is what only you know.
The report says what was assumed and on how many kilometres. The answers are kept with the roads, so a corrected file asks only
what is new. To an agent the same comes as `questions`, and the answers are JSON:
`answers={"classProperty":"kind","classes":{"A-road":90,"Farm":"no"}}`. The keys: `classProperty`, `speedProperty`, `speedUnit` (`km/h`, `mph`), `oneWayProperty`,
`nameProperty`, `tag` (one answer, or one for each file); `classes`, `oneWay` (one for each value of the data); `ends` (`join`, `leave`), `crossings` (`over`, `join`),
`joinReach`, `scale`, `tolerance` (metres a curve may be simplified by), `reach` (metres from a place to its road), `lorries` and `elsewhere` (`yes`: a map far from the one the network had is meant; the window's *Another Region*).

That a map seems to lie somewhere else is kept with the roads: the check and every run of the model tell it until a new import puts it right. A place joined to
another road is told by the import, and stays in the roads' asset (*About*). A map far away that is meant
is answered with `elsewhere`; the answer holds for that map, not for the next one.

### Download an area

*Download an Area…* in the same window (or `simulean_download_roads`):

1. **Turn a server on.** None is on when you start: each says the rule of its owner, and turning it on says you accept it. The choice is yours
   and of this computer. *Add a Server* takes any other: an *Overpass* server, or an address of your own that answers GeoJSON, such as
   `https://maps.example.com/items?f=json&bbox={west},{south},{east},{north}`.
2. **Say where:** paste the link of a map page (go to the place in openstreetmap.org and copy the address) and the kilometres around.
3. **Say what:** the main roads, or the streets too; and, from OpenStreetMap, the places with a tag (`shop=supermarket`).

The file is saved beside the model with a note of its origin and licence, and added to the import. The server gets the area
and the classes of road, nothing of your model. The pages of BBBike and Geofabrik give files to download by hand.

### See the map under the roads

*The Map under the Roads…* in the same window, once the roads are in the scene (or `simulean_map_picture`), lays an aerial photo or a street
map under them, in its place and at their scale:

- **From a server.** Turn one on, as for the roads, and press *Put It under the Roads*. The official photo and street map of Spain (IGN) come ready.
  *Add a Server* takes any other map service (WMS): its address with `{west}`, `{south}`, `{east}`, `{north}`, `{width}` and `{height}`, in
  `CRS:84` (longitude and latitude).
- **A picture of yours**, PNG or JPEG in EPSG:4326 (longitude and latitude), north up. Export it from your GIS program with its world file
  (`.pgw`, `.jgw`), which says the rectangle it covers, or write the rectangle.

It is one picture of up to 4096 pixels a side: over 10 km, some 2.5 m of ground each. It is saved beside the roads with a note of its origin, so
changing between two you have asks nothing again, and it follows the roads when you import them at another scale. *Opacity* makes it paler; in Play
the key M shows and hides it. It is only drawn: no result changes. Name its source where you show the scene.

**On a large map**, a country or more, one picture shows only the shape of the land. *Finer round Each Place* lays sharper pictures over it, only round
the depots and customers: one kilometre round each is one metre a pixel. Places near each other share one; twelve at most
(`simulean_map_picture around=1`).

### See the buildings round the places

*The Buildings round the Places…* in the same window (or `simulean_map_buildings`) raises the buildings of the map as simple volumes: their outline,
courtyards included, up to their height.

1. **Which.** Those with some part within 0.3 km of each place of the network, or those of an area you say. A town has thousands in each square kilometre, so they are
   raised only where you ask: on a map of a continent too, only round the places.
2. **From where.** OpenStreetMap, by the same servers as the roads, or a file of yours: a layer of outlines (GeoJSON in longitude and latitude) or an `.osm`.
3. **How high.** By their height or their floors (3 m each) in the data. It says how many have neither and asks what height to take, proposing the
   middle one of the others. In a layer of yours, *Which Is the Height* says which property has it. By kind: `answers={"heights":{"industrial":10}}`.
   *Vary It* (`spread`) makes each of those a little higher or lower, so a street is not all alike; what the data say is not touched.

Unity stays light: they are grouped in squares of 500 m that are not drawn when seen from very far, above 5000 it asks first and above 20 000 it
refuses and says to ask for less. Their shapes are saved in a file beside the roads, with the credit. They follow the roads when you import them at another
scale, and raising them again replaces them. They are only drawn: no result changes, and nobody walks round them. An outline that crosses itself is left out, and a
courtyard that touches the wall is drawn as roof; it says how many.

**From code** (a tool of your own, without Unity):

```csharp
GeoMap map = GeoFiles.Read("roads.geojson").Add(GeoFiles.Read("customers.geojson")).Place("Depot", -8.23, 43.48);
RoadImportResult made = RoadImport.Build(map, new RoadImportSettings { Tolerance = 10, Scale = 100 });
model.Network = made.Network;
Console.WriteLine(made.Report);
```

What it does, in order:

1. **Keeps the classes of road in *Classes***, each with the speed its roads have when the data say none. Those of
   OpenStreetMap that a lorry drives come ready. For other data *Reading* says which property has the class, the speed and the
   direction, and *Values* which class a value is; `RoadSurvey.Of(map, answers)` finds out what is missing. Roads where nobody may enter are left out (add `hgv` to *AccessProperties* for lorries).
2. **Joins roads where they share a point.** Two that cross without one are a bridge and a road: they are not joined, unless you say so (*JoinEnds*,
   *JoinCrossings*). Points of two files with the same negative number (a number that an editor gives until it is saved) are two points, and so are
   two with the same number more than 100 m apart; it says how many. A bridge is joined at its ends only. A road whose points the file lacks is cut there, and it says how many lack some in the
   middle or all of them.
3. **Leaves out what one cannot reach and come back from**, and says how many kilometres.
4. **Joins each place to the nearest road**, never on a motorway, a bridge or a tunnel. One farther than *PlaceReach* is an error, which
   says what to do: correct it, bring a map with its road, or the reach that would join it in a straight line.
5. **Leaves out points that only draw a curve**, within *Tolerance* metres. The length stays that of the road.
6. **Draws it at the scale you say** (`Scale = 100` is 1:100). Lengths and speeds stay real. In a team that travels in a straight line the
   distance would be the drawing's: use *Network*.

**Read the report.** Data have holes: roads that say no speed, lines that are not cut where they meet. It says what
was kept, what was left out and why.

It also says at what latitude the middle of the data is: if it is not yours, latitude and longitude are the wrong way round in the file.

**How exact.** Lengths are measured on the ground, point to point, and kept to the centimetre: within 0.01 % at the size of a region. A place less
than half a metre from a point of a road is joined at that point.

A place that is no longer in the files stays in the scene, and the import says so. The places are nodes with the names they have in the data (without `.` or `:`); of several with one name, the second is `Shop 2`, the third `Shop 3`. Elements stand on them (`location`). The same file
gives the same names, so a study still finds its factors after importing a corrected one.

The roads reach a place by its id, which is its name unless its *Node Id* says another. To rename a place in the scene, give it the old name as *Node Id*; the
rename command and the check remind you. When no road of a new map reaches a place where a team starts or an element stands, the import says which.

**What it does not do:** city traffic, traffic lights, turns that are not allowed, limits by hour or lane. Times are those of an
empty road: to test how much that matters, lower the *Speed Factor* of a class.

Lorries on roads run without *Traffic* control, which lets one vehicle at a time on each track: right for an aisle, not for a road.

**Before you publish a map** read the licence of its data. OpenStreetMap asks you to name it (*© OpenStreetMap contributors*), and to share a database
made from it under the same terms. A file downloaded here has its credit in the note beside it and in the asset of the roads: write it in the model card.
