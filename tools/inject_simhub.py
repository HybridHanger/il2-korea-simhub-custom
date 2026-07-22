"""
IL-2: Korea SimHub ShakeIt Bass Shaker Injector
================================================

Injects four-corner tactile effects directly into SimHub's
ShakeITBassShakersSettingsV2.json file.

IMPORTANT: Run this with SimHub CLOSED.

These formulas intentionally make no gravity-baseline assumption. Raw motion
telemetry remains available for a separate platform-specific motion controller.
"""

import json
import uuid
import os
import sys
from simhub_profile import load_json, write_json_safely


def get_base_formula(effect_name):
    """
    Return the JavaScript formula for a given effect name.

    Each formula guards on IsReceiving and maps a source-tick filtered feature
    through a smoothstep curve to 0-100 tactile intensity.
    """

    if "Engine Vibration" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsTelemetryReceiving')) return 0; "
            "var amplitude = $prop('IL2KoreaPlugin.IL2Korea.EngineShakeAmplitude'); "
            "if (amplitude <= 0.00025) return 0; "
            "var u = Math.min(Math.max((amplitude - 0.00025) / 0.00975, 0), 1); "
            "return 18 + u*u*(3-2*u)*82;"
        )

    if "Airframe Buffet" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "if ($prop('IL2KoreaPlugin.IL2Korea.GunFired_Inferred')) return 0; "
            "var value = $prop('IL2KoreaPlugin.IL2Korea.AccVibrationRms'); "
            "var u = Math.min(Math.max((value - 0.15) / 0.85, 0), 1); "
            "return u*u*(3-2*u)*100;"
        )

    if "Vertical" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var value = Math.abs($prop('IL2KoreaPlugin.IL2Korea.DynamicAccZ')); "
            "var u = Math.min(Math.max((value - 0.05) / 1.15, 0), 1); "
            "return u*u*(3-2*u)*100;"
        )

    if "Heavy Airframe Shock" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "if ($prop('IL2KoreaPlugin.IL2Korea.GunFired_Inferred')) return 0; "
            "var jx = $prop('IL2KoreaPlugin.IL2Korea.JerkX'); "
            "var jy = $prop('IL2KoreaPlugin.IL2Korea.JerkY'); "
            "var jz = $prop('IL2KoreaPlugin.IL2Korea.JerkZ'); "
            "var value = Math.sqrt(jx*jx + jy*jy + jz*jz); "
            "var u = Math.min(Math.max((value - 8.0) / 112.0, 0), 1); "
            "return u*u*(3-2*u)*100;"
        )

    # --- AccX (Surge) effects ---

    if "Forward" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var value = $prop('IL2KoreaPlugin.IL2Korea.DynamicAccX'); "
            "var u = Math.min(Math.max((value - 0.05) / 1.45, 0), 1); "
            "return u*u*(3-2*u)*100;"
        )

    if "Deceleration" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var value = -$prop('IL2KoreaPlugin.IL2Korea.DynamicAccX'); "
            "var u = Math.min(Math.max((value - 0.05) / 1.45, 0), 1); "
            "return u*u*(3-2*u)*100;"
        )

    # --- AccY (Sway) effects ---

    if "Left Lateral" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var value = $prop('IL2KoreaPlugin.IL2Korea.DynamicAccY'); "
            "var u = Math.min(Math.max((value - 0.03) / 0.77, 0), 1); "
            "return u*u*(3-2*u)*100;"
        )

    if "Right Lateral" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "var value = -$prop('IL2KoreaPlugin.IL2Korea.DynamicAccY'); "
            "var u = Math.min(Math.max((value - 0.03) / 0.77, 0), 1); "
            "return u*u*(3-2*u)*100;"
        )

    # --- Angular velocity effects ---

    if "Turbulence" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "if ($prop('IL2KoreaPlugin.IL2Korea.GunFired_Inferred')) return 0; "
            "var value = $prop('IL2KoreaPlugin.IL2Korea.AngularVibrationRms'); "
            "var u = Math.min(Math.max((value - 0.0005) / 0.0095, 0), 1); "
            "return u*u*(3-2*u)*100;"
        )

    if "Gun" in effect_name:
        return (
            "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving')) return 0; "
            "return $prop('IL2KoreaPlugin.IL2Korea.GunFired') ? 100 : 0;"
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
    ("Engine Vibration",       "Game-reported engine shake amplitude",            55, 38, 80,  "all"),
    ("Heavy Airframe Shock",   "Impacts and abrupt whole-airframe acceleration", 50, 10, 25,  "all"),
    ("Forward Acceleration",   "Provisional +X onset cue (rear transducers)",      70, 15, 40,  "rear"),
    ("Deceleration / Drag",    "Provisional -X onset cue (front transducers)",     70, 15, 40,  "front"),
    ("Left Lateral Pressure",  "Provisional +Y cue on the left transducers",       65, 15, 35,  "left"),
    ("Right Lateral Pressure", "Provisional -Y cue on the right transducers",      65, 15, 35,  "right"),
    ("Vertical Motion Onset",  "Rapid vertical-load changes",                     75, 20, 50,  "all"),
    ("Airframe Buffet",        "Strong high-frequency acceleration buffet",       75, 80, 200, "all"),
    ("Turbulence",             "High-frequency angular disturbance",              55, 40, 120, "all"),
    ("Gun Recoil",             "Gunfire event recoil",                           40, 100, 250, "front"),
]

