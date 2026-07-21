"""
IL-2: Korea SimHub ShakeIt Bass Shaker Injector
================================================

Injects haptic effect configurations directly into SimHub's
ShakeITBassShakersSettingsV2.json file. Overwrites the active profile's
effects with correctly configured IL-2 Korea formulas.

IMPORTANT: Run this with SimHub CLOSED.

All AccZ formulas assume IL-2 Korea includes gravity in the heave axis
(AccZ ≈ 9.81 m/s² in level 1G flight). Dynamic forces are isolated by
subtracting 9.81 from the raw value.
"""

import json
import uuid
import os
import sys
from simhub_profile import load_json, write_json_safely


def get_base_formula(effect_name):
    """
    Return the JavaScript formula for a given effect name.

    All formulas:
    - Guard on IsReceiving to prevent phantom output with AlwaysExecute
    - Subtract 9.81 from AccZ to isolate dynamic vertical force
    - Output 0-100 (percentage intensity)
    """

    # --- AccZ (Heave) effects: subtract 9.81 gravity baseline ---

    if "Engine" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var raw = $prop('IL2KoreaPlugin.IL2Korea.AccZ'); "
            "var dynamic = Math.abs(raw - 9.81); "
            "var deadzone = 0.5; "
            "var scale = 10.0; "
            "if (dynamic < deadzone) return 0; "
            "return Math.min(((dynamic - deadzone) / scale) * 100, 100);"
        )

    if "Stall" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) { root.il2KoreaBuffet = undefined; return 0; } "
            "var az = $prop('IL2KoreaPlugin.IL2Korea.AccZ'); "
            "if (typeof root.il2KoreaBuffet === 'undefined') { root.il2KoreaBuffet = { previous: az, envelope: 0 }; return 0; } "
            "var state = root.il2KoreaBuffet; "
            "var delta = Math.abs(az - state.previous); state.previous = az; "
            "var threshold = 0.4; "
            "var scale = 1.6; "
            "var impulse = Math.min(Math.max((delta - threshold) / scale, 0), 1); "
            "state.envelope = Math.max(impulse, state.envelope * 0.70); "
            "return state.envelope * 100;"
        )

    if "Vertical" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var az = $prop('IL2KoreaPlugin.IL2Korea.AccZ'); "
            "var gLoad = az / 9.81; "
            "var deviation = Math.abs(gLoad - 1.0); "
            "if (deviation < 0.3) return 0; "
            "return Math.min(((deviation - 0.3) / 4.0) * 100, 100);"
        )

    # --- Structural Stress: uses G-units from all axes ---

    if "Structural" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var ax = $prop('IL2KoreaPlugin.IL2Korea.AccX'); "
            "var ay = $prop('IL2KoreaPlugin.IL2Korea.AccY'); "
            "var az = $prop('IL2KoreaPlugin.IL2Korea.AccZ'); "
            "var totalG = Math.sqrt(ax*ax + ay*ay + az*az) / 9.81; "
            "var threshold = 2.5; "
            "if (totalG < threshold) return 0; "
            "return Math.min(((totalG - threshold) / 4.0) * 100, 100);"
        )

    # --- AccX (Surge) effects ---

    if "Forward" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var surge = $prop('IL2KoreaPlugin.IL2Korea.AccX'); "
            "if (surge <= 0) return 0; "
            "return Math.min((surge / 5.0) * 100, 100);"
        )

    if "Deceleration" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var surge = $prop('IL2KoreaPlugin.IL2Korea.AccX'); "
            "if (surge >= 0) return 0; "
            "return Math.min((Math.abs(surge) / 5.0) * 100, 100);"
        )

    # --- AccY (Sway) effects ---

    if "Left Lateral" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var sway = $prop('IL2KoreaPlugin.IL2Korea.AccY'); "
            "if (sway >= -0.3) return 0; "
            "return Math.min(((Math.abs(sway) - 0.3) / 8.0) * 100, 100);"
        )

    if "Right Lateral" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var sway = $prop('IL2KoreaPlugin.IL2Korea.AccY'); "
            "if (sway <= 0.3) return 0; "
            "return Math.min(((sway - 0.3) / 8.0) * 100, 100);"
        )

    # --- Angular velocity effects ---

    if "Turbulence" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var sx = $prop('IL2KoreaPlugin.IL2Korea.SpinX'); "
            "var sy = $prop('IL2KoreaPlugin.IL2Korea.SpinY'); "
            "var sz = $prop('IL2KoreaPlugin.IL2Korea.SpinZ'); "
            "var totalSpin = Math.sqrt(sx*sx + sy*sy + sz*sz); "
            "var threshold = 0.1; "
            "if (totalSpin < threshold) return 0; "
            "return Math.min(((totalSpin - threshold) / 2.0) * 100, 100);"
        )

    if "Gun" in effect_name:
        return (
            "return $prop('IL2KoreaPlugin.IL2Korea.GunFired_Inferred') ? 100 : 0;"
        )

    return ""


