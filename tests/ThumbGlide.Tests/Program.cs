using ThumbGlide.Core;

namespace ThumbGlide.Tests;

internal static partial class Program
{
    private static readonly List<(string Name, Action Body)> Tests = [];

    internal static void Register(string name, Action body) => Tests.Add((name, body));

    private static int Main()
    {
        VelocityTests.Register();
        TransformerTests.Register();
        ConfigTests.Register();
        HorizontalPolicyTests.Register();
        ConfigReloadTests.Register();
        HookWatchdogTests.Register();

        var failed = 0;
        foreach (var (name, body) in Tests)
        {
            try
            {
                body();
                Console.WriteLine($"PASS  {name}");
            }
            catch (Exception exception)
            {
                ++failed;
                Console.WriteLine($"FAIL  {name}");
                Console.WriteLine($"      {exception.GetType().Name}: {exception.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{Tests.Count - failed}/{Tests.Count} passed");
        return failed == 0 ? 0 : 1;
    }
}