def build_effects_containers():
    containers = []
    for name, description, gain, freq_min, freq_max, corners in effects_setup:
        formula = get_base_formula(name)
        if formula:
            containers.append(
                make_custom_effect(name, description, formula, gain, freq_min, freq_max, corners)
            )
    return containers


def inject_effects(data, effects_containers):
    """Update the dedicated profile, or the active profile on first install."""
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
    if target_profile is None:
        raise ValueError("Could not find a SimHub profile to update.")

    existing_ids = {
        effect.get("Name"): effect.get("ContainerId")
        for effect in target_profile.get("EffectsContainers", [])
        if effect.get("Name") and effect.get("ContainerId")
    }
    existing_description_ids = {
        effect.get("Description"): effect.get("ContainerId")
        for effect in target_profile.get("EffectsContainers", [])
        if effect.get("Description") and effect.get("ContainerId")
    }
    description_aliases = {
        "Engine Vibration": (
            "Inferred high-frequency airframe vibration",
            "Persistent engine bed plus telemetry vibration",
            "Throttle-synchronized engine vibration",
            "Game-reported engine shake amplitude",
            "Engine-state-gated throttle vibration",
            "Throttle intensity with learned RPM shutdown gate",
            "Throttle intensity with learned RPM envelope",
        ),
        "Gun Recoil": (
            "Gunfire: trigger-gated recoil telemetry",
            "Gunfire event recoil",
        ),
    }
    name_aliases = {
        "Gun Recoil": ("Gun Recoil (Trigger Sync)",),
    }
    for effect in effects_containers:
        candidate_names = (effect.get("Name"),) + name_aliases.get(effect.get("Name"), ())
        matching_name_id = next(
            (existing_ids[item] for item in candidate_names if item in existing_ids),
            None,
        )
        if matching_name_id:
            effect["ContainerId"] = matching_name_id
            continue
        descriptions = (effect.get("Description"),) + description_aliases.get(effect.get("Name"), ())
        matching_id = next(
            (existing_description_ids[item] for item in descriptions if item in existing_description_ids),
            None,
        )
        if matching_id:
            effect["ContainerId"] = matching_id

    target_profile["EffectsContainers"] = effects_containers
    target_profile["Name"] = "IL-2 Korea Custom"
    target_profile["GameCode"] = None
    profile_id = target_profile.get("ProfileId")
    data["activeProfileId"] = profile_id
    data["LastUsedProfile"] = profile_id
    data.setdefault("LastGameProfiles", {})["il2"] = profile_id
    return profile_id


def main():
    effects_containers = build_effects_containers()
    print(f"Built {len(effects_containers)} effect containers.")

    simhub_install_dir = os.environ.get("SIMHUB_INSTALL_DIR", r"C:\Program Files (x86)\SimHub")
    settings_path = os.environ.get(
        "SIMHUB_SETTINGS_PATH",
        os.path.join(simhub_install_dir, "PluginsData", "Common", "ShakeITBassShakersSettingsV2.json"),
    )
    if not os.path.exists(settings_path):
        sys.exit(f"ERROR: SimHub settings not found at: {settings_path}")

    data = load_json(settings_path)
    try:
        profile_id = inject_effects(data, effects_containers)
    except ValueError as error:
        sys.exit(f"ERROR: {error}")
    print(f"Injected into IL-2 Korea profile: {profile_id}")
    write_json_safely(settings_path, data)

    print("Successfully injected 4-corner effects into SimHub ShakeIt profile.")
    print("  - All formulas have IsReceiving guard")
    print("  - No gravity-baseline assumption in tactile formulas")
    print("  - AlwaysExecute: true on all effects")
    print("  - Raw telemetry remains available for separate motion cueing")


if __name__ == "__main__":
    main()

