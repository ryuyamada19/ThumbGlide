namespace ThumbGlide.Tests;

internal sealed class TestFailureException : Exception
{
    public TestFailureException(string message)
        : base(message)
    {
    }
}

internal static class Test
{
    public static void Add(string name, Action body) => Program.Register(name, body);
}

internal static class Assert
{
    public static void Equal<T>(T expected, T actual, string? context = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new TestFailureException(
                $"{context ?? "value"}: expected {Format(expected)}, got {Format(actual)}");
        }
    }

    public static void Near(double expected, double actual, double tolerance = 1e-9, string? context = null)
    {
        if (double.IsNaN(actual) || Math.Abs(expected - actual) > tolerance)
        {
            throw new TestFailureException(
                $"{context ?? "value"}: expected {expected} +/- {tolerance}, got {actual}");
        }
    }

    public static void True(bool condition, string? message = null)
    {
        if (!condition)
        {
            throw new TestFailureException(message ?? "expected condition to be true");
        }
    }

    public static void False(bool condition, string? message = null)
    {
        if (condition)
        {
            throw new TestFailureException(message ?? "expected condition to be false");
        }
    }

    public static void Throws<TException>(Action action, string? messageContains = null)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            if (messageContains is not null &&
                !exception.Message.Contains(messageContains, StringComparison.OrdinalIgnoreCase))
            {
                throw new TestFailureException(
                    $"exception message '{exception.Message}' did not contain '{messageContains}'");
            }

            return;
        }
        catch (Exception exception)
        {
            throw new TestFailureException(
                $"expected {typeof(TException).Name}, got {exception.GetType().Name}: {exception.Message}");
        }

        throw new TestFailureException($"expected {typeof(TException).Name}, but no exception was thrown");
    }

    private static string Format<T>(T value) => value?.ToString() ?? "null";
}
