"""Convert the pinned Redmoon Roguetest TGM (case-sensitive BYOND keys) to a Robust format 7 map.

Usage: python Tools/convert_rockhill_roguetest.py path/to/roguetest.dmm
Uses only verified native palettes in Resources; unrecognized placements are reported,
not manufactured. The original 255x255 coordinate origin is preserved.
"""
import argparse
import base64
from collections import Counter, defaultdict
import csv
import re
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PALETTE = ROOT / 'Resources/Textures/Rockhill/Roguetest'
COMMIT = 'cc1361073dafc5056d691c789d35d108d947865f'
SOURCE = '_maps/map_files/roguetest/roguetest.dmm'
VOID = {'/turf', '/area', '/area/rogue/indoors', '/area/rogue/outdoors'}
LATEJOIN = '/obj/effect/landmark/latejoin'
# These source Initialize() implementations randomize all four cardinals.
CARDINAL_VARIANTS = {
    '/turf/open/floor/rogue/dirt', '/turf/open/floor/rogue/dirt/road',
    '/turf/open/floor/rogue/blocks', '/turf/open/floor/rogue/carpet/lord/center',
}
PLAYABLE_GEAR = {
    'RockhillRogueTestDisplayClothingHeadRoguetownHelmet': 'RockhillNasalHelmet',
    'RockhillRogueTestDisplayClothingSuitRoguetownArmorPlate': 'RockhillArmorHalfPlate',
}
ENTRY = re.compile(r'(?ms)^"([a-zA-Z]+)" = \(\s*(.*?)\)\s*$')
BLOCK = re.compile(r'(?ms)^\((\d+),(\d+),(\d+)\) = \{"\s*(.*?)\s*"\}')
RECORD = re.compile(r'(/[\w/]+)\s*(?:\{([^}]*)\})?\s*(?:,|$)')


