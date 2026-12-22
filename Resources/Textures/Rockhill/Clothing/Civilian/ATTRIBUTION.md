# Native civilian starter clothing

Original Roguetown clothing contributors; artwork inherited by BlueMoon-Labs/Redmoon-Keep.
The inherited sprites are licensed [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/). See the
[pinned Redmoon license and credits](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/README.md#license); the source atlases do not identify an individual artist for these states.

Sources, all at `cc1361073dafc5056d691c789d35d108d947865f`:
- Tunic item and worn art: [shirts.dmi](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/shirts.dmi),
  [worn shirts](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/onmob/shirts.dmi),
  [arm sleeves](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/onmob/helpers/sleeves_shirts.dmi); `tunic`, `tunic_f`, `r_tunic`/`l_tunic` and their female variants.
- Work trousers worn art: [pants](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/onmob/pants.dmi) and
  [leg overlays](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/onmob/helpers/sleeves_pants.dmi); `trou` and matching left/right male/female layers.
- Ankle boots: [feet item art](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/feet.dmi) and
  [worn feet and side overlays](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/icons/roguetown/clothing/onmob/feet.dmi); `shortboots` and matching left/right male/female layers.
  The original item applies tint `#D5C2AA` in [shoes.dm](https://github.com/BlueMoon-Labs/Redmoon-Keep/blob/cc1361073dafc5056d691c789d35d108d947865f/code/modules/clothing/rogueclothes/shoes/shoes.dm).

Rockhill adaptation: the tunic and trousers share one wearable slot, native sleeve and leg overlays are composited
over the furniture-independent humanoid sheet, and the original 32Г—32 frames are not resized or retouched.
Drops and inventory thumbnails use the source tunic/boot item sprite. In hands, the same native artwork
is reduced and posed at the existing Rockhill left/right grip in each facing, an SS14 adaptation rather
than an upstream hand atlas (the upstream clothing hand sheets lack shortboots and undershirt states).
For new ports, keep the dropped Sprite, explicit HUD Icon, directional inhand-left/right states and
worn layers independent. Check pickup with each hand facing S/N/E/W, equip, then unequip: the item
must sit at the hand, show its thumbnail in the occupied slot, and clear that slot on removal.
Separate male and female worn RSI states preserve the original South/North/East/West order.
This is a clothing appearance port, not the upstream defense, integrity, equip timing or salvage system.
