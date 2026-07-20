import json
from simhub_profile import load_json, write_json_safely

profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"

data = load_json(profile_path)

active_id = data.get("activeProfileId")
for profile in data.get("Profiles", []):
    if profile.get("ProfileId") == active_id:
        effects = profile.get("EffectsContainers", [])
        if len(effects) >= 10:
            gun_effect = effects[9] # 10th effect is Gun Fire
            
            new_formula = (
                "// REPLACE the property below with your actual joystick trigger property\r\n"
                "var isFiring = $prop('JoystickPlugin.1.Button1');\r\n"
                "if (!isFiring) return 0;\r\n"
                "var ax = $prop('IL2KoreaPlugin.IL2Korea.AccX');\r\n"
                "if (ax >= -0.5) return 0;\r\n"
                "var spike = Math.abs(ax) - 0.5;\r\n"
                "return Math.min((spike / 3.0) * 100, 100);"
            )
            
            gun_effect["FrontLeftFormula"]["Expression"] = new_formula
            gun_effect["FrontRightFormula"]["Expression"] = new_formula
            gun_effect["RearLeftFormula"]["Expression"] = new_formula
            gun_effect["RearRightFormula"]["Expression"] = new_formula

write_json_safely(profile_path, data)

print("Hybrid Gun formula injected into JSON!")
