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
    
    if (pressed) {{
        isFiring = true;
    }}
}}

if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) {{
    root.gunEnvelope = 0;
    root.gunLastTime = now;
    return 0;
}}

if (typeof root.gunEnvelope === 'undefined') root.gunEnvelope = 0;
if (typeof root.gunLastTime === 'undefined') root.gunLastTime = now;
var elapsedMs = Math.min(Math.max(now - root.gunLastTime, 0), 250);
root.gunLastTime = now;
root.gunEnvelope *= Math.exp(-elapsedMs / 60.0);

// Only accept a new physical recoil edge once per source tick. This avoids
// turning a burst into a continuous tone when SimHub evaluates at ~60 Hz.
var sourceTick = $prop('IL2KoreaPlugin.IL2Korea.Tick');
if (isFiring && sourceTick != root.gunLastTick) {{
    root.gunLastTick = sourceTick;
    var jerkX = $prop('IL2KoreaPlugin.IL2Korea.JerkX');
    if (jerkX != null && jerkX < -50.0) root.gunEnvelope = 1.0;
}}

if (!isFiring) return 0;
return root.gunEnvelope * 100;
"""

try:
    data = load_json(simhub_profile_path)
        
    active_id = data.get("activeProfileId")
    updated = False
    for profile in data.get("Profiles", []):
        if profile.get("ProfileId") != active_id:
            continue

        gun_effect = next(
            (
                effect
                for effect in profile.get("EffectsContainers", [])
                if effect.get("Name", "").startswith("Gun Recoil")
            ),
            None,
        )
        if gun_effect is None:
            break

        # Preserve the injector's front-only routing. Empty rear formulas must
        # remain empty instead of turning gunfire into a whole-rig vibration.
        for corner in ("FrontLeftFormula", "FrontRightFormula", "RearLeftFormula", "RearRightFormula"):
            formula_data = gun_effect.get(corner, {})
            if formula_data.get("Expression"):
                formula_data["Expression"] = formula
        updated = True
        break

    if not updated:
        sys.exit("ERROR: Gun Recoil effect was not found in the active profile; SimHub was not changed.")
                
    write_json_safely(simhub_profile_path, data)
except Exception as e:
    sys.exit(f"ERROR: Could not update SimHub profile: {e}")
