using System.Diagnostics;

namespace IL2KoreaSetup;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.Title = "IL-2 Korea SimHub Setup";
        if (args.Contains("--help", StringComparer.OrdinalIgnoreCase)
            || args.Contains("-h", StringComparer.OrdinalIgnoreCase))
        {
            SetupOptions.PrintHelp();
            return 0;
        }

        try
        {
            SetupOptions options = SetupOptions.Parse(args);
            return new SetupWizard(options).Run();
        }
        catch (OperationCanceledException)
        {
            WriteColor("\nSetup cancelled. No further changes were made.", ConsoleColor.Yellow);
            PauseIfInteractive(args);
            return 2;
        }
        catch (Exception error)
        {
            WriteColor("\nSetup failed: " + error.Message, ConsoleColor.Red);
            Console.Error.WriteLine("No backup files were removed. You can rerun setup after correcting the problem.");
            if (args.Contains("--verbose", StringComparer.OrdinalIgnoreCase))
                Console.Error.WriteLine(error);
            PauseIfInteractive(args);
            return 1;
        }
    }

    internal static void WriteColor(string text, ConsoleColor color)
    {
        ConsoleColor previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.WriteLine(text);
        Console.ForegroundColor = previous;
    }

    private static void PauseIfInteractive(string[] args)
    {
        if (args.Contains("--yes", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase))
            return;
        Console.WriteLine("\nPress Enter to close.");
        Console.ReadLine();
    }
}

internal sealed record SetupOptions(
    string? SimHubPath,
    string? GamePath,
    bool SkipGameConfig,
    bool SkipProfile,
    bool AssumeYes,
    bool DryRun,
    bool Verbose)
{
    internal static SetupOptions Parse(string[] args)
    {
        string? simHub = null;
        string? game = null;
        bool skipGame = false;
        bool skipProfile = false;
        bool yes = false;
        bool dryRun = false;
        bool verbose = false;

        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            switch (argument.ToLowerInvariant())
            {
                case "--simhub": simHub = RequireValue(args, ref index, argument); break;
                case "--game": game = RequireValue(args, ref index, argument); break;
                case "--skip-game-config": skipGame = true; break;
                case "--skip-profile": skipProfile = true; break;
                case "--yes": yes = true; break;
                case "--dry-run": dryRun = true; break;
                case "--verbose": verbose = true; break;
                default: throw new ArgumentException($"Unknown option: {argument}");
            }
        }
        return new SetupOptions(simHub, game, skipGame, skipProfile, yes, dryRun, verbose);
    }

    private static string RequireValue(string[] args, ref int index, string option)
    {
        if (++index >= args.Length)
            throw new ArgumentException($"{option} requires a path.");
        return args[index];
    }

    internal static void PrintHelp()
    {
        Console.WriteLine("HH-SimHub-IL2Korea-Setup.exe [options]");
        Console.WriteLine("  --simhub PATH          SimHub installation directory");
        Console.WriteLine("  --game PATH            IL-2 Korea installation directory");
        Console.WriteLine("  --skip-game-config     Do not edit startup.cfg");
        Console.WriteLine("  --skip-profile         Do not install the tactile profile");
        Console.WriteLine("  --yes                  Accept detected paths and confirmation");
        Console.WriteLine("  --dry-run              Validate and report without writing files");
        Console.WriteLine("  --verbose              Show full errors");
        Console.WriteLine("  --help                 Show this help");
    }
}
