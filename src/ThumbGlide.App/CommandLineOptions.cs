namespace ThumbGlide.App;

internal sealed class CommandLineException : Exception
{
    public CommandLineException(string message)
        : base(message)
    {
    }
}

internal sealed record CommandLineOptions(
    bool Console,
    bool Check,
    bool Diagnose,
    bool Status,
    bool Quit,
    bool Help,
    bool Version)
{
    public static CommandLineOptions Parse(IReadOnlyList<string> args)
    {
        var console = false;
        var check = false;
        var diagnose = false;
        var status = false;
        var quit = false;
        var help = false;
        var version = false;

        foreach (var argument in args)
        {
            switch (argument.ToLowerInvariant())
            {
                case "--tray":
                    // The default; accepted so the Run registry entry is explicit.
                    break;

                case "--console":
                    console = true;
                    break;

                case "--check":
                    check = true;
                    break;

                case "--diagnose":
                    diagnose = true;
                    break;

                case "--status":
                    status = true;
                    break;

                case "--quit":
                case "-q":
                    quit = true;
                    break;

                case "--help":
                case "-h":
                case "/?":
                    help = true;
                    break;

                case "--version":
                case "-v":
                    version = true;
                    break;

                default:
                    throw new CommandLineException($"unknown argument '{argument}'");
            }
        }

        var modes = (console ? 1 : 0) + (check ? 1 : 0) + (diagnose ? 1 : 0) + (status ? 1 : 0) + (quit ? 1 : 0);
        if (modes > 1)
        {
            throw new CommandLineException("--console, --check, --diagnose, --status and --quit are mutually exclusive");
        }

        return new CommandLineOptions(console, check, diagnose, status, quit, help, version);
    }
}

