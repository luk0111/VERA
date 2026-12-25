namespace Vera.Application;

internal static class StepLines
{
    /// <summary>The steps to run; null when there are none or VERA doesn't know one of them.</summary>
    public static IReadOnlyList<StepCommand>? Commands(IReadOnlyList<string> lines)
    {
        try
        {
            var commands = lines.Select(StepParser.Parse).OfType<StepCommand>().ToList();
            return commands.Count > 0 && commands.Count == lines.Count ? commands : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
