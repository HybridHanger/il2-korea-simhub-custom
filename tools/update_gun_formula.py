import json

profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"

with open(profile_path, 'r', encoding='utf-8') as f:
    data = json.load(f)

active_id = data.get("activeProfileId")
for profile in data.get("Profiles", []):
    if profile.get("ProfileId") == active_id:
        effects = profile.get("EffectsContainers", [])
        if len(effects) >= 10:
            gun_effect = effects[9] # 10th effect is Gun Fire
            
            new_formula = (
                "// REPLACE the property below with your actual joystick trigger property\r\n"
                "var isFiring = ('JoystickPlugin.1.Button1');\r\n\r\n"
                "if (isFiring) return 100;\r\n"
                "return 0;"
            )
            
            gun_effect["FrontLeftFormula"]["Expression"] = new_formula
            gun_effect["FrontRightFormula"]["Expression"] = new_formula
            gun_effect["RearLeftFormula"]["Expression"] = new_formula
            gun_effect["RearRightFormula"]["Expression"] = new_formula

with open(profile_path, 'w', encoding='utf-8') as f:
    json.dump(data, f, indent=2)

print("Gun formula updated!")
