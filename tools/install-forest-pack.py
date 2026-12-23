"""Install local railway models and forest ambience into the ignored game folder."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[1]
TARGET = ROOT / "ForesTycoon/Assets/Licensed"
MODELS = ("locomotive_002.glb", "train_platform_003.glb", "building_004.glb", "building_009.glb")
CUES = {
    "Wind": "Weather/Gentle_Wind_Loop.wav",
    "Rain": "Weather/Light_Rain_Loop_v1.wav",
    "Spring": "Forest/Forest_Ambience_Day_Loop_v1.wav",
    "Summer": "Forest/Forest_Ambience_Day_Loop_v2.wav",
    "Autumn": "Forest/Deep_Forest_Ambience_Loop.wav",
    "Winter": "Weather/Soft_Wind_Loop.wav",
    "Thunder": "Weather/Close_Thunder_v1.wav",
    "Deer": "Animals/Deer_Distance_Call.wav",
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Local folder containing models and sound_fx")
    args = parser.parse_args()
    models = args.source / "models/glb/Separate_assets_glb"
    if not all((models / name).is_file() for name in MODELS):
        parser.error("Select the pack containing the train and buildings in models/glb/Separate_assets_glb")
    for sample in (*MODELS, "Audio/manifest.json"):
        subprocess.run(["git", "check-ignore", "-q", str((TARGET / sample).relative_to(ROOT))],
                       cwd=ROOT, check=True)
    TARGET.mkdir(parents=True, exist_ok=True)
    for name in MODELS:
        shutil.copy2(models / name, TARGET / name)
    print(f"Installed {len(MODELS)} local models in {TARGET}")
    audio = args.source / "sound_fx"
    if audio.is_dir():
        with tempfile.TemporaryDirectory() as work:
            mapping = Path(work) / "cues.json"
            mapping.write_text(json.dumps(CUES), encoding="utf-8")
            subprocess.run([sys.executable, str(ROOT / "tools/install-nature-audio.py"),
                            "--source", str(audio), "--mapping", str(mapping)], check=True)


if __name__ == "__main__":
    main()
