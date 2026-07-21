import json
import os
import re
import sys
from simhub_profile import load_json, write_json_safely

il2_map_path = os.environ.get("IL2_KOREA_INPUT_MAP", r"C:\Program Files\IL2Series\game\data\Input\current.map")
simhub_install_dir = os.environ.get("SIMHUB_INSTALL_DIR", r"C:\Program Files (x86)\SimHub")
simhub_profile_path = os.environ.get(
    "SIMHUB_SETTINGS_PATH",
    os.path.join(simhub_install_dir, "PluginsData", "Common", "ShakeITBassShakersSettingsV2.json"),
)
simhub_joy_path = os.path.join(simhub_install_dir, "PluginsData", "Common", "JoystickPluginSettings.json")
joy_bindings = set()
try:
    with open(il2_map_path, 'r', encoding='utf-8', errors='ignore') as f:
        for line in f:
            if "fire" in line and "action" in line:
                match = re.search(r'joy(\d+)_b(\d+)', line)
                if match:
                    joy_bindings.add((int(match.group(1)), int(match.group(2))))
except OSError as error:
    sys.exit(f"ERROR: Could not read IL-2 bindings: {error}")

if not joy_bindings:
    sys.exit("ERROR: No IL-2 fire bindings were found; SimHub was not changed.")

# IL-2 joyN identifiers do not map reliably to SimHub's device ordering. Keep
# the named properties as well as the legacy numeric form so a trigger remains
# detectable when Windows or SimHub reorders controllers.
joy_names = []
try:
    joy_data = load_json(simhub_joy_path)
    joy_names = sorted({
        joystick["Name"]
        for joystick in joy_data.get("JoystickSettings", [])
        if joystick.get("Enabled") and joystick.get("Name")
    })
except (OSError, ValueError, json.JSONDecodeError) as error:
    sys.exit(f"ERROR: Could not read SimHub joystick settings: {error}")

properties_to_check = []
for joystick, button in joy_bindings:
    for name in joy_names:
        properties_to_check.append(f"JoystickPlugin.{name}_B{button:02d}")
        properties_to_check.append(f"InputStatus.JoystickPlugin.{name}_B{button:02d}")
    properties_to_check.append(f"JoystickPlugin.{joystick + 1}.Button{button + 1}")
    properties_to_check.append(f"InputStatus.JoystickPlugin.{joystick + 1}.Button{button + 1}")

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
    
    // A held trigger remains firing.  The transition time is retained only
    // for diagnostics and must not turn a continuous press off after 15 s.
    if (pressed) {{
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
    data = load_json(simhub_profile_path)
        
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
                
    write_json_safely(simhub_profile_path, data)
except Exception as e:
    sys.exit(f"ERROR: Could not update SimHub profile: {e}")
