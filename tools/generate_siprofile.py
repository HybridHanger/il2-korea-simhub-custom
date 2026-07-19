import json
import uuid

def make_custom_effect(name, formula, gain, freq_min, freq_max):
    return {
        "Name": name,
        "ContainerType": "CustomEffectContainer",
        "IsEnabled": True,
        "Gain": float(gain),
        "FrontLeftFormula": {
            "JSExt": 0,
            "Interpreter": 1,
            "Expression": formula
        },
        "FrontRightFormula": { "Expression": "" },
        "RearLeftFormula": { "Expression": "" },
        "RearRightFormula": { "Expression": "" },
        "ForceFrequencies": False,
        "FrontLeftFrequencyFormula": { "Expression": "" },
        "FrontRightFrequencyFormula": { "Expression": "" },
        "RearLeftFrequencyFormula": { "Expression": "" },
        "RearRightFrequencyFormula": { "Expression": "" },
        "AlwaysExecute": False,
        "ContainerId": str(uuid.uuid4()),
        "AggregationMode": "Mono",
        "Filter": {
            "GammaValue": 1.0,
            "InputGain": 100.0,
            "MinimumForce": 0,
            "Threshold": 0,
            "FilterType": "GammaFilter"
        },
        "Output": {
            "UseHighFrequency": False, # Setting false as default for tones
            "HighFrequency": freq_max,
            "WhiteNoise": 10,
            "UseWhiteNoise": False,
            "FrequencyBasedOnPreFilter": False,
            "UsePrehemptiveMode": False,
            "Frequency": freq_min,
            "OutputType": "ToneOutput"
        }
    }

# Read formulas from the previously created JSON we made (the one that didn't import)
with open('simhub-config/shakeit_profile.siprofile', 'r') as f:
    old_profile = json.load(f)

effects_containers = []
for group in old_profile.get("effectGroups", []):
    for effect in group.get("effects", []):
        name = effect["effectName"]
        formula = effect["formula"]
        gain = effect["gain"]
        freq_min = effect["frequencyHz"]["min"]
        freq_max = effect["frequencyHz"]["max"]
        
        container = make_custom_effect(name, formula, gain, freq_min, freq_max)
        effects_containers.append(container)

# Create the exact schema SimHub expects for a .siprofile
siprofile = {
    "CarChoices": [],
    "IncludeOutputSettingsInProfile": False,
    "UnmuteEffectsAfterSimhubRestart": True,
    "EffectsContainers": effects_containers,
    "AutoCalibrationRatio2": 50,
    "OutputMode": 1,
    "GlobalGain": 50.0,
    "UseProfileGain": False,
    "LastLoaded": "2024-01-01T00:00:00",
    "Name": "IL-2 Korea Full Custom",
    "ProfileId": str(uuid.uuid4()),
    "GameCode": None,
    "CarChoice": None
}

with open('simhub-config/IL2Korea_Full.siprofile', 'w') as f:
    json.dump(siprofile, f, indent=2)

print("Generated IL2Korea_Full.siprofile successfully.")
