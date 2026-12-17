using Vera.Core;

namespace Vera.Llm;

/// <summary>The kinds of things VERA covers on a picture before it goes to a model that doesn't run on this computer (#31). The tester ticks them per app.</summary>
[Flags]
public enum CoverKinds
{
    None = 0,

    /// <summary>Password and login fields, and personal data by <see cref="PersonalData"/>'s rules: emails, phone numbers, codes, card numbers, IDs.</summary>
    PrivateText = 1,

    Faces = 2,

    /// <summary>ID cards and other documents shown on the screen.</summary>
    Documents = 4,

    /// <summary>QR codes and barcodes.</summary>
    Codes = 8,

    /// <summary>Every line of text with a digit in it.</summary>
    Numbers = 16,

    /// <summary>What is typed in every field.</summary>
    Typed = 32,

    /// <summary>Every area that looks like a photo.</summary>
    Photos = 64,

    Default = PrivateText | Faces | Documents | Codes,
}

/// <summary>What to cover for the app being tested now. The console app sets it when an app is picked; everything that sends or saves a picture reads it.</summary>
public sealed class PrivacyChoice
{
    public CoverKinds Kinds { get; set; } = CoverKinds.Default;
}

/// <summary>What covering a picture needs.</summary>
/// <param name="HideWords">The tester's own words to hide, as for <see cref="PersonalData.Hide"/>.</param>
/// <param name="Reader">Reads the picture's text on this computer.</param>
/// <param name="Pictures">Finds faces, documents and codes on this computer; null on a system that can't.</param>
public sealed record CoverTools(IReadOnlyCollection<string> HideWords, ITextReader? Reader = null, IPictureFinder? Pictures = null);
