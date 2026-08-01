using System.Diagnostics;

namespace IL2KoreaSetup;

internal sealed class SetupWizard
{
    private readonly SetupOptions _options;

    internal SetupWizard(SetupOptions options) => _options = options;

    internal int Run()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("This setup program supports Windows only.");

        PrintBanner();
        if (!_options.DryRun)
            EnsureApplicationsAreClosed();

        string simHub = ResolveSimHubPath();
        string? startupConfig = _options.SkipGameConfig && _options.SkipProfile
            ? null
            : ResolveGameConfigPath();

        Console.WriteLine("\nSetup summary");
        Console.WriteLine("-------------");
        Console.WriteLine($"SimHub:       {simHub}");
        Console.WriteLine($"IL-2 config:  {startupConfig ?? "Skipped/not found"}");
        Console.WriteLine($"Plugin:       Install");
        Console.WriteLine($"Game config:  {(_options.SkipGameConfig || startupConfig is null ? "Skip" : "Configure")}");
        Console.WriteLine($"Tactile setup: {(_options.SkipProfile ? "Skip" : "Install four-transducer profile")}");
        Console.WriteLine($"Mode:         {(_options.DryRun ? "DRY RUN (no writes)" : "INSTALL")}");

        if (!_options.AssumeYes && !AskYesNo("\nContinue with this setup?", defaultYes: true))
            throw new OperationCanceledException();

        var installer = new SetupInstaller(simHub, startupConfig, _options.DryRun);
        installer.InstallPlugin();
        if (!_options.SkipGameConfig && startupConfig is not null)
            installer.ConfigureGameTelemetry();
        if (!_options.SkipProfile)
            installer.InstallTactileProfile();

        Program.WriteColor(
            _options.DryRun
                ? "\nDry run completed successfully. No files were changed."
                : "\nSetup completed successfully.",
            ConsoleColor.Green);
        Console.WriteLine("\nNext steps:");
        Console.WriteLine("  1. Start SimHub.");
        Console.WriteLine("  2. Start IL-2 Korea.");
        Console.WriteLine("  3. Verify IL2KoreaPlugin.IL2Korea.IsReceiving and IsTelemetryReceiving are true.");
        Console.WriteLine("  4. Begin with low amplifier gain and test one tactile effect at a time.");

        if (!_options.AssumeYes && !_options.DryRun)
        {
            Console.WriteLine("\nPress Enter to close setup.");
            Console.ReadLine();
        }
        return 0;
    }

    private static void PrintBanner()
    {
        Program.WriteColor("IL-2 Korea SimHub Custom Setup", ConsoleColor.Cyan);
        Console.WriteLine("Single-file guided installer for the UDP plugin and four-transducer tactile profile.");
        Console.WriteLine("Backups are created before every existing configuration file is changed.");
    }

    private static void EnsureApplicationsAreClosed()
    {
        string[] running = new[]
        {
            Process.GetProcessesByName("SimHubWPF").Length > 0 ? "SimHub" : "",
            Process.GetProcessesByName("IL2Series").Length > 0 ? "IL-2 Korea" : "",
        }.Where(name => name.Length > 0).ToArray();
        if (running.Length > 0)
            throw new InvalidOperationException("Close " + string.Join(" and ", running) + " before running setup.");
    }

    private string ResolveSimHubPath()
    {
        IEnumerable<string?> candidates = new[]
        {
            _options.SimHubPath,
            Environment.GetEnvironmentVariable("SIMHUB_INSTALL_DIR"),
            @"C:\Program Files (x86)\SimHub",
            @"C:\Program Files\SimHub",
        };
        string? detected = candidates.Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetFullPath(path!))
            .FirstOrDefault(IsSimHubDirectory);
        return ConfirmOrPromptPath("SimHub", detected, IsSimHubDirectory,
            "Select the folder containing SimHub.Plugins.dll.");
    }

    private string? ResolveGameConfigPath()
    {
        IEnumerable<string?> candidates = new[]
        {
            _options.GamePath,
            Environment.GetEnvironmentVariable("IL2_KOREA_PATH"),
            @"C:\Program Files\IL2Series",
        };
        foreach (string root in candidates.Where(path => !string.IsNullOrWhiteSpace(path)).Select(path => Path.GetFullPath(path!)))
        {
            string? config = FindStartupConfig(root);
            if (config is not null)
                return ConfirmOrPromptGame(root, config);
        }

        if (_options.AssumeYes)
        {
            if (_options.SkipGameConfig)
                return null;
            throw new DirectoryNotFoundException("IL-2 Korea was not found. Supply --game PATH.");
        }

        Console.WriteLine("\nIL-2 Korea was not detected automatically.");
        while (true)
        {
            Console.Write("Enter the IL-2 Korea installation folder (or leave blank to skip): ");
            string input = (Console.ReadLine() ?? "").Trim().Trim('"');
            if (input.Length == 0)
                return null;
            string root = Path.GetFullPath(input);
            string? config = FindStartupConfig(root);
            if (config is not null)
                return config;
            Program.WriteColor("startup.cfg was not found under that folder.", ConsoleColor.Yellow);
        }
    }

    private string ConfirmOrPromptGame(string root, string config)
    {
        if (_options.AssumeYes || AskYesNo($"\nDetected IL-2 Korea at {root}. Use it?", true))
            return config;
        while (true)
        {
            Console.Write("Enter the IL-2 Korea installation folder: ");
            string input = (Console.ReadLine() ?? "").Trim().Trim('"');
            string? candidate = input.Length == 0 ? null : FindStartupConfig(Path.GetFullPath(input));
            if (candidate is not null)
                return candidate;
            Program.WriteColor("startup.cfg was not found under that folder.", ConsoleColor.Yellow);
        }
    }

    private string ConfirmOrPromptPath(
        string label,
        string? detected,
        Func<string, bool> validator,
        string guidance)
    {
        if (detected is not null && (_options.AssumeYes || AskYesNo($"\nDetected {label} at {detected}. Use it?", true)))
            return detected;
        if (_options.AssumeYes)
            throw new DirectoryNotFoundException($"{label} was not found. Supply its path on the command line.");

        Console.WriteLine(guidance);
        while (true)
        {
            Console.Write($"Enter the {label} folder: ");
            string input = (Console.ReadLine() ?? "").Trim().Trim('"');
            if (input.Length > 0)
            {
                string path = Path.GetFullPath(input);
                if (validator(path))
                    return path;
            }
            Program.WriteColor($"That is not a valid {label} folder.", ConsoleColor.Yellow);
        }
    }

    private static bool IsSimHubDirectory(string path) =>
        File.Exists(Path.Combine(path, "SimHub.Plugins.dll"));

    private static string? FindStartupConfig(string root)
    {
        foreach (string relative in new[] { Path.Combine("data", "startup.cfg"), Path.Combine("game", "data", "startup.cfg") })
        {
            string candidate = Path.Combine(root, relative);
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }
        return null;
    }

    private static bool AskYesNo(string prompt, bool defaultYes)
    {
        Console.Write(prompt + (defaultYes ? " [Y/n] " : " [y/N] "));
        string answer = (Console.ReadLine() ?? "").Trim();
        if (answer.Length == 0)
            return defaultYes;
        return answer.Equals("y", StringComparison.OrdinalIgnoreCase)
            || answer.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }
}
