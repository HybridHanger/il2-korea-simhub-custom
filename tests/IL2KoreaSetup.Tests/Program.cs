using System.Text.Json.Nodes;
using IL2KoreaSetup;

internal static class Program
{
    private static int _checks;

    private static void Main()
    {
        FindsDocumentedThrottleBinding();
        ResolvesNamedSimHubController();
        BuildsEngineStateAwareFormula();
        PreservesLegacyEffectIdentifiers();
        InstallsIntoDisposableDirectories();
        Console.WriteLine($"Setup tests passed ({_checks} checks). ");
    }

    private static void FindsDocumentedThrottleBinding()
    {
        const string map = "action(\"rpc_all_engines_throttles_p\",\"State\",\"joy7_axis_S\");";
        ThrottleBinding? binding = SetupInstaller.FindThrottleBinding(map);
        Equal(7, binding?.Joystick, "joystick number");
        Equal("RY", binding?.Axis, "IL-2 axis mapping");
        Equal(false, binding?.Inverted, "axis direction");
    }

    private static void ResolvesNamedSimHubController()
    {
        JsonObject known = JsonNode.Parse("""
            {"knownDevices":{"guid":{"lastAttachedId":7,"model":"LEFT VPC MongoosT-50CM3"}}}
            """)!.AsObject();
        JsonObject settings = JsonNode.Parse("""
            {"JoystickSettings":[{"Enabled":true,"Name":"LEFT_VPC_MongoosT-50CM3"}]}
            """)!.AsObject();
        (string property, bool inverted) = SetupInstaller.ResolveThrottleProperty(
            new ThrottleBinding(7, "RY", false), known, settings);
        Equal("JoystickPlugin.LEFT_VPC_MongoosT-50CM3_RY", property, "SimHub property");
        Equal(false, inverted, "resolved direction");
    }

    private static void BuildsEngineStateAwareFormula()
    {
        string formula = SetupInstaller.BuildThrottleFormula("JoystickPlugin.Throttle_RY", false);
        Contains("EngineRpmMax", formula, "RPM gate");
        Contains("rpm > 0.000001", formula, "unit-independent RPM threshold");
        Contains("EngineShakeAmplitude", formula, "RPM-unavailable fallback");
        Contains("JoystickPlugin.Throttle_RY", formula, "throttle intensity");
        Contains("return 0", formula, "safe zero output");
    }

    private static void PreservesLegacyEffectIdentifiers()
    {
        var profile = new JsonObject
        {
            ["EffectsContainers"] = new JsonArray
            {
                new JsonObject
                {
                    ["Name"] = "Gun Recoil (Trigger Sync)",
                    ["Description"] = "Gunfire: trigger-gated recoil telemetry",
                    ["ContainerId"] = "legacy-gun",
                },
                new JsonObject
                {
                    ["Name"] = "Engine Vibration",
                    ["ContainerId"] = "legacy-engine",
                },
            },
        };
        var effects = new JsonArray
        {
            new JsonObject { ["Name"] = "Engine Vibration", ["Description"] = "Game-reported engine shake amplitude", ["ContainerId"] = "new-engine" },
            new JsonObject { ["Name"] = "Gun Recoil", ["Description"] = "Gunfire event recoil", ["ContainerId"] = "new-gun" },
        };
        SetupInstaller.PreserveContainerIds(profile, effects);
        Equal("legacy-engine", effects[0]!["ContainerId"]!.GetValue<string>(), "engine effect ID");
        Equal("legacy-gun", effects[1]!["ContainerId"]!.GetValue<string>(), "gun effect ID");
    }

