import copy
import pathlib
import sys
import unittest


TOOLS = pathlib.Path(__file__).resolve().parents[1] / "tools"
sys.path.insert(0, str(TOOLS))

import inject_simhub  # noqa: E402
import generate_siprofile  # noqa: E402


class TactileProfileTests(unittest.TestCase):
    def setUp(self):
        self.effects = inject_simhub.build_effects_containers()
        self.by_name = {effect["Name"]: effect for effect in self.effects}

    def test_all_effects_use_validated_namespace_without_gravity_assumption(self):
        self.assertEqual(10, len(self.effects))
        for effect in self.effects:
            expressions = [
                effect[f"{corner}Formula"].get("Expression", "")
                for corner in ("FrontLeft", "FrontRight", "RearLeft", "RearRight")
            ]
            for expression in filter(None, expressions):
                self.assertIn("IL2KoreaPlugin.IL2Korea.IsReceiving", expression)
                self.assertNotIn("9.81", expression)
                self.assertNotIn("'IL2Korea.", expression)

    def test_four_corner_routing(self):
        expected = {
            "Engine Vibration": "FL FR RL RR",
            "Heavy Airframe Shock": "FL FR RL RR",
            "Forward Acceleration": "RL RR",
            "Deceleration / Drag": "FL FR",
            "Left Lateral Pressure": "FL RL",
            "Right Lateral Pressure": "FR RR",
            "Vertical Motion Onset": "FL FR RL RR",
            "Airframe Buffet": "FL FR RL RR",
            "Turbulence": "FL FR RL RR",
            "Gun Recoil": "FL FR",
        }
        for name, routed in expected.items():
            actual = []
            for short, corner in (
                ("FL", "FrontLeft"),
                ("FR", "FrontRight"),
                ("RL", "RearLeft"),
                ("RR", "RearRight"),
            ):
                if self.by_name[name][f"{corner}Formula"].get("Expression"):
                    actual.append(short)
            self.assertEqual(routed, " ".join(actual), name)

    def test_engine_vibration_uses_authoritative_engine_state_only(self):
        expression = self.by_name["Engine Vibration"]["FrontLeftFormula"]["Expression"]
        self.assertIn("IsTelemetryReceiving", expression)
        self.assertIn("EngineShakeAmplitude", expression)
        self.assertNotIn("EngineRpm", expression)
        self.assertIn("amplitude <= 0.00025", expression)
        self.assertIn("return 18 +", expression)
        self.assertNotIn("AccVibrationRms", expression)
        self.assertNotIn("DynamicAcc", expression)
        self.assertNotIn("JoystickPlugin", expression)
        self.assertEqual(38, self.by_name["Engine Vibration"]["Output"]["Frequency"])

    def test_gun_recoil_uses_plugin_gunfire_signal(self):
        expression = self.by_name["Gun Recoil"]["FrontLeftFormula"]["Expression"]
        self.assertIn("IL2KoreaPlugin.IL2Korea.GunFired", expression)
        self.assertNotIn("JoystickPlugin", expression)
        self.assertNotIn("JerkX", expression)

    def test_reinstall_preserves_matching_container_ids(self):
        data = {
            "activeProfileId": "profile-1",
            "Profiles": [
                {
                    "ProfileId": "profile-1",
                    "Name": "IL-2 Korea Custom",
                    "EffectsContainers": [
                        {"Name": "Engine Vibration", "ContainerId": "stable-id"}
                    ],
                }
            ],
        }
        effects = copy.deepcopy(self.effects)
        profile_id = inject_simhub.inject_effects(data, effects)
        self.assertEqual("profile-1", profile_id)
        self.assertEqual("stable-id", effects[0]["ContainerId"])
        self.assertEqual("profile-1", data["LastGameProfiles"]["il2"])

    def test_reinstall_migrates_trigger_sync_gun_name(self):
        data = {
            "activeProfileId": "profile-1",
            "Profiles": [{
                "ProfileId": "profile-1",
                "Name": "IL-2 Korea Custom",
                "EffectsContainers": [{
                    "Name": "Gun Recoil (Trigger Sync)",
                    "ContainerId": "legacy-gun-id",
                }],
            }],
        }
        effects = copy.deepcopy(self.effects)
        inject_simhub.inject_effects(data, effects)
        gun = next(effect for effect in effects if effect["Name"] == "Gun Recoil")
        self.assertEqual("legacy-gun-id", gun["ContainerId"])

    def test_reinstall_migrates_simhub_profile_that_discarded_effect_names(self):
        data = {
            "activeProfileId": "profile-1",
            "Profiles": [
                {
                    "ProfileId": "profile-1",
                    "Name": "IL-2 Korea Custom",
                    "EffectsContainers": [
                        {
                            "Name": None,
                            "Description": "Persistent engine bed plus telemetry vibration",
                            "ContainerId": "legacy-engine-id",
                        }
                    ],
                }
            ],
        }
        effects = copy.deepcopy(self.effects)
        inject_simhub.inject_effects(data, effects)
        self.assertEqual("legacy-engine-id", effects[0]["ContainerId"])

    def test_standalone_profile_ids_are_deterministic(self):
        first = generate_siprofile.build_standalone_profile()
        second = generate_siprofile.build_standalone_profile()
        self.assertEqual(first["ProfileId"], second["ProfileId"])
        self.assertEqual(
            [effect["ContainerId"] for effect in first["EffectsContainers"]],
            [effect["ContainerId"] for effect in second["EffectsContainers"]],
        )


if __name__ == "__main__":
    unittest.main()
