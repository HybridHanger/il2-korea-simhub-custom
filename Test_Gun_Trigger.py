import json
simhub_profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"

formula = (
    "var isFiring = false;\n"
    "var activeButtons = [1, 2, 6];\n"
    "var joyNames = ['1', '2', '3', '4', '5', '6', '7', '8', '_VKBsim_Gunfighter_MCG_Ultimate_Twist_'];\n"
    "for (var i = 0; i < joyNames.length; i++) {\n"
    "    for (var b = 0; b < activeButtons.length; b++) {\n"
    "        var pressed = $prop('JoystickPlugin.' + joyNames[i] + '.Button' + activeButtons[b]);\n"
    "        if (pressed) isFiring = true;\n"
    "    }\n"
    "}\n"
    "return isFiring ? 100 : 0;"
)

with open(simhub_profile_path, 'r', encoding='utf-8') as f:
    data = json.load(f)

active_id = data.get("activeProfileId")
for profile in data.get("Profiles", []):
    if profile.get("ProfileId") == active_id:
        effects = profile.get("EffectsContainers", [])
        if len(effects) >= 10:
            gun_effect = effects[9]
            gun_effect["FrontLeftFormula"]["Expression"] = formula
            gun_effect["FrontRightFormula"]["Expression"] = formula
            gun_effect["RearLeftFormula"]["Expression"] = formula
            gun_effect["RearRightFormula"]["Expression"] = formula

with open(simhub_profile_path, 'w', encoding='utf-8') as f:
    json.dump(data, f, indent=2)
