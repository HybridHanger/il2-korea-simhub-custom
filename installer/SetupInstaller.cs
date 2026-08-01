using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace IL2KoreaSetup;

internal sealed partial class SetupInstaller
{
    private const string PluginResource = "IL2KoreaSetup.Assets.IL2KoreaUdpPlugin.dll";
    private const string ProfileResource = "IL2KoreaSetup.Assets.IL2Korea_Full.siprofile";
    private const string ConfigResource = "IL2KoreaSetup.Assets.startup.cfg.snippet";
    private const string ProfileName = "IL-2 Korea Custom";

    private static readonly JsonSerializerOptions JsonWriteOptions = new() { WriteIndented = true };
    private static readonly JsonDocumentOptions JsonReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly IReadOnlyDictionary<string, string> AxisMap = new Dictionary<string, string>
    {
        ["X"] = "X", ["Y"] = "Y", ["Z"] = "Z", ["W"] = "RX",
        ["S"] = "RY", ["T"] = "RZ", ["P"] = "Slider0", ["Q"] = "Slider1",
    };

    private readonly string _simHubDirectory;
    private readonly string? _startupConfig;
    private readonly bool _dryRun;
    private readonly List<string> _backups = new();

    internal SetupInstaller(string simHubDirectory, string? startupConfig, bool dryRun)
    {
        _simHubDirectory = simHubDirectory;
        _startupConfig = startupConfig;
        _dryRun = dryRun;
    }

