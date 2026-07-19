import json
simhub_profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"

try:
    with open(simhub_profile_path, 'r', encoding='utf-8') as f:
        data = json.load(f)

    active_id = data.get("activeProfileId")
    for profile in data.get("Profiles", []):
        if profile.get("ProfileId") == active_id:
            effects = profile.get("EffectsContainers", [])
            if len(effects) >= 10:
                gun_effect = effects[9]
                old_formula = gun_effect["FrontLeftFormula"]["Expression"]
                # Replace the physics check with a pure trigger check
                new_formula = old_formula.split("if (!isFiring) return 0;")[0] + "if (isFiring) return 100;\nreturn 0;"
                gun_effect["FrontLeftFormula"]["Expression"] = new_formula
                gun_effect["FrontRightFormula"]["Expression"] = new_formula
                gun_effect["RearLeftFormula"]["Expression"] = new_formula
                gun_effect["RearRightFormula"]["Expression"] = new_formula
                
    with open(simhub_profile_path, 'w', encoding='utf-8') as f:
        json.dump(data, f, indent=2)
except Exception as e:
    pass
