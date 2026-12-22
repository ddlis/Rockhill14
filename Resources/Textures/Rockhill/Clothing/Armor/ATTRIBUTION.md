# Native Redmoon armor

Original Roguetown clothing contributors, inherited by BlueMoon-Labs/Redmoon-Keep.
The inherited sprites are licensed [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/).
See the [pinned Redmoon license and credits](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/README.md#license);
the source atlases do not identify individual artists for these states.

Sources at cc1361073dafc5056d691c789d35d108d947865f:
- [armor item art](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/armor.dmi),
  [armor worn art](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/onmob/armor.dmi),
  [armor sleeves](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/onmob/helpers/sleeves_armor.dmi):
  halfplate, halfplate_f, r_halfplate/l_halfplate and female variants.
- [helmet item art](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/head.dmi),
  [helmet worn art](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/onmob/head.dmi):
  nasal.
- [armor source](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/code/modules/clothing/rogueclothes/armor/armor.dm),
  [helmet source](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/code/modules/clothing/rogueclothes/hats/hats.dm).

The original 32x32 item and worn images are extracted without rescaling. Half-plate torso
and sleeve overlays are combined in the original south/north/east/west order, separately
for male and female wearers. The nasal helmet has one unisex worn sheet.
Held sprites are separately adapted from the native item art to the existing Rockhill hand
positions, not copies of the dropped icon. HUD Icon is explicitly separate from the world Sprite.
For future ports run Tools/check_rockhill_clothing_icons.py, and check held, dropped, equipped
and HUD views in both hands and all four directions.

The actual compiled Redmoon project includes modular_redmoon/code/modules/clothing/rogueclothes/armor.dm
after the base armor definitions ([roguetown.dme](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/roguetown.dme)).
The [modular plate override](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/modular_redmoon/code/modules/clothing/rogueclothes/armor.dm#L241)
adds ARMS to CHEST|GROIN|VITALS, reflected in Chest/Stomach and both upper-arm zones.
The modular hats source does not redefine the base nasal helmet.

The item examination displays the ten original armor-rating letters/colors from
[items.dm](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/code/game/objects/items.dm#L1273)
for the implemented blunt, slash, and stab damage types. The armor-class labels
follow [clothing.dm](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/code/modules/clothing/clothing.dm#L83).
