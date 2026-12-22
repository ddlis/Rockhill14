"""Validate avatar hand sheets for current and future Rockhill clothing ports (requires Pillow)."""
import json
from pathlib import Path

from PIL import Image


def validate(root):
    for meta in sorted(root.rglob("*.rsi/meta.json")):
        data = json.loads(meta.read_text(encoding="utf-8-sig"))
        states = {s["name"]: s for s in data["states"]}
        if not any(s.startswith("equipped-") for s in states):
            continue
        folder = meta.parent
        w, h = data["size"]["x"], data["size"]["y"]
        icon = Image.open(folder / "icon.png").convert("RGBA").crop((0, 0, w, h))
        both = []
        for side in ("left", "right"):
            state = "inhand-" + side
            assert states.get(state, {}).get("directions") == 4, (folder, state, "expected four directions")
            with Image.open(folder / (state + ".png")) as sheet:
                sheet = sheet.convert("RGBA")
            cols = sheet.width // w
            frames = [sheet.crop(((i % cols)*w, (i // cols)*h, (i % cols+1)*w, (i // cols+1)*h)) for i in range(4)]
            assert all(frame.getbbox() and frame.tobytes() != icon.tobytes() for frame in frames), (folder, state, "empty or copied floor icon")
            assert len({frame.tobytes() for frame in frames}) > 1, (folder, state, "identical for every direction")
            both.append(frames)
        assert both[0][0].tobytes() != both[1][0].tobytes(), (folder, "identical south-facing hands")
        print(folder.name + ": OK")


if __name__ == "__main__":
    validate(Path(__file__).resolve().parents[1] / "Resources/Textures/Rockhill/Clothing")