def make_custom_effect(name, description, formula, gain, freq_min, freq_max, corners):
    """
    Build a SimHub CustomEffectContainer dict with 4-corner routing.

    Args:
        corners: "all", "front", "rear", "left", or "right"
    """
    # Route the formula to the correct transducer corners
    fl = formula if corners in ["all", "front", "left"] else ""
    fr = formula if corners in ["all", "front", "right"] else ""
    rl = formula if corners in ["all", "rear", "left"] else ""
    rr = formula if corners in ["all", "rear", "right"] else ""

    def make_formula_obj(expr):
        if expr:
            return {"JSExt": 0, "Interpreter": 1, "Expression": expr}
        return {"Expression": ""}

    return {
        "Name": name,
        # SimHub persists Description for custom effect containers and shows it
        # in the editor; Name/EffectName alone are discarded on save.
        "Description": description,
        "ContainerType": "CustomEffectContainer",
        "IsEnabled": True,
        "Gain": float(gain),
        "FrontLeftFormula": make_formula_obj(fl),
        "FrontRightFormula": make_formula_obj(fr),
        "RearLeftFormula": make_formula_obj(rl),
        "RearRightFormula": make_formula_obj(rr),
        "ForceFrequencies": False,
        "FrontLeftFrequencyFormula": {"Expression": ""},
        "FrontRightFrequencyFormula": {"Expression": ""},
        "RearLeftFrequencyFormula": {"Expression": ""},
        "RearRightFrequencyFormula": {"Expression": ""},
        "AlwaysExecute": True,
        "ContainerId": str(uuid.uuid4()),
        "AggregationMode": "Corners",
        "Filter": {
            "GammaValue": 1.0,
            "InputGain": 100.0,
            "MinimumForce": 0,
            "Threshold": 0,
            "FilterType": "GammaFilter"
        },
        "Output": {
            "UseHighFrequency": False,
            "HighFrequency": freq_max,
            "WhiteNoise": 10,
            "UseWhiteNoise": False,
            "FrequencyBasedOnPreFilter": False,
            "UsePrehemptiveMode": False,
            "Frequency": freq_min,
            "OutputType": "ToneOutput"
        }
    }


# =========================================================================
# Effect definitions: (name, gain, freq_min, freq_max, corners)
# =========================================================================
effects_setup = [
    ("Engine Vibration",       "Engine vibration / vertical suspension",       75, 30, 80,  "all"),
    ("Structural Stress",      "High G-force structural stress",                50, 10, 25,  "all"),
    ("Forward Acceleration",   "Forward acceleration (rear transducers)",       80, 15, 40,  "rear"),
    ("Deceleration / Drag",    "Aerodynamic drag and deceleration (front)",     70, 15, 40,  "front"),
    ("Left Lateral G",         "Lateral G-force / slip to the left",             65, 15, 35,  "left"),
    ("Right Lateral G",        "Lateral G-force / slip to the right",            65, 15, 35,  "right"),
    ("Vertical G-Load",        "Vertical G-load",                                85, 20, 50,  "all"),
    ("Stall Buffet",           "High-pass stall buffet / hard-landing vibration", 90, 80, 200, "all"),
    ("Turbulence",             "Turbulence and angular-motion vibration",        60, 40, 120, "all"),
    ("Gun Recoil (Trigger Sync)", "Gunfire: trigger-gated recoil telemetry",       40, 100, 250, "front"),
]

# =========================================================================
# Build effect containers
# =========================================================================
effects_containers = []
for name, description, gain, freq_min, freq_max, corners in effects_setup:
    formula = get_base_formula(name)
    if formula:
        effects_containers.append(
            make_custom_effect(name, description, formula, gain, freq_min, freq_max, corners)
        )

print(f"Built {len(effects_containers)} effect containers.")

# =========================================================================
# Inject into SimHub settings
# =========================================================================
simhub_install_dir = os.environ.get("SIMHUB_INSTALL_DIR", r"C:\Program Files (x86)\SimHub")
settings_path = os.environ.get(
    "SIMHUB_SETTINGS_PATH",
    os.path.join(simhub_install_dir, "PluginsData", "Common", "ShakeITBassShakersSettingsV2.json"),
)

if not os.path.exists(settings_path):
    print(f"ERROR: SimHub settings not found at: {settings_path}")
    sys.exit(1)

data = load_json(settings_path)

# Prefer the dedicated profile on later installs instead of overwriting
# whichever general SimHub profile happens to be active.
target_profile = next(
    (profile for profile in data.get("Profiles", []) if profile.get("Name") == "IL-2 Korea Custom"),
    None,
)
if target_profile is None:
    active_id = data.get("activeProfileId")
    target_profile = next(
        (profile for profile in data.get("Profiles", []) if profile.get("ProfileId") == active_id),
        None,
    )
injected = False

if target_profile is not None:
    profile = target_profile
    # Build a mapping of existing effect names to their ContainerIds
    existing_ids = {}
    for existing_effect in profile.get("EffectsContainers", []):
        name = existing_effect.get("Name")
        container_id = existing_effect.get("ContainerId")
        if name and container_id:
            existing_ids[name] = container_id

    # Update the generated effects with existing IDs if they match by name
    for effect in effects_containers:
        name = effect.get("Name")
        if name in existing_ids:
            effect["ContainerId"] = existing_ids[name]

    profile["EffectsContainers"] = effects_containers
    profile["Name"] = "IL-2 Korea Custom"
    # Clear GameCode so it works regardless of detected game
    # (our plugin runs independently of SimHub's game detection)
    profile["GameCode"] = None
    injected = True
    profile_id = profile.get("ProfileId")
    data["activeProfileId"] = profile_id
    data["LastUsedProfile"] = profile_id
    data.setdefault("LastGameProfiles", {})["il2"] = profile_id
    print(f"Injected into IL-2 Korea profile: {profile_id}")

if not injected:
    print("ERROR: Could not find a SimHub profile to update.")
    sys.exit(1)

write_json_safely(settings_path, data)

print("Successfully injected 4-corner effects into SimHub ShakeIt profile.")
print("  - All formulas have IsReceiving guard")
print("  - AccZ formulas subtract 9.81 gravity baseline")
print("  - AlwaysExecute: true on all effects")
print("  - Structural Stress threshold: 2.5G")

