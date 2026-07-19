import json
import os

profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"

with open(profile_path, 'r', encoding='utf-8') as f:
    data = json.load(f)

active_id = data.get("activeProfileId")
for profile in data.get("Profiles", []):
    if profile.get("ProfileId") == active_id:
        effects = profile.get("EffectsContainers", [])
        for effect in effects:
            formula = effect.get("FrontLeftFormula", {}).get("Expression", "")
            # Replace IL2Korea. with IL2KoreaPlugin.IL2Korea.
            new_formula = formula.replace("'IL2Korea.", "'IL2KoreaPlugin.IL2Korea.")
            
            # Make sure we didn't double replace
            new_formula = new_formula.replace("'IL2KoreaPlugin.IL2KoreaPlugin.", "'IL2KoreaPlugin.")
            
            effect["FrontLeftFormula"]["Expression"] = new_formula
            effect["FrontRightFormula"]["Expression"] = new_formula
            effect["RearLeftFormula"]["Expression"] = new_formula
            effect["RearRightFormula"]["Expression"] = new_formula
            effect["AlwaysExecute"] = True

with open(profile_path, 'w', encoding='utf-8') as f:
    json.dump(data, f, indent=2)
print("Updated formulas in place!")
