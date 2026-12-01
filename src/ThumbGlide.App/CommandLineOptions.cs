using System.Globalization;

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
    bool Pause,
    int PauseSeconds,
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
        var pause = false;
        var pauseSeconds = 30;
        var help = false;
        var version = false;

        for (var i = 0; i < args.Count; ++i)
        {
            var argument = args[i];
            if (argument.Equals("--pause", StringComparison.OrdinalIgnoreCase))
            {
                pause = true;
                if (i + 1 < args.Count && !args[i + 1].StartsWith('-'))
                {
                    if (!int.TryParse(
                            args[i + 1],
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out pauseSeconds))
                    {
                        throw new CommandLineException($"invalid pause duration '{args[i + 1]}'");
                    }

                    ++i;
                }

                continue;
            }

            if (argument.StartsWith("--pause=", StringComparison.OrdinalIgnoreCase))
            {
                pause = true;
                if (!int.TryParse(
                        argument["--pause=".Length..],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out pauseSeconds))
                {
                    throw new CommandLineException("--pause needs a whole number of seconds");
                }

                continue;
            }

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

        if (pauseSeconds is < 0 or > 86_400)
        {
            throw new CommandLineException("--pause must be between 0 (resume) and 86400 seconds");
        }

        var modes = (console ? 1 : 0) + (check ? 1 : 0) + (diagnose ? 1 : 0) +
            (status ? 1 : 0) + (quit ? 1 : 0) + (pause ? 1 : 0);
        if (modes > 1)
        {
            throw new CommandLineException(
                "--console, --check, --diagnose, --status, --pause and --quit are mutually exclusive");
        }

        return new CommandLineOptions(
            console,
            check,
            diagnose,
            status,
            quit,
            pause,
            pauseSeconds,
            help,
            version);
    }
}
