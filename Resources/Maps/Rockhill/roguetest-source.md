# Redmoon Roguetest

This separate Rockhill map uses the real Roguetest layout from
[BlueMoon-Labs/Redmoon-Keep](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/_maps/map_files/roguetest/roguetest.dmm),
pinned at `cc1361073dafc5056d691c789d35d108d947865f`.
The source DMM SHA-256 is
`de07fe4d473ab1f4314f25bccbcebae6efc636c133c36a26f06ee01ddfad6d89e`.
Its map selection is defined by upstream `_maps/roguetest.json`.

## Try it

The map prototype is `RockhillRogueTest`. To select it for the next round,
use the admin console command `forcemap RockhillRogueTest`, then
`restartroundnow` if a round or lobby map is already loaded. Start normally
from the new lobby (or use `startround`). Use `forcemap ""` to clear that selection. Neither the
Dev map nor the default map pool was changed. The `loadgamemap` command
can also load it into a separate unused map ID, for admin inspection.

## Conversion fidelity

- The only authored DMM layer is 255 Р“вЂ” 255 at z=1. All 1,403 non-placeholder
  positions are inside x=9РІР‚вЂњ46 and y=23РІР‚вЂњ65, and retain their source coordinates
  and orientation. There is no arbitrary map rotation or world offset.
- There are 1,265 physical terrain cells. The other 138 authored positions
  are area-only overlays, not floor; they and the 63,622 base placeholder
  cells remain void. BYOND area identifiers were read but not rebuilt as
  environmental triggers.
- The nine original late-join positions are preserved. An invisible
  round-start job marker at each matching coordinate supports Rockhill
  station spawning without adding new rooms or moving scenery.
- Original verified floor, walls, trees, furnishing, machines and display art
  are sourced through `Resources/Textures/Rockhill/Roguetest/source-palette.tsv`
  and `source-display-items.tsv`. The accompanying NOTICE follows the
  upstream per-asset license terms and attribution.
- Explicit authored icon overrides are retained. Randomized native cobblestone, table, and selected cardinal floor
  variants are selected deterministically. Dense turfs
  use attached wall entities with an underlying support tile required by
  Robust. BYOND neighbor blending, all dynamic dyes and overlays, and
  exact changing time-of-day/area lighting are not implemented. The map
  has fixed ambient light, breathable air and gravity for playtesting. Air
  is present at the start even inside originally enclosed rooms.
- Converted machines and most display items are scenery, not ports of their
  original behavior. Existing Rockhill gear such as the iron mace keeps its
  real behavior. The nasal helmets at BYOND (11,35) and steel half-plates at (13,41)
  are wearable, not display props; their original counts and placements are preserved. Source classes without a verified usable sprite are omitted,
  not silently replaced by unrelated assets. The converter reports each
  omitted type and occurrence, including test-only in-hand debug items.

Regenerate from the pinned source with:

```sh
python Tools/convert_rockhill_roguetest.py path/to/roguetest.dmm
```

Use `--dry-run` for the coverage report without writing map data.