    private static void InstallsIntoDisposableDirectories()
    {
        string root = Path.Combine(Path.GetTempPath(), "il2-korea-setup-tests", Guid.NewGuid().ToString("N"));
        string simHub = Path.Combine(root, "SimHub");
        string common = Path.Combine(simHub, "PluginsData", "Common");
        string gameData = Path.Combine(root, "IL2Series", "game", "data");
        string input = Path.Combine(gameData, "Input");
        Directory.CreateDirectory(common);
        Directory.CreateDirectory(input);
        string startup = Path.Combine(gameData, "startup.cfg");
        try
        {
            File.WriteAllText(startup, "[KEY = system]\n\tdebug_info = 0\n[END]\n");
            File.WriteAllText(Path.Combine(input, "current.map"),
                "action(\"rpc_all_engines_throttles_p\",\"State\",\"joy7_axis_S\");\n");
            File.WriteAllText(Path.Combine(input, "known.devices.json"),
                "{\"knownDevices\":{\"guid\":{\"lastAttachedId\":7,\"model\":\"LEFT VPC MongoosT-50CM3\"}}}");
            File.WriteAllText(Path.Combine(common, "JoystickPluginSettings.json"),
                "{\"JoystickSettings\":[{\"Enabled\":true,\"Name\":\"LEFT_VPC_MongoosT-50CM3\"}]}");
            string settingsPath = Path.Combine(common, "ShakeITBassShakersSettingsV2.json");
            File.WriteAllText(settingsPath, """
                {
                  "activeProfileId":"profile-1",
                  "Profiles":[{
                    "ProfileId":"profile-1",
                    "Name":"Existing",
                    "EffectsContainers":[{
                      "Name":"Gun Recoil (Trigger Sync)",
                      "ContainerId":"legacy-gun"
                    }]
                  }]
                }
                """);

            var installer = new SetupInstaller(simHub, startup, dryRun: false);
            installer.InstallPlugin();
            installer.ConfigureGameTelemetry();
            installer.InstallTactileProfile();

            True(File.Exists(Path.Combine(simHub, "IL2KoreaUdpPlugin.dll")), "plugin installed");
            byte[] pluginHeader = File.ReadAllBytes(Path.Combine(simHub, "IL2KoreaUdpPlugin.dll"))[..2];
            Equal((byte)'M', pluginHeader[0], "plugin PE header M");
            Equal((byte)'Z', pluginHeader[1], "plugin PE header Z");
            string configured = File.ReadAllText(startup);
            Contains("[KEY = motiondevice]", configured, "motion configuration");
            Contains("[KEY = telemetrydevice]", configured, "telemetry configuration");

            JsonObject settings = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
            JsonObject profile = settings["Profiles"]![0]!.AsObject();
            Equal("IL-2 Korea Custom", profile["Name"]!.GetValue<string>(), "installed profile name");
            Equal(10, profile["EffectsContainers"]!.AsArray().Count, "installed effect count");
            JsonObject engine = profile["EffectsContainers"]!.AsArray()
                .Select(node => node!.AsObject()).First(effect => effect["Name"]!.GetValue<string>() == "Engine Vibration");
            Contains("JoystickPlugin.LEFT_VPC_MongoosT-50CM3_RY",
                engine["FrontLeftFormula"]!["Expression"]!.GetValue<string>(), "installed throttle formula");
            JsonObject gun = profile["EffectsContainers"]!.AsArray()
                .Select(node => node!.AsObject()).First(effect => effect["Name"]!.GetValue<string>() == "Gun Recoil");
            Equal("legacy-gun", gun["ContainerId"]!.GetValue<string>(), "migrated gun ID");
            Contains("IL2KoreaPlugin.IL2Korea.GunFired",
                gun["FrontLeftFormula"]!["Expression"]!.GetValue<string>(), "installed gun formula");
            True(Directory.GetFiles(gameData, "startup.cfg.*.bak").Length == 1, "startup backup");
            True(Directory.GetFiles(common, "ShakeITBassShakersSettingsV2.json.*.bak").Length == 1, "profile backup");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        _checks++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
    }

    private static void Contains(string expected, string actual, string name)
    {
        _checks++;
        if (!actual.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException($"{name}: formula does not contain {expected}");
    }

    private static void True(bool value, string name)
    {
        _checks++;
        if (!value)
            throw new InvalidOperationException(name + ": expected true");
    }
}
