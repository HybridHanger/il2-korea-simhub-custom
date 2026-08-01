import pathlib
import sys
import unittest


TOOLS = pathlib.Path(__file__).resolve().parents[1] / "tools"
sys.path.insert(0, str(TOOLS))

import Sync_IL2_Throttle as throttle_sync  # noqa: E402


class ThrottleSyncTests(unittest.TestCase):
    def test_il2_axis_suffix_maps_to_directinput_axis(self):
        text = 'action("rpc_all_engines_throttles_p","State","joy7_axis_S");\n'
        self.assertEqual((7, "RY", False), throttle_sync.find_throttle_binding(text))

    def test_device_model_resolves_to_enabled_simhub_property(self):
        known = {"knownDevices": {"guid": {
            "lastAttachedId": 7, "model": "LEFT VPC MongoosT-50CM3"
        }}}
        settings = {"JoystickSettings": [
            {"Enabled": True, "Name": "LEFT_VPC_MongoosT-50CM3"}
        ]}
        self.assertEqual(
            ("JoystickPlugin.LEFT_VPC_MongoosT-50CM3_RY", False),
            throttle_sync.resolve_property((7, "RY", False), known, settings),
        )

    def test_formula_uses_throttle_for_intensity_and_engine_state_as_gate(self):
        formula = throttle_sync.build_formula("JoystickPlugin.Throttle_RY")
        self.assertIn("JoystickPlugin.Throttle_RY", formula)
        self.assertIn("raw / 65535.0", formula)
        self.assertIn("EngineShakeAmplitude", formula)
        self.assertIn("EngineRpmMax", formula)
        self.assertIn("root.il2RpmObserved", formula)
        self.assertIn("root.il2RpmPeak", formula)
        self.assertIn("rpm > 0.000001", formula)
        self.assertNotIn("rpm > 50", formula)
        self.assertIn("Math.sqrt", formula)
        self.assertNotIn("AccVibrationRms", formula)
        inverted = throttle_sync.build_formula("JoystickPlugin.Throttle_RY", inverted=True)
        self.assertIn("1.0 - raw / 65535.0", inverted)

    def test_apply_formula_preserves_all_corner_routing(self):
        data = {"activeProfileId": "profile-1", "Profiles": [{
            "ProfileId": "profile-1", "Name": "IL-2 Korea Custom",
            "EffectsContainers": [{
                "Name": "Engine Vibration",
                "FrontLeftFormula": {"Expression": "old"},
                "FrontRightFormula": {"Expression": "old"},
                "RearLeftFormula": {"Expression": "old"},
                "RearRightFormula": {"Expression": "old"},
            }],
        }]}
        throttle_sync.apply_formula(data, "new formula")
        effect = data["Profiles"][0]["EffectsContainers"][0]
        self.assertEqual("Throttle intensity with learned RPM envelope", effect["Description"])
        for corner in ("FrontLeft", "FrontRight", "RearLeft", "RearRight"):
            self.assertEqual("new formula", effect[f"{corner}Formula"]["Expression"])


if __name__ == "__main__":
    unittest.main()
