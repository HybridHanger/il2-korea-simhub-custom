import json

profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"

names = [
    "Engine Vibration",
    "Stall Buffet",
    "Vertical Heave",
    "Structural Stress",
    "Forward Surge",
    "Deceleration",
    "Left Lateral Sway",
    "Right Lateral Sway",
    "Turbulence",
    "Gun Fire"
]

with open(profile_path, 'r', encoding='utf-8') as f:
    data = json.load(f)

active_id = data.get("activeProfileId")
for profile in data.get("Profiles", []):
    if profile.get("ProfileId") == active_id:
        effects = profile.get("EffectsContainers", [])
        for i, effect in enumerate(effects):
            if i < len(names):
                effect["Description"] = names[i]

with open(profile_path, 'w', encoding='utf-8') as f:
    json.dump(data, f, indent=2)

print("Descriptions injected!")
