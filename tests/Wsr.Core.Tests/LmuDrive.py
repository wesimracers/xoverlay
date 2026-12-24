"""Makes LmuDrive.duckdb.gz, an invented recording in the form in which LMU writes its own. Needs duckdb 1.4.0, the version in LMU's folder.

The track is a circle of 2000 m, driven to the left. The drive: out of the garage, lap 5 with a hole of 0.6 s in the clock, lap 6 that does not
count, lap 7 with a stop before the line (20 litres, new tyres of another kind), lap 8 out of the pit lane, lap 9, and back into the garage.
"""
import duckdb, gzip, json, math, os

LAP, RADIUS, RATE = 2000.0, 2000 / math.tau, 20
speed_at = lambda place: 50 + 8 * math.sin(math.tau * place / 500)
rows, laps, times, pits, gear, ground, tyres = [], [], [], [], [], [], []
clock, driven, count, fuel, tread, wait = 100.0, 50.0, 3, 60.0, 100.0, 5.0
begun, lane, last_gear, official = clock, True, None, -1.0
stopped = False
laps.append((clock, count)); times.append((clock, 0.0)); pits.append((clock, 1)); ground.append((clock, 0, 0, 0, 0)); tyres.append((clock, 0, 0, 0, 0))
while driven < 7 * LAP - 60:
    place = driven % LAP
    lap = int(driven // LAP) + 4
    in_lane = (lap == 4 and place < 150) or (lap == 7 and place > 1900) or (lap == 8 and place < 100) or (lap == 10 and place > 1880)
    if in_lane != lane:
        lane = in_lane
        pits.append((round(clock, 4), int(lane)))
    if lap == 7 and place > 1950 and not stopped:
        stopped, wait, fuel, tread = True, 20.0, fuel + 20, 100.0
        tyres.append((round(clock + 15, 4), 1, 1, 1, 1))
    speed = 0.0 if wait > 0 else 16.0 if lane else speed_at(place)
    push = 0.0 if wait > 0 or lane else 8 * math.tau / 500 * math.cos(math.tau * place / 500) * speed
    new_gear = 1 if speed < 20 else 5 if speed > 50 else 4
    if new_gear != last_gear: gear.append((round(clock, 4), new_gear)); last_gear = new_gear
    off = 2 if lap == 6 and 1000 < place < 1120 else 0
    if off != ground[-1][1]: ground.append((round(clock, 4), off, off, off, 0))
    rows.append((clock, driven, place, lap, speed, push, fuel, tread))
    step = 1 / RATE + (0.6 if lap == 5 and 990 < place < 993 else 0)
    wait -= step
    clock += step
    before, driven = driven, driven + speed * step
    if speed > 0: fuel -= speed * step * 1.5 / LAP; tread -= speed * step * 0.5 / LAP
    if driven // LAP > before // LAP:
        at = clock - (driven % LAP) / speed
        count += 1
        laps.append((round(at, 2), count))
        new = 0.0 if lap in (4, 6) else at - begun
        if new != times[-1][1]: times.append((round(at, 2), new))
        begun = at

target = 'LmuDrive.duckdb'
if os.path.exists(target): os.remove(target)
db = duckdb.connect()
db.execute(f"attach '{target}' as drive (block_size 16384)")
db.execute("use drive")
channels, events = [], []

def channel(name, rate, unit, kind, value):
    data = [value(i, r) for i, r in list(enumerate(rows))[::RATE // rate]]
    data = [d if isinstance(d, tuple) else (d,) for d in data]
    names = ['value'] if len(data[0]) == 1 else [f'value{i + 1}' for i in range(len(data[0]))]
    db.execute(f'create table "{name}" ({", ".join(f"{n} {kind}" for n in names)})')
    db.execute(f'insert into "{name}" values ' + ', '.join(str(d if len(d) > 1 else f'({d[0]!r})') for d in data))
    channels.append((name, rate, unit))

def event(name, unit, kind, data):
    names = ['value'] if len(data[0]) == 2 else [f'value{i + 1}' for i in range(len(data[0]) - 1)]
    db.execute(f'create table "{name}" (ts DOUBLE, {", ".join(f"{n} {kind}" for n in names)})')
    db.executemany(f'insert into "{name}" values ({", ".join("?" * (len(names) + 1))})', data)
    events.append((name, unit))

def heights(i, r):
    low = 0.05 - 0.005 * (r[4] / 50) ** 2
    four = [low, low + 0.001, low + 0.02, low + 0.021]
    step = r[4] / RATE
    if r[3] == 5 and 500 <= r[2] < 500 + step: four[0] = -0.01          # one value alone: a kerb
    if r[3] == 5 and 600 <= r[2] < 600 + 2 * step: four[1] = 0.03       # two in a row: the car
    if r[3] == 9 and 700 <= r[2] < 700 + 2 * step: four[3] = 0.9        # the game's own slip
    return tuple(round(h, 4) for h in four)

channel('GPS Time', 20, 's', 'DOUBLE', lambda i, r: round(r[0], 6))
channel('Ground Speed', 20, 'km/h', 'FLOAT', lambda i, r: round(r[4] * 3.6, 2))
channel('RideHeights', 20, 'm', 'FLOAT', heights)
channel('Lap Dist', 10, 'm', 'FLOAT', lambda i, r: round(r[2], 2))
channel('Throttle Pos', 10, '%', 'FLOAT', lambda i, r: 0.0)
channel('Throttle Pos Unfiltered', 10, '%', 'FLOAT', lambda i, r: 80.0 if r[5] >= 0 else 0.0)
channel('Brake Pos', 10, '%', 'FLOAT', lambda i, r: 0.0 if r[5] >= 0 else 30.0)
channel('Steering Pos', 20, '%', 'FLOAT', lambda i, r: -20.0)
channel('G Force Lat', 10, 'G', 'FLOAT', lambda i, r: round(-r[5] / 9.81, 3))      # up to version 1.4 the names of these two are swapped
channel('G Force Long', 10, 'G', 'FLOAT', lambda i, r: round(r[4] ** 2 / RADIUS / 9.81, 3))
channel('GPS Latitude', 10, 'deg', 'FLOAT', lambda i, r: round(60 + RADIUS * math.sin(math.tau * r[2] / LAP) / 111320, 6))
channel('GPS Longitude', 10, 'deg', 'FLOAT', lambda i, r: round(RADIUS * math.cos(math.tau * r[2] / LAP) / 55660, 6))
channel('Fuel Level', 5, 'L', 'FLOAT', lambda i, r: 0.0 if i == 1200 else round(r[6], 3))
channel('Virtual Energy', 5, '%', 'FLOAT', lambda i, r: 66500001792.0)
channel('Tyres Wear', 5, '%', 'FLOAT', lambda i, r: tuple(round(r[7] + k / 100, 3) for k in range(4)))
channel('Brake Thickness', 5, '%', 'FLOAT', lambda i, r: tuple(round(d - r[1] / LAP / 1000, 5) for d in (3.6, 3.6, 3.2, 3.2)))
channel('Track Temperature', 1, 'C', 'FLOAT', lambda i, r: round(30 + r[0] / 100, 1))
event('Lap', '', 'USMALLINT', laps)
event('Lap Time', 's', 'FLOAT', times)
event('In Pits', '', 'UTINYINT', pits)
event('Gear', '', 'TINYINT', gear)
event('SurfaceTypes', '', 'UTINYINT', ground)
event('TyresCompound', '', 'UINTEGER', tyres)
event('Minimum Path Wetness', '%', 'FLOAT', [(100.0, 0.0), (round(clock - 20, 2), 5.0)])
db.execute('create table "Clutch RPM" as select (1000 + 10 * range)::FLOAT as value from range(130000)')         # more than one group of rows
setting = lambda key, value, most, text, free=True, there=True: (key, {'key': key, 'value': value, 'minValue': 0, 'maxValue': most, 'stringValue': text, 'lastSavedStringValue': text, 'available': there, 'isFreeSetting': free, 'numChangesValue': 0})
setup = dict([setting('VM_STEER_LOCK', 7, 21, '540deg (18.5deg)'), setting('VM_FRONT_ANTISWAY', 3, 8, 'P3'), setting('VM_REAR_WING', 5, 11, '6.7 deg', free=False), setting('VM_FUEL_LEVEL', 60, 101, '0.60'), setting('VM_ENGINE_BOOST', 0, 1, 'N/A', there=False)]
             + [setting(f'WM_CAMBER-W_{w}', 20 + i, 28, f'-{2 + i / 10} deg') for i, w in enumerate(('FL', 'FR', 'RL', 'RR'))]
             + [setting(f'WM_COMPOUND-W_{w}', 1, 4, '98% Medium') for w in ('FL', 'FR', 'RL', 'RR')] + [setting('VM_REAR_TIRE_COMPOUND', 11, 13, 'Medium')] + [setting(f'VM_GEAR_{i}', i, 40, f'{i}. Gang, {200 - 10 * i} km/h') for i in range(1, 10)])
setup |= {'gearGraph': {'numForwardGears': 6, 'unit': 'kph'}, 'symmetric': True, 'notes': 'x' * 20000}
about = [('Version', '1'), ('DriverName', 'Private Person'), ('SteamID', '76500000000000000'), ('RecordingTime', '2026-05-01T18_00_00Z'), ('SessionTime', '11:30:22'), ('SessionType', 'Practice'), ('TrackName', 'Test Ring'),
         ('TrackLayout', 'Test Ring - Oval'), ('WeatherConditions', 'Leicht bewölkt'), ('CarName', 'Test Team 2026 #7:LM'), ('CarClass', 'GT3'), ('CarSetup', json.dumps(setup, ensure_ascii=False))]
for table, columns, data in (('channelsList', 'channelName VARCHAR PRIMARY KEY, frequency INTEGER, unit VARCHAR', channels), ('eventsList', 'eventName VARCHAR PRIMARY KEY, unit VARCHAR', events), ('metadata', 'key VARCHAR PRIMARY KEY, value VARCHAR', about)):
    db.execute(f'create table "{table}" ({columns})')
    db.executemany(f'insert into "{table}" values ({", ".join("?" * len(data[0]))})', data)
db.execute("checkpoint drive")
db.execute("use memory")
db.execute("detach drive")
with open(target, 'rb') as plain, gzip.GzipFile(target + '.gz', 'wb', 9, mtime=0) as packed: packed.write(plain.read())
print(len(rows), 'rows', laps, times, pits, tyres, os.path.getsize(target), os.path.getsize(target + '.gz'))
