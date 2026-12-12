namespace Vera.Llm;

/// <summary>A kind of private thing VERA finds on the screen; the tester can choose to send some kinds to the model as they are.</summary>
public enum PrivateKind
{
    Email,
    Phone,
    CardNumber,
    Iban,
    Code,

    /// <summary>A password written in text, e.g. "your new password is …". Password fields are always covered.</summary>
    Password,

    /// <summary>What is typed in a field named like "Username", or a line text reading found there.</summary>
    LoginValue,

    /// <summary>A word on the tester's hide list.</summary>
    HideWord,
}
