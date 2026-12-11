using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace Vera.Llm;

/// <summary>JSON settings for text sent to the model.</summary>
public static class ModelJson
{
    /// <summary>Keeps letters like ă and ș as they are, but still escapes &lt; &gt; &amp; and quotes, so app text can't close a data block.</summary>
    public static JavaScriptEncoder Encoder { get; } = JavaScriptEncoder.Create(UnicodeRanges.All);
}