    internal void InstallPlugin()
    {
        string destination = Path.Combine(_simHubDirectory, "IL2KoreaUdpPlugin.dll");
        Step("Install SimHub UDP plugin", destination);
        if (_dryRun)
        {
            using Stream resource = OpenResource(PluginResource);
            Console.WriteLine($"    Embedded payload: {resource.Length:N0} bytes");
            return;
        }

        BackupIfPresent(destination);
        string temporary = TemporarySibling(destination);
        try
        {
            using Stream source = OpenResource(PluginResource);
            using (FileStream target = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                source.CopyTo(target);
                target.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    internal void ConfigureGameTelemetry()
    {
        if (_startupConfig is null)
            throw new DirectoryNotFoundException("IL-2 startup.cfg was not found.");

        Step("Configure IL-2 motion and telemetry output", _startupConfig);
        string existing = File.ReadAllText(_startupConfig);
        bool hasMotion = SectionRegex("motiondevice").IsMatch(existing);
        bool hasTelemetry = SectionRegex("telemetrydevice").IsMatch(existing);
        if (hasMotion && hasTelemetry)
        {
            Console.WriteLine("    Both telemetry sections already exist; no change needed.");
            return;
        }

        string snippet = ReadTextResource(ConfigResource);
        var additions = new List<string>();
        if (!hasMotion)
            additions.Add(ExtractSection(snippet, "motiondevice"));
        if (!hasTelemetry)
            additions.Add(ExtractSection(snippet, "telemetrydevice"));
        Console.WriteLine("    Add: " + string.Join(" and ", new[]
        {
            !hasMotion ? "motiondevice" : "",
            !hasTelemetry ? "telemetrydevice" : "",
        }.Where(value => value.Length > 0)));

        if (_dryRun)
            return;
        BackupIfPresent(_startupConfig);
        string separator = existing.EndsWith('\n') ? "" : Environment.NewLine;
        WriteTextAtomically(_startupConfig,
            existing + separator + Environment.NewLine + string.Join(Environment.NewLine + Environment.NewLine, additions) + Environment.NewLine);
    }

    internal void InstallTactileProfile()
    {
        string settingsPath = Path.Combine(
            _simHubDirectory, "PluginsData", "Common", "ShakeITBassShakersSettingsV2.json");
        if (!File.Exists(settingsPath))
            throw new FileNotFoundException(
                "SimHub's ShakeIt settings were not found. Start SimHub once, close it, and rerun setup.", settingsPath);

        Step("Install four-transducer tactile profile", settingsPath);
        JsonObject settings = ParseObject(File.ReadAllText(settingsPath), settingsPath);
        JsonObject standalone = ParseObject(ReadTextResource(ProfileResource), ProfileResource);
        JsonArray effects = standalone["EffectsContainers"]?.AsArray()
            ?? throw new InvalidDataException("Embedded tactile profile has no EffectsContainers array.");

        JsonObject targetProfile = FindTargetProfile(settings);
        PreserveContainerIds(targetProfile, effects);
        targetProfile["EffectsContainers"] = effects.DeepClone();
        targetProfile["Name"] = ProfileName;
        targetProfile["GameCode"] = null;

        string profileId = targetProfile["ProfileId"]?.GetValue<string>()
            ?? throw new InvalidDataException("The selected SimHub profile has no ProfileId.");
        settings["activeProfileId"] = profileId;
        settings["LastUsedProfile"] = profileId;
        JsonObject lastGames = settings["LastGameProfiles"] as JsonObject ?? new JsonObject();
        settings["LastGameProfiles"] = lastGames;
        lastGames["il2"] = profileId;

        TryApplyThrottleBinding(targetProfile);
        Console.WriteLine($"    Profile: {ProfileName} ({effects.Count} effects)");
        if (_dryRun)
            return;

        BackupIfPresent(settingsPath);
        WriteTextAtomically(settingsPath, settings.ToJsonString(JsonWriteOptions) + Environment.NewLine);
        if (_backups.Count > 0)
            Console.WriteLine("    Backups created: " + _backups.Count);
    }

    private void TryApplyThrottleBinding(JsonObject targetProfile)
    {
        if (_startupConfig is null)
        {
            Warn("IL-2 path is unavailable; Engine Vibration will use the embedded engine-shake fallback.");
            return;
        }

        string inputDirectory = Path.Combine(Path.GetDirectoryName(_startupConfig)!, "Input");
        string mapPath = Path.Combine(inputDirectory, "current.map");
        string knownPath = Path.Combine(inputDirectory, "known.devices.json");
        string joystickPath = Path.Combine(_simHubDirectory, "PluginsData", "Common", "JoystickPluginSettings.json");
        try
        {
            ThrottleBinding? binding = FindThrottleBinding(File.ReadAllText(mapPath));
            if (binding is null)
            {
                Warn("No all-engine throttle axis was found; using the engine-shake fallback.");
                return;
            }
            JsonObject known = ParseObject(File.ReadAllText(knownPath), knownPath);
            JsonObject joysticks = ParseObject(File.ReadAllText(joystickPath), joystickPath);
            (string property, bool inverted) = ResolveThrottleProperty(binding, known, joysticks);
            string formula = BuildThrottleFormula(property, inverted);
            JsonObject engine = targetProfile["EffectsContainers"]?.AsArray()
                .Select(node => node as JsonObject)
                .FirstOrDefault(effect => effect?["Name"]?.GetValue<string>() == "Engine Vibration")
                ?? throw new InvalidDataException("Engine Vibration effect was not found.");
            engine["Description"] = "Throttle intensity with learned RPM envelope";
            foreach (string corner in new[] { "FrontLeft", "FrontRight", "RearLeft", "RearRight" })
            {
                JsonObject? formulaNode = engine[$"{corner}Formula"] as JsonObject;
                string expression = formulaNode?["Expression"]?.GetValue<string>() ?? "";
                if (formulaNode is not null && expression.Length > 0)
                    formulaNode["Expression"] = formula;
            }
            Console.WriteLine($"    Throttle: {property} ({(inverted ? "inverted" : "normal")})");
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException)
        {
            Warn("Throttle binding was not applied: " + error.Message);
        }
    }

    internal static ThrottleBinding? FindThrottleBinding(string mapText)
    {
        ThrottleBinding[] matches = ThrottleRegex().Matches(mapText)
            .Select(match =>
            {
                int joystick = int.Parse(match.Groups[2].Value);
                string suffix = match.Groups[3].Value.ToUpperInvariant();
                if (!AxisMap.TryGetValue(suffix, out string? axis))
                    throw new InvalidDataException("Unsupported IL-2 throttle axis suffix: " + suffix);
                return new ThrottleBinding(joystick, axis, match.Groups[1].Value.Equals("n", StringComparison.OrdinalIgnoreCase));
            })
            .Distinct()
            .ToArray();
        return matches.Length switch
        {
            0 => null,
            1 => matches[0],
            _ => throw new InvalidDataException("Multiple all-engine throttle axes were found."),
        };
    }

    internal static (string Property, bool Inverted) ResolveThrottleProperty(
        ThrottleBinding binding,
        JsonObject knownDevices,
        JsonObject joystickSettings)
    {
        JsonObject devices = knownDevices["knownDevices"]?.AsObject()
            ?? throw new InvalidDataException("known.devices.json has no knownDevices object.");
        JsonObject? device = devices.Select(pair => pair.Value as JsonObject)
            .FirstOrDefault(item => item?["lastAttachedId"]?.GetValue<int>() == binding.Joystick);
        string model = device?["model"]?.GetValue<string>()
            ?? throw new InvalidDataException($"IL-2 joy{binding.Joystick} was not found in known.devices.json.");

        JsonArray settings = joystickSettings["JoystickSettings"]?.AsArray()
            ?? throw new InvalidDataException("JoystickPluginSettings.json has no JoystickSettings array.");
        string[] candidates = settings.Select(node => node as JsonObject)
            .Where(item => item?["Enabled"]?.GetValue<bool>() == true)
            .Select(item => item?["Name"]?.GetValue<string>())
            .Where(name => name is not null && NormalizeName(name) == NormalizeName(model))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (candidates.Length != 1)
            throw new InvalidDataException(
                $"Could not uniquely match IL-2 joy{binding.Joystick} ({model}) to an enabled SimHub controller.");
        return ($"JoystickPlugin.{candidates[0]}_{binding.Axis}", binding.Inverted);
    }

    internal static string BuildThrottleFormula(string propertyName, bool inverted)
    {
        string escaped = propertyName.Replace("\\", "\\\\").Replace("'", "\\'");
        string normalizer = inverted ? "1.0 - raw / 65535.0" : "raw / 65535.0";
        return "if (!$prop('IL2KoreaPlugin.IL2Korea.IsReceiving') || "
            + "!$prop('IL2KoreaPlugin.IL2Korea.IsTelemetryReceiving')) { "
            + "root.il2RpmObserved = false; root.il2RpmPeak = 0; return 0; } "
            + "var rpm = $prop('IL2KoreaPlugin.IL2Korea.EngineRpmMax'); "
            + "if (root.il2RpmObserved && !(root.il2RpmPeak > 0)) root.il2RpmObserved = false; "
            + "if (rpm != null && rpm > 0.000001) { root.il2RpmObserved = true; "
            + "root.il2RpmPeak = Math.max(root.il2RpmPeak || 0, rpm); } "
            + "var shake = $prop('IL2KoreaPlugin.IL2Korea.EngineShakeAmplitude'); "
            + "var engineFactor = root.il2RpmObserved "
            + "? Math.sqrt(Math.min(Math.max(rpm / root.il2RpmPeak, 0), 1)) "
            + ": (shake > 0.00025 ? 1 : 0); "
            + "if (engineFactor <= 0) return 0; "
            + $"var raw = $prop('{escaped}'); "
            + "if (raw == null) return 18; "
            + $"var throttle = Math.min(Math.max({normalizer}, 0), 1); "
            + "var shaped = throttle*throttle*(3-2*throttle); "
            + "return (18 + shaped*42) * engineFactor;";
    }

    private static JsonObject FindTargetProfile(JsonObject settings)
    {
        JsonArray profiles = settings["Profiles"]?.AsArray()
            ?? throw new InvalidDataException("SimHub settings have no Profiles array.");
        JsonObject? named = profiles.Select(node => node as JsonObject)
            .FirstOrDefault(profile => profile?["Name"]?.GetValue<string>() == ProfileName);
        if (named is not null)
            return named;
        string? activeId = settings["activeProfileId"]?.GetValue<string>();
        return profiles.Select(node => node as JsonObject)
            .FirstOrDefault(profile => profile?["ProfileId"]?.GetValue<string>() == activeId)
            ?? throw new InvalidDataException("The active SimHub profile could not be found.");
    }

    internal static void PreserveContainerIds(JsonObject targetProfile, JsonArray newEffects)
    {
        JsonArray existing = targetProfile["EffectsContainers"] as JsonArray ?? new JsonArray();
        var byName = existing.Select(node => node as JsonObject)
            .Where(effect => effect?["Name"] is not null && effect?["ContainerId"] is not null)
            .GroupBy(effect => effect!["Name"]!.GetValue<string>())
            .ToDictionary(group => group.Key, group => group.First()!["ContainerId"]!.GetValue<string>());
        var byDescription = existing.Select(node => node as JsonObject)
            .Where(effect => effect?["Description"] is not null && effect?["ContainerId"] is not null)
            .GroupBy(effect => effect!["Description"]!.GetValue<string>())
            .ToDictionary(group => group.Key, group => group.First()!["ContainerId"]!.GetValue<string>());

        var nameAliases = new Dictionary<string, string[]>
        {
            ["Gun Recoil"] = new[] { "Gun Recoil (Trigger Sync)" },
        };
        var descriptionAliases = new Dictionary<string, string[]>
        {
            ["Engine Vibration"] = new[]
            {
                "Inferred high-frequency airframe vibration", "Persistent engine bed plus telemetry vibration",
                "Throttle-synchronized engine vibration", "Game-reported engine shake amplitude",
                "Engine-state-gated throttle vibration", "Throttle intensity with learned RPM shutdown gate",
                "Throttle intensity with learned RPM envelope",
            },
            ["Gun Recoil"] = new[] { "Gunfire: trigger-gated recoil telemetry", "Gunfire event recoil" },
        };

        foreach (JsonObject effect in newEffects.Select(node => node!.AsObject()))
        {
            string name = effect["Name"]!.GetValue<string>();
            IEnumerable<string> candidateNames = new[] { name }
                .Concat(nameAliases.GetValueOrDefault(name) ?? Array.Empty<string>());
            string? id = candidateNames.Where(byName.ContainsKey).Select(candidate => byName[candidate]).FirstOrDefault();
            if (id is null)
            {
                string description = effect["Description"]?.GetValue<string>() ?? "";
                IEnumerable<string> candidates = new[] { description }
                    .Concat(descriptionAliases.GetValueOrDefault(name) ?? Array.Empty<string>());
                id = candidates.Where(byDescription.ContainsKey)
                    .Select(candidate => byDescription[candidate]).FirstOrDefault();
            }
            if (id is not null)
                effect["ContainerId"] = id;
        }
    }

    private void BackupIfPresent(string path)
    {
        if (!File.Exists(path))
            return;
        string backup = path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".bak";
        File.Copy(path, backup, overwrite: false);
        _backups.Add(backup);
        Console.WriteLine("    Backup: " + backup);
    }

    private static void WriteTextAtomically(string path, string content)
    {
        string temporary = TemporarySibling(path);
        try
        {
            File.WriteAllText(temporary, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            using (FileStream stream = new(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                stream.Flush(flushToDisk: true);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static string TemporarySibling(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, ".il2korea-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));

    private static JsonObject ParseObject(string text, string source) =>
        JsonNode.Parse(text, nodeOptions: null, documentOptions: JsonReadOptions) as JsonObject
        ?? throw new InvalidDataException(source + " does not contain a JSON object.");

    private static string NormalizeName(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static string ExtractSection(string snippet, string name)
    {
        Match match = FullSectionRegex(name).Match(snippet);
        if (!match.Success)
            throw new InvalidDataException($"Embedded startup configuration has no {name} section.");
        return match.Value.Trim();
    }

    private static Stream OpenResource(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
        ?? throw new InvalidDataException("Embedded setup resource is missing: " + name);

    private static string ReadTextResource(string name)
    {
        using Stream stream = OpenResource(name);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static void Step(string name, string target)
    {
        Program.WriteColor("\n[Setup] " + name, ConsoleColor.Cyan);
        Console.WriteLine("    " + target);
    }

    private static void Warn(string message) => Program.WriteColor("    Warning: " + message, ConsoleColor.Yellow);

    [GeneratedRegex("action\\(\"rpc_all_engines_throttles_([pn])\",\"(?:State|Event)\",\"joy(\\d+)_axis_([A-Za-z])\"\\)", RegexOptions.IgnoreCase)]
    private static partial Regex ThrottleRegex();

    private static Regex SectionRegex(string name) =>
        new($@"(?im)^\s*\[KEY\s*=\s*{Regex.Escape(name)}\]", RegexOptions.CultureInvariant);

    private static Regex FullSectionRegex(string name) =>
        new($@"(?ims)^\s*\[KEY\s*=\s*{Regex.Escape(name)}\].*?^\s*\[END\]\s*$", RegexOptions.CultureInvariant);
}

internal sealed record ThrottleBinding(int Joystick, string Axis, bool Inverted);
