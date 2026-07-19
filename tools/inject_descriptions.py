import json
simhub_profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"

labels = [
    "Light Turbulence / Engine Vibrations", # 0
    "High G-Force Stress",                  # 1
    "Unused Effect",                        # 2
    "Aerodynamic Drag / Deceleration",      # 3
    "Lateral Slip / Sway (Left)",           # 4
    "Unused Effect",                        # 5
    "Vertical Heave / Pitching",            # 6
    "Heavy Turbulence / Hard Landing",      # 7
    "Stall Buffeting / Spin",               # 8
    "Gun Fire (Trigger Sync)"               # 9
]

try:
    with open(simhub_profile_path, 'r', encoding='utf-8') as f:
        data = json.load(f)

    active_id = data.get("activeProfileId")
    for profile in data.get("Profiles", []):
        if profile.get("ProfileId") == active_id:
            effects = profile.get("EffectsContainers", [])
            for i, effect in enumerate(effects):
                if i < len(labels):
                    effect["EffectName"] = labels[i]
                    effect["DefaultName"] = labels[i]
                    
                    # Fix straight and level flight intensity
                    # Effect 0 (Engine Vibration) has a deadzone of 0.5. Let's increase it to 1.5 to ignore tiny vibrations.
                    if i == 0:
                        f_exp = effect["FrontLeftFormula"]["Expression"]
                        f_exp = f_exp.replace("var deadzone = 0.5;", "var deadzone = 1.5;")
                        effect["FrontLeftFormula"]["Expression"] = f_exp
                        effect["FrontRightFormula"]["Expression"] = f_exp
                        effect["RearLeftFormula"]["Expression"] = f_exp
                        effect["RearRightFormula"]["Expression"] = f_exp
                        
                    # Effect 6 (Vertical Heave) has deviation < 0.3. Let's increase threshold to 0.6
                    if i == 6:
                        f_exp = effect["FrontLeftFormula"]["Expression"]
                        f_exp = f_exp.replace("if (deviation < 0.3)", "if (deviation < 0.6)")
                        f_exp = f_exp.replace("deviation - 0.3", "deviation - 0.6")
                        effect["FrontLeftFormula"]["Expression"] = f_exp
                        effect["FrontRightFormula"]["Expression"] = f_exp
                        effect["RearLeftFormula"]["Expression"] = f_exp
                        effect["RearRightFormula"]["Expression"] = f_exp

    with open(simhub_profile_path, 'w', encoding='utf-8') as f:
        json.dump(data, f, indent=2)
except Exception as e:
    pass
