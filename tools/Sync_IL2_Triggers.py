import os
import re
import json

il2_map_path = r"C:\Program Files\IL2Series\game\data\Input\current.map"
simhub_profile_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\ShakeITBassShakersSettingsV2.json"
simhub_joy_path = r"C:\Program Files (x86)\SimHub\PluginsData\Common\JoystickPluginSettings.json"

joy_buttons = set()
try:
    with open(il2_map_path, 'r', encoding='utf-8', errors='ignore') as f:
        for line in f:
            if "fire" in line and "action" in line:
                match = re.search(r'joy\d+_b(\d+)', line)
                if match:
                    joy_buttons.add(int(match.group(1)))
except Exception:
    pass

joy_names = []
if os.path.exists(simhub_joy_path):
    with open(simhub_joy_path, 'r', encoding='utf-8') as f:
        try:
            joy_data = json.load(f)
            for j in joy_data.get("JoystickSettings", []):
                if j.get("Enabled") and j.get("Name"):
                    joy_names.append(j["Name"])
        except Exception:
            pass

properties_to_check = []
for b in joy_buttons:
    for name in joy_names:
        properties_to_check.append(f"JoystickPlugin.{name}_B{b:02d}")
        properties_to_check.append(f"InputStatus.JoystickPlugin.{name}_B{b:02d}")
        properties_to_check.append(f"{name}_B{b:02d}")
        properties_to_check.append(f"InputStatus.{name}_B{b:02d}")
        
    legacy_b = b + 1
    for i in range(1, 10):
        properties_to_check.append(f"JoystickPlugin.{i}.Button{legacy_b}")
        properties_to_check.append(f"InputStatus.JoystickPlugin.{i}.Button{legacy_b}")

props_js = "[\n" + ",\n".join([f"    '{p}'" for p in properties_to_check]) + "\n]"

formula = f"""var isFiring = false;
var props = {props_js};
if (typeof root.btnStates === 'undefined') root.btnStates = {{}};
var now = Date.now();

for (var i = 0; i < props.length; i++) {{
    var propName = props[i];
    var pressed = $prop(propName);
    if (pressed == null) continue;
    
    if (typeof root.btnStates[propName] === 'undefined') {{
        root.btnStates[propName] = {{ state: pressed, time: now }};
    }}
    
    if (pressed != root.btnStates[propName].state) {{
        root.btnStates[propName].state = pressed;
        root.btnStates[propName].time = now;
    }}
    
    if (pressed && (now - root.btnStates[propName].time < 15000)) {{
        isFiring = true;
    }}
}}

if (!isFiring) return 0;

var ax = $prop('IL2KoreaPlugin.IL2Korea.AccX');
if (ax == null) return 100;

if (typeof root.prevAx === 'undefined') root.prevAx = ax;
var delta = Math.abs(ax - root.prevAx);
root.prevAx = ax;

if (typeof root.vibrationEnv === 'undefined') root.vibrationEnv = 0;

// When the gun fires, AccX spikes wildly with deltas > 2.0 every few frames.
// When out of ammo, delta drops to 0.0001.
// We use a decaying envelope so the effect doesn't stutter on the 0 delta frames between shots.
if (delta > 1.0) {{
    root.vibrationEnv = 1.0;
}} else {{
    root.vibrationEnv = Math.max(0, root.vibrationEnv - 0.05); // Decays over 300ms
}}

if (root.vibrationEnv > 0) return 100;
return 0;
"""

try:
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
except Exception as e:
    pass
