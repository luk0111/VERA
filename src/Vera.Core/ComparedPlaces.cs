namespace Vera.Core;

/// <summary>One place on the screen a step could mean, in the model's words. They can repeat text from the screen.</summary>
/// <param name="What">Which place, e.g. <c>the search box in the page</c>.</param>
/// <param name="Would">What would happen there, e.g. <c>search Google for the text</c>.</param>
public sealed record PlaceOption(string What, string Would);

/// <summary>The places a model compared before it chose one.</summary>
/// <param name="Places">One to three places.</param>
/// <param name="Choice">Which of them it chose, counting from 0.</param>
/// <param name="Sure">False when it said that another place fits as well.</param>
public sealed record ComparedPlaces(IReadOnlyList<PlaceOption> Places, int Choice, bool Sure)
{
    /// <summary>The first place it didn't choose; null when there was only one.</summary>
    public PlaceOption? Other => Places.Where((_, i) => i != Choice).FirstOrDefault();
}
