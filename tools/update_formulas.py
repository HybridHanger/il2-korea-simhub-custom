import json
import os
from simhub_profile import load_json, write_json_safely

profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"

data = load_json(profile_path)

active_id = data.get("activeProfileId")
for profile in data.get("Profiles", []):
    if profile.get("ProfileId") == active_id:
        effects = profile.get("EffectsContainers", [])
        for effect in effects:
            # Preserve each corner's routing.  Copying the front-left formula
            # into every corner turns directional effects into all-corner effects.
            for corner in ("FrontLeftFormula", "FrontRightFormula", "RearLeftFormula", "RearRightFormula"):
                formula_data = effect.get(corner)
                if not formula_data:
                    continue
                formula = formula_data.get("Expression", "")
                new_formula = formula.replace("'IL2Korea.", "'IL2KoreaPlugin.IL2Korea.")
                new_formula = new_formula.replace("'IL2KoreaPlugin.IL2KoreaPlugin.", "'IL2KoreaPlugin.")
                formula_data["Expression"] = new_formula
            effect["AlwaysExecute"] = True

write_json_safely(profile_path, data)
print("Updated formulas in place!")