def parse(path):
    source = path.read_text(encoding='utf-8-sig')
    definitions = {}
    for key, raw in ENTRY.findall(source):
        atoms = RECORD.findall(raw)
        residue = RECORD.sub('', raw).strip()
        if key in definitions or not atoms or residue:
            raise ValueError(f'Bad TGM dictionary entry {key}: {residue!r}')
        definitions[key] = atoms
    lengths = {len(key) for key in definitions}
    if len(lengths) != 1:
        raise ValueError('Inconsistent or missing TGM dictionary keys')
    width = lengths.pop()
    cells = {}
    for x, y, z, body in BLOCK.findall(source):
        x, y, z = int(x), int(y), int(z)
        if z != 1:
            raise ValueError(f'Unexpected layer {z}; reference has one mapped layer')
        rows = body.splitlines()
        for row_index, row in enumerate(rows):
            row = row.strip()
            if len(row) % width:
                raise ValueError('Incomplete TGM grid key')
            # TGM rows are north to south; BYOND world Y increases northward.
            for column in range(0, len(row), width):
                position = (x + column // width, y + len(rows) - 1 - row_index)
                if position in cells:
                    raise ValueError(f'Overlapping source blocks at {position}')
                cells[position] = row[column:column + width]
    if len(cells) != 255 * 255 or (1, 1) not in cells or (255, 255) not in cells:
        raise ValueError(f'Expected the complete mapped 255x255 layer, found {len(cells)} cells')
    return definitions, cells


def read_tsv(name):
    with (PALETTE / name).open(encoding='utf-8-sig', newline='') as stream:
        return list(csv.DictReader(stream, delimiter='\t'))


def convert(path):
    defs, cells = parse(path)
    palette = defaultdict(list)
    for row in read_tsv('source-palette.tsv') + read_tsv('source-display-items.tsv'):
        if row.get('direction', 'south') == 'south' or row['source_type'] in CARDINAL_VARIANTS:
            palette[row['source_type']].append(row['prototype'])
    unsupported = Counter()
    territories = Counter()
    terrain = {}
    placements = defaultdict(list)
    coordinates = defaultdict(list)

    for (x, y), key in sorted(cells.items()):
        codes = defs[key]
        for atom, _ in codes:
            if atom.startswith('/area'):
                territories[atom] += 1
        for atom, metadata in codes:
            if atom in VOID or atom.startswith('/area/'):
                continue
            if atom == LATEJOIN:
                placements['SpawnPointLatejoin'].append((x, y))
                placements['SpawnPointAnyJob'].append((x, y))
                coordinates[atom].append((x, y))
                continue
            override = re.search(r'icon_state\s*=\s*"([^"]+)"', metadata)
            lookup = f'{atom} {{icon_state={override[1]}}}' if override else atom
            variants = palette.get(lookup)
            if not variants:
                unsupported[lookup] += 1
                continue
            # Native cobble/table pick between several states at runtime. Use a stable
            # coordinate-dependent replacement (explicit overrides still win).
            if lookup == '/obj/structure/table/wood' and (x * 19 + y * 31) % 2:
                variants = palette['/obj/structure/table/wood {icon_state=tablewood2}']
            proto = variants[(x * 19 + y * 31) % len(variants)]
            coordinates[atom].append((x, y))
            if 'RogueTestTile' in proto:
                terrain[x - 1, y - 1] = proto
            else:
                if 'RogueTestWall' in proto:
                    # An anchored dense wall requires a real support tile in Robust.
                    # Exact native wall art covers this otherwise hidden backing.
                    terrain[x - 1, y - 1] = 'RockhillRogueTestTileBlocks'
                placements[proto].append((x, y))

    return terrain, placements, unsupported, territories, coordinates


def make_map(terrain, placements):
    tile_names = ['Space'] + sorted(set(terrain.values()))
    tile_ids = {tile: index for index, tile in enumerate(tile_names)}
    chunks = defaultdict(lambda: bytearray(16 * 16 * 7))
    for (x, y), tile in terrain.items():
        chunk = chunks[x // 16, y // 16]
        struct.pack_into('<iBBB', chunk, ((y % 16) * 16 + x % 16) * 7, tile_ids[tile], 0, 0, 0)
    # Seed sealed rooms as well as the exterior map atmosphere. Robust's
    # version 2 gas serializer uses 4x4 masks independently of grid chunks.
    walls = {(x - 1, y - 1) for proto, points in placements.items()
             if 'RogueTestWall' in proto for x, y in points}
    gas_chunks = defaultdict(int)
    for x, y in terrain.keys() - walls:
        gas_chunks[x // 4, y // 4] |= 1 << ((y % 4) * 4 + x % 4)
    count = 2 + sum(len(points) for points in placements.values())
    lines = [
        f'# Generated from BlueMoon-Labs/Redmoon-Keep {COMMIT}:{SOURCE}',
        '# See roguetest-source.md for source attribution, extent, and limitations.',
        'meta:', '  format: 7', '  category: Map', '  engineVersion: 298.0.0',
        '  forkId: ""', '  forkVersion: ""', '  time: 12/20/2026 00:00:00',
        f'  entityCount: {count}', 'maps: [1]', 'grids: [2]', 'orphans: []', 'nullspace: []', 'tilemap:',
        *[f'  {i}: {tile}' for i, tile in enumerate(tile_names)],
        'entities:', '- proto: ""', '  entities:', '  - uid: 1', '    components:',
        '    - type: MetaData', '      name: Redmoon Roguetest',
        '    - type: Transform', '    - type: Map', '      mapPaused: True',
        '    - type: GridTree', '    - type: Broadphase', '    - type: OccluderTree',
        '    - type: MapLight', "      ambientLightColor: '#FFFFFFFF'",
        '    - type: MapAtmosphere', '      space: False', '      mixture:',
        '        temperature: 293.15', '        volume: 2500', '        moles:',
        '          Oxygen: 21.824879', '          Nitrogen: 82.10312', '        immutable: True',
        '  - uid: 2', '    components:', '    - type: MetaData', '      name: Roguetest',
        '    - type: Transform', '      parent: 1', '    - type: BecomesStation', '      id: RockhillRogueTest',
        '    - type: Broadphase', '    - type: OccluderTree', '    - type: GridPathfinding',
        # Explicit empty roof mask prevents the default black roof on the station grid.
        '    - type: Roof',
        '    - type: Gravity', '      enabled: True', '      inherent: True',
        '    - type: GridAtmosphere', '      version: 2', '      data:', '        chunkSize: 4',
        '        uniqueMixes:', '        - temperature: 293.15', '          volume: 2500',
        '          moles:', '            Oxygen: 21.824879', '            Nitrogen: 82.10312',
        '        tiles:',
    ]
    for (x, y), mix_mask in sorted(gas_chunks.items()):
        lines += [f'          {x},{y}:', f'            0: {mix_mask}']
    lines += ['    - type: MapGrid', '      chunks:']
    for (x, y), chunk in sorted(chunks.items()):
        lines += [f'        {x},{y}:', f'          ind: {x},{y}',
                  f'          tiles: {base64.b64encode(chunk).decode()}', '          version: 7']
    uid = 2
    for proto, points in sorted(placements.items()):
        # Promote native display placements as their gameplay ports become available.
        # Keep the old sort key so upgrading gear never renumbers unrelated entities.
        placed_proto = PLAYABLE_GEAR.get(proto, proto)
        lines += [f'- proto: {placed_proto}', '  entities:']
        for x, y in points:
            uid += 1
            lines += [f'  - uid: {uid}', '    components:', '    - type: Transform',
                      '      parent: 2', f'      pos: {x - 0.5:g},{y - 0.5:g}']
    return '\n'.join(lines) + '\n'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('--output', type=Path, default=ROOT / 'Resources/Maps/Rockhill/roguetest.yml')
    parser.add_argument('--dry-run', action='store_true')
    args = parser.parse_args()
    terrain, placements, unknown, areas, coordinates = convert(args.source)
    for source, count in sorted(unknown.items()):
        print(f'Unsupported {count:4d} {source}')
    print('Source area counts:', dict(areas))
    print('Source latejoin positions:', coordinates[LATEJOIN])
    for source in ('/turf/open/floor/rogue/cobble', '/turf/open/floor/rogue/dirt/road',
                   '/turf/closed/wall/mineral/rogue/stone/moss', '/obj/structure/closet/crate/chest',
                   '/obj/machinery/anvil', '/obj/structure/flora/roguetree'):
        print(source, len(coordinates[source]), coordinates[source][:4])
    print(f'{len(terrain)} non-void tiles; {sum(map(len, placements.values()))} map entities + two roots')
    if not args.dry_run:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(make_map(terrain, placements), encoding='utf-8', newline='\n')


if __name__ == '__main__':
    main()
