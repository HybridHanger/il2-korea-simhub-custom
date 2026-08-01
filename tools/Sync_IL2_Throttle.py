"""Bind Engine Vibration intensity to throttle and gate it with engine shake."""

import argparse
import json
import os
import pathlib
import re
import sys

from simhub_profile import load_json, write_json_safely


# IL-2 axis suffixes map to the eight DirectInput axes in this order.
IL2_TO_SIMHUB_AXIS = {
    "X": "X", "Y": "Y", "Z": "Z", "W": "RX",
    "S": "RY", "T": "RZ", "P": "Slider0", "Q": "Slider1",
}


def find_throttle_binding(map_text):
    matches = {
        (int(joy), axis.upper(), direction.lower())
        for direction, joy, axis in re.findall(
            r'action\("rpc_all_engines_throttles_([pn])","(?:State|Event)","joy(\d+)_axis_([A-Za-z])"\)',
            map_text,
        )
    }
    if not matches:
        return None
    if len(matches) != 1:
        raise ValueError(f"Multiple all-engine throttle axes found: {sorted(matches)}")
    joy, il2_axis, direction = matches.pop()
    if il2_axis not in IL2_TO_SIMHUB_AXIS:
        raise ValueError(f"Unsupported IL-2 throttle axis suffix: {il2_axis}")
    return joy, IL2_TO_SIMHUB_AXIS[il2_axis], direction == "n"


def normalized_name(value):
    return "".join(character.lower() for character in value if character.isalnum())


def resolve_property(binding, known_devices, joystick_settings):
    joy, simhub_axis, inverted = binding
    device = next(
        (
            item for item in known_devices.get("knownDevices", {}).values()
            if item.get("lastAttachedId") == joy
        ),
        None,
    )
    if not device or not device.get("model"):
        raise ValueError(f"IL-2 joy{joy} was not found in known.devices.json")

    model_key = normalized_name(device["model"])
    candidates = {
        item.get("Name")
        for item in joystick_settings.get("JoystickSettings", [])
        if item.get("Enabled") and item.get("Name")
        and normalized_name(item["Name"]) == model_key
    }
    if len(candidates) != 1:
        raise ValueError(
            f"Could not uniquely match IL-2 joy{joy} ({device['model']}) to an enabled SimHub controller"
        )
    return f"JoystickPlugin.{candidates.pop()}_{simhub_axis}", inverted


def build_formula(property_name, inverted=False):
    escaped = property_name.replace("\\", "\\\\").replace("'", "\\'")
    normalizer = "1.0 - raw / 65535.0" if inverted else "raw / 65535.0"
    return (
        "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving') || "
        "!$prop('IL2KoreaPlugin.IL2Korea.IsTelemetryReceiving')) { "
        "root.il2RpmObserved = false; root.il2RpmPeak = 0; return 0; } "
        "var rpm = $prop('IL2KoreaPlugin.IL2Korea.EngineRpmMax'); "
        "if (root.il2RpmObserved && !(root.il2RpmPeak > 0)) root.il2RpmObserved = false; "
        "if (rpm != null && rpm > 0.000001) { root.il2RpmObserved = true; "
        "root.il2RpmPeak = Math.max(root.il2RpmPeak || 0, rpm); } "
        "var shake = $prop('IL2KoreaPlugin.IL2Korea.EngineShakeAmplitude'); "
        "var engineFactor = root.il2RpmObserved "
        "? Math.sqrt(Math.min(Math.max(rpm / root.il2RpmPeak, 0), 1)) "
        ": (shake > 0.00025 ? 1 : 0); "
        "if (engineFactor <= 0) return 0; "
        f"var raw = $prop('{escaped}'); "
        "if (raw == null) return 18; "
        f"var throttle = Math.min(Math.max({normalizer}, 0), 1); "
        "var shaped = throttle*throttle*(3-2*throttle); "
        "return (18 + shaped*42) * engineFactor;"
    )


def apply_formula(data, formula):
    profile = next(
        (item for item in data.get("Profiles", []) if item.get("Name") == "IL-2 Korea Custom"),
        None,
    )
    if profile is None:
        active_id = data.get("activeProfileId")
        profile = next(
            (item for item in data.get("Profiles", []) if item.get("ProfileId") == active_id),
            None,
        )
    if profile is None:
        raise ValueError("Could not find the IL-2 Korea or active SimHub profile")

    engine_descriptions = {
        "Inferred high-frequency airframe vibration",
        "Persistent engine bed plus telemetry vibration",
        "Throttle-synchronized engine vibration",
        "Game-reported engine shake amplitude",
        "Engine-state-gated throttle vibration",
        "Throttle intensity with learned RPM shutdown gate",
        "Throttle intensity with learned RPM envelope",
    }
    effect = next(
        (
            item for item in profile.get("EffectsContainers", [])
            if item.get("Name") in ("Engine Vibration", "Airframe Vibration")
            or item.get("Description") in engine_descriptions
        ),
        None,
    )
    if effect is None:
        raise ValueError("Engine Vibration effect was not found")
    effect["Name"] = "Engine Vibration"
    effect["Description"] = "Throttle intensity with learned RPM envelope"
    for corner in ("FrontLeft", "FrontRight", "RearLeft", "RearRight"):
        formula_data = effect.get(f"{corner}Formula", {})
        if formula_data.get("Expression"):
            formula_data["Expression"] = formula


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--invert", action="store_true", help="invert the detected throttle axis")
    args = parser.parse_args()

    simhub_dir = pathlib.Path(os.environ.get("SIMHUB_INSTALL_DIR", r"C:\Program Files (x86)\SimHub"))
    input_map = pathlib.Path(os.environ.get(
        "IL2_KOREA_INPUT_MAP", r"C:\Program Files\IL2Series\game\data\Input\current.map"
    ))
    known_path = pathlib.Path(os.environ.get(
        "IL2_KOREA_KNOWN_DEVICES", str(input_map.with_name("known.devices.json"))
    ))
    profile_path = pathlib.Path(os.environ.get(
        "SIMHUB_SETTINGS_PATH",
        str(simhub_dir / "PluginsData" / "Common" / "ShakeITBassShakersSettingsV2.json"),
    ))
    joystick_path = simhub_dir / "PluginsData" / "Common" / "JoystickPluginSettings.json"

    try:
        binding = find_throttle_binding(input_map.read_text(encoding="utf-8", errors="ignore"))
        if binding is None:
            print("WARNING: No all-engine throttle axis found; keeping the engine-shake fallback.")
            return
        property_name, binding_inverted = resolve_property(
            binding, load_json(str(known_path)), load_json(str(joystick_path))
        )
        inverted = binding_inverted ^ args.invert
        data = load_json(str(profile_path))
        apply_formula(data, build_formula(property_name, inverted))
        write_json_safely(str(profile_path), data)
        direction = "inverted" if inverted else "normal"
        print(f"Engine Vibration bound to {property_name} ({direction}) with engine-state gating.")
    except (OSError, ValueError, json.JSONDecodeError) as error:
        sys.exit(f"ERROR: Could not synchronize throttle: {error}")


if __name__ == "__main__":
    main()
