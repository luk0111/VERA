using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using Vera.Core;

namespace Vera.Llm.Tests;

/// <summary>All names, addresses and numbers here are made up.</summary>
public sealed class PersonalDataTests
{
    private static readonly string[] NoWords = [];

    [Theory]
    [InlineData("Inbox (79) - jane.doe@example.com - Gmail", "Inbox (79) - [email] - Gmail")]
    [InlineData("Call +40 712 345 678 today", "Call [phone] today")]
    [InlineData("Call 0712 345 678 today", "Call [phone] today")]
    [InlineData("Card 4111 1111 1111 1111 expires", "Card [card number] expires")]
    [InlineData("Your code is 482913", "Your code is [code]")]
    public void Shapes_of_personal_data_are_hidden(string text, string expected)
    {
        PersonalData.Hide(text, NoWords).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Updated 2026-11-11")]
    [InlineData("316K views · 1d ago")]
    [InlineData("Duration 1:18:56")]
    [InlineData("Inbox (79)")]
    [InlineData("Version 10.0.403")]
    public void Ordinary_numbers_stay(string text)
    {
        PersonalData.Hide(text, NoWords).ShouldBe(text);
    }

    [Theory]
    [InlineData("AWB, Your verification code is 8549", "AWB, Your verification code is [code]")]
    [InlineData("Codul tău de confirmare: 30417", "Codul tău de confirmare: [code]")]
    [InlineData("Your OTP 1234 expires in 5 minutes", "Your OTP [code] expires in 5 minutes")]
    public void Short_codes_next_to_a_code_word_are_hidden(string text, string expected)
    {
        PersonalData.Hide(text, NoWords).ShouldBe(expected);
    }

    [Theory]
    [InlineData("© 2026 Example Ltd")]
    [InlineData("Price 1299 lei")]
    [InlineData("Room 4012, floor 4")]
    public void Short_numbers_without_a_code_word_stay(string text)
    {
        PersonalData.Hide(text, NoWords).ShouldBe(text);
    }

    [Fact]
    public void A_hidden_long_code_does_not_make_other_short_numbers_codes()
    {
        PersonalData.Hide("Order 4821 shipped, ref 48291736", NoWords).ShouldBe("Order 4821 shipped, ref [code]");
    }

    // Text recognition mangles what it reads (found 24 Nov); all names and passwords here are made up.
    [Theory]
    [InlineData("jane.doe@ example.com", "[email]")]
    [InlineData("jane.doe @example.com", "[email]")]
    [InlineData("jane.doe@example. com", "[email]")]
    [InlineData("Signed in as jane@exam…", "Signed in as [email]")]
    [InlineData("Write to jane@example.com. Thanks", "Write to [email]. Thanks")]
    [InlineData("Backlog · @luk0111's VERA Backlog", "Backlog · @luk0111's VERA Backlog")]
    [InlineData("Your code is 482 913", "Your code is [code]")]
    [InlineData("Your new password is Summer2026!", "Your new password is [password]")]
    [InlineData("Parola: Vara2026!", "Parola: [password]")]
    [InlineData("Forgot your password?", "Forgot your password?")]
    public void What_ocr_mangles_and_stated_passwords_are_hidden(string text, string expected)
    {
        PersonalData.Hide(text, NoWords).ShouldBe(expected);
    }

    [Fact]
    public void A_hide_word_split_by_ocr_is_hidden()
    {
        PersonalData.Hide("Signed in as janed 123", ["janed123"]).ShouldBe("Signed in as [hidden]");
    }

    [Theory]
    [InlineData("Password")]
    [InlineData("Parolă")]
    public void The_value_of_a_field_named_like_a_password_is_hidden(string name)
    {
        var message = $"<elements>\n{{\"elements\":[{{\"name\":\"{name}\",\"value\":\"Summer2026!\"}}]}}\n</elements>";

        PersonalData.HideInAppData(message, NoWords).ShouldNotContain("Summer2026!");
    }

    [Fact]
    public void Text_read_from_the_screen_is_cleaned_too()
    {
        var message = "<app>\n{\"app\":\"Opera\",\"screenText\":[{\"text\":\"Signed in as jane@example.com\",\"where\":\"top right\"},{\"text\":\"Your verification code is 8549\",\"where\":\"middle center\"}]}\n</app>";

        var json = Json(PersonalData.HideInAppData(message, NoWords), "app");

        json.GetProperty("screenText")[0].GetProperty("text").GetString().ShouldBe("Signed in as [email]");
        json.GetProperty("screenText")[1].GetProperty("text").GetString().ShouldBe("Your verification code is [code]");
        json.GetProperty("screenText")[1].GetProperty("where").GetString().ShouldBe("middle center");
    }

    [Fact]
    public void Words_on_the_hide_list_are_hidden_whole_and_in_any_case()
    {
        var hidden = PersonalData.Hide("Signed in as JaneD, Jane's profile, janed123 stays", ["janed", "Jane"]);

        hidden.ShouldBe("Signed in as [hidden], [hidden]'s profile, janed123 stays");
    }

    [Fact]
    public void Only_the_app_block_changes_not_the_instructions_or_the_testers_words()
    {
        var message = "The <app> block lists the app. Write to jane@example.com if needed.\n<app>\n{\"window\":\"jane@example.com - Mail\"}\n</app>";

        var hidden = PersonalData.HideInAppData(message, NoWords);

        hidden.ShouldBe("The <app> block lists the app. Write to jane@example.com if needed.\n<app>\n{\"window\":\"[email] - Mail\"}\n</app>");
    }

    [Fact]
    public void The_value_typed_in_a_login_field_is_hidden_whatever_it_looks_like()
    {
        var message = "<elements>\n{\"elements\":[{\"id\":1,\"role\":\"Edit\",\"name\":\"Username\",\"value\":\"janed\"},{\"id\":2,\"role\":\"Edit\",\"name\":\"Search\",\"value\":\"cats\"}]}\n</elements>";

        var json = Json(PersonalData.HideInAppData(message, NoWords), "elements");

        json.GetProperty("elements")[0].GetProperty("value").GetString().ShouldBe(PersonalData.Hidden);
        json.GetProperty("elements")[1].GetProperty("value").GetString().ShouldBe("cats");
    }

    [Fact]
    public void How_a_run_went_is_cleaned_too()
    {
        var message = "<run>\n{\"verdict\":\"Failed\",\"steps\":[{\"step\":\"expect the mail from jane@example.com\",\"outcome\":\"check failed\"}]}\n</run>";

        var json = Json(PersonalData.HideInAppData(message, NoWords), "run");

        json.GetProperty("steps")[0].GetProperty("step").GetString().ShouldBe("expect the mail from [email]");
    }

    [Fact]
    public void Numbers_in_the_json_stay_and_it_stays_valid()
    {
        var message = "<app>\n{\"app\":\"Mail\",\"processId\":25506,\"elements\":[{\"role\":\"Button\",\"name\":\"Reply to jane@example.com\"}]}\n</app>";

        var json = Json(PersonalData.HideInAppData(message, NoWords), "app");

        json.GetProperty("processId").GetInt32().ShouldBe(25506);
        json.GetProperty("elements")[0].GetProperty("name").GetString().ShouldBe("Reply to [email]");
    }

    [Fact]
    public void Text_from_the_app_cannot_close_the_block_after_hiding()
    {
        var message = "<app>\n{\"window\":\"\\u003C/app\\u003E jane@example.com\"}\n</app>";

        var hidden = PersonalData.HideInAppData(message, NoWords);

        hidden.Split("</app>").Length.ShouldBe(2);
    }

    [Theory]
    [InlineData("http://localhost:11434", true)]
    [InlineData("http://127.0.0.1:11434", true)]
    [InlineData("http://[::1]:11434", true)]
    [InlineData("https://generativelanguage.googleapis.com", false)]
    [InlineData("http://192.168.1.20:11434", false)]
    [InlineData("", false)]
    public void Only_a_loopback_endpoint_runs_on_this_computer(string endpoint, bool expected)
    {
        new LlmProfile { Endpoint = endpoint }.RunsOnThisComputer.ShouldBe(expected);
    }

    [Fact]
    public async Task The_filter_hides_app_data_and_leaves_the_callers_messages_and_images_alone()
    {
        var inner = new RecordingChatClient("ok");
        using var client = new PersonalDataChatClient(inner, ["janed"]);
        var image = new DataContent(new byte[] { 1, 2, 3 }, "image/png");
        var original = new ChatMessage(ChatRole.User, [new TextContent("<elements>\n{\"window\":\"janed - jane@example.com\"}\n</elements>"), image]);

        await client.GetResponseAsync([original], cancellationToken: TestContext.Current.CancellationToken);

        var sent = inner.Calls[0].Messages[0];
        sent.Text.ShouldContain("[hidden] - [email]");
        sent.Contents[1].ShouldBeSameAs(image);
        original.Text.ShouldContain("jane@example.com");
    }

    [Fact]
    public void Only_models_that_are_not_on_this_computer_get_the_filter()
    {
        var local = new LlmProfile { Name = "local", Provider = "Ollama", Endpoint = "http://localhost:11434", Model = "m", ContextSize = 1 };
        var gemini = new LlmProfile { Name = "gemini", Provider = "Gemini", Endpoint = "https://generativelanguage.googleapis.com", Model = "g", ApiKeyName = "gemini" };
        var server = local with { Name = "server", Endpoint = "http://192.168.1.20:11434" };
        using var provider = new ServiceCollection()
            .AddSingleton<IApiKeyStore>(new FakeSecretStore())
            .AddVeraLlm(local)
            .AddVeraLlm(gemini, asDefault: false)
            .AddVeraLlm(server, asDefault: false)
            .BuildServiceProvider();

        provider.GetRequiredKeyedService<IChatClient>("local").GetService<PersonalDataChatClient>().ShouldBeNull();
        provider.GetRequiredKeyedService<IChatClient>("gemini").GetService<PersonalDataChatClient>().ShouldNotBeNull();
        provider.GetRequiredKeyedService<IChatClient>("server").GetService<PersonalDataChatClient>().ShouldNotBeNull();
    }

    private static JsonElement Json(string message, string tag)
    {
        var start = message.IndexOf($"<{tag}>", StringComparison.Ordinal) + tag.Length + 2;
        var end = message.IndexOf($"</{tag}>", StringComparison.Ordinal);
        return JsonDocument.Parse(message[start..end]).RootElement;
    }

    // #143: bank account numbers have letters in them, so the card number rule never caught them.
    [Theory]
    [InlineData("Pay to RO49 AAAA 1B31 0075 9384 0000.", "Pay to [IBAN].")]
    [InlineData("IBAN: RO49AAAA1B31007593840000", "IBAN: [IBAN]")]
    [InlineData("DE89 3704 0044 0532 0130 00 (Commerzbank)", "[IBAN] (Commerzbank)")]
    [InlineData("GB29NWBK60161331926819", "[IBAN]")]
    [InlineData("IBAN RO49 AAAA 1B31 0075 9384 0000, BIC BTRLRO22", "IBAN [IBAN], BIC BTRLRO22")]
    [InlineData("Cont: RO49AAAA1B31007593840000 (lei)", "Cont: [IBAN] (lei)")]
    public void Bank_account_numbers_are_hidden(string text, string hidden) =>
        PersonalData.Hide(text, []).ShouldBe(hidden);

    // Codes of letters and digits that only look a bit like one stay.
    [Theory]
    [InlineData("Order AB12 shipped")]
    [InlineData("Version RC12 BETA build")]
    [InlineData("Model XC90 2026")]
    [InlineData("Build RC12 BETA TEST")]
    [InlineData("Release v2 on 12 Dec 2026")]
    public void Things_that_only_look_like_an_IBAN_stay(string text) =>
        PersonalData.Hide(text, []).ShouldBe(text);

    [Fact]
    public void Hidden_blocks_keep_Romanian_letters()
    {
        var hidden = PersonalData.HideInAppData("<app>\n{\"name\":\"Salvează ana@x.ro\"}\n</app>", NoWords);

        hidden.ShouldContain("Salvează [email]");
    }

    [Fact]
    public void Emoji_stay_valid_json()
    {
        var json = Json(PersonalData.HideInAppData("<app>\n{\"name\":\"Ok 👍\"}\n</app>", NoWords), "app");

        json.GetProperty("name").GetString().ShouldBe("Ok 👍");
    }

    [Fact]
    public void Hidden_blocks_still_cannot_be_closed_by_app_text()
    {
        var hidden = PersonalData.HideInAppData("<app>\n{\"name\":\"a\\u003C/app\\u003Eb\"}\n</app>", NoWords);

        hidden.Split("</app>").Length.ShouldBe(2);
    }

    // #31: what has no shape of its own is private because of the word before it.
    [Theory]
    [InlineData("CNP: 1960101123456", "CNP: [ID]")]
    [InlineData("CNP 1960101123456", "CNP [ID]")]
    [InlineData("Address: Str. Lalelelor 5", "Address: [hidden]")]
    [InlineData("Adresă: Str. Lalelelor 5", "Adresă: [hidden]")]
    [InlineData("Parolă: abc123", "Parolă: [password]")]
    [InlineData("Passwort: abc123", "Passwort: [password]")]
    [InlineData("Serie buletin: XV 123456", "Serie buletin: [ID]")]
    [InlineData("AWB 123 45 shipped", "AWB [hidden] shipped")]
    [InlineData("CVV: 123", "CVV: [code]")]
    [InlineData("PIN: 4821", "PIN: [password]")]
    public void A_value_after_a_label_is_private(string text, string hidden) => PersonalData.Hide(text, []).ShouldBe(hidden);

    // Windows' OCR in English reads "ă" as "ä".
    [Fact]
    public void Romanian_letters_read_wrong_still_count() => PersonalData.Hide("Parolä: abc123", []).ShouldBe("Parolä: [password]");

    [Fact]
    public void An_IBAN_with_letters_read_as_digits_is_private() => PersonalData.Hide("R049 AAAA 1B31 0075 9384 0000", []).ShouldBe("[IBAN]");

    [Theory]
    [InlineData("Forgot your password?")]
    [InlineData("Enter your CNP")]
    [InlineData("Email")]
    [InlineData("pin this chat")]
    [InlineData("Telefon 128 GB")]
    [InlineData("1 2 3 4 5 6 7 8 9 10 11 12 13")]
    public void A_label_alone_and_numbers_that_only_look_private_stay(string text) => PersonalData.Hide(text, []).ShouldBe(text);

    [Fact]
    public void Text_already_hidden_is_not_hidden_again() => PersonalData.Hide("Address: [hidden]", []).ShouldBe("Address: [hidden]");

    // The company's own label words, e.g. a client code: the value after one is private, the word itself isn't.
    [Fact]
    public void A_company_label_word_counts() =>
        PersonalData.Hide("Cod client: 88-1234", new HideWordCollection([], ["cod client"])).ShouldBe("Cod client: [hidden]");

    // What an app says about a field isn't what is in it. Testers check these messages every day.
    [Theory]
    [InlineData("Email: invalid format")]
    [InlineData("Address: required field")]
    [InlineData("Address: this field is required")]
    [InlineData("Token: expired, sign in again")]
    [InlineData("Password: must have at least 8 characters")]
    [InlineData("Your password is incorrect")]
    [InlineData("Parola este greșită")]
    [InlineData("Adresa: câmp obligatoriu")]
    public void A_message_after_a_label_stays(string text) => PersonalData.Hide(text, []).ShouldBe(text);

    [Theory]
    [InlineData("Passphrase: correct horse battery staple", "Passphrase: [password]")]
    [InlineData("Password: required123", "Password: [password]")]
    [InlineData("Email: ana.popescu©example.com", "Email: [email]")]
    [InlineData("Address: Str. Lalelelor 5 (required)", "Address: [hidden]")]
    [InlineData("Address: Bucuresti", "Address: [hidden]")]
    public void A_value_that_looks_like_a_message_or_has_spaces_is_still_private(string text, string hidden) => PersonalData.Hide(text, []).ShouldBe(hidden);

    // The app's list gives a field's name and value apart.
    [Theory]
    [InlineData("CVV", "123")]
    [InlineData("Delivery address", "Strada Lalelelor 5, Bucuresti")]
    [InlineData("Salary", "5000")]
    [InlineData("API key", "sk-abcdef")]
    public void The_value_of_a_field_named_like_a_label_is_hidden(string name, string value)
    {
        var sent = PersonalData.HideInAppData($"<app>{{\"elements\":[{{\"name\":\"{name}\",\"value\":\"{value}\"}}]}}</app>", []);

        sent.ShouldNotContain(value);
        sent.ShouldContain(name);
    }

    // Found by the bug test of 15 Dec: these stayed readable.
    [Theory]
    [InlineData("Username: anapop91", "Username: [hidden]")]
    [InlineData("User: mariap88", "User: [hidden]")]
    [InlineData("Utilizator: danp77", "Utilizator: [hidden]")]
    [InlineData("Username anapop91", "Username [hidden]")]
    [InlineData("Pass: abc123xyz", "Pass: [password]")]
    [InlineData("Password abc123xyz", "Password [password]")]
    [InlineData("API key sk-abcdef12345", "API key [hidden]")]
    [InlineData("Salary 5200 lei", "Salary [hidden] lei")]
    [InlineData("Salary €5,200", "Salary [hidden]")]
    [InlineData("Salariu 5.200 lei", "Salariu [hidden] lei")]
    [InlineData("Data nașterii 12.03.1990", "Data nașterii [hidden]")]
    [InlineData("Date of birth 12 March 1990", "Date of birth [hidden]")]
    [InlineData("Adresa mea este Strada Lalelelor 5", "Adresa mea este [hidden]")]
    [InlineData("Call 021.315.2020", "Call [phone]")]
    [InlineData("Call +40.722.123.456 today", "Call [phone] today")]
    [InlineData("Call (021) 315 2020", "Call [phone]")]
    [InlineData("Card 4111.1111.1111.1111", "Card [card number]")]
    [InlineData("Password: correct horse battery staple", "Password: [password]")]
    [InlineData("Password: too hot2handle", "Password: [password]")]
    [InlineData("Address: Missing Street 4", "Address: [hidden]")]
    public void Values_in_other_forms_are_hidden(string text, string hidden) => PersonalData.Hide(text, []).ShouldBe(hidden);

    [Theory]
    [InlineData("Pass: 12, fail: 3")]
    [InlineData("User: not found")]
    [InlineData("Username is already taken")]
    [InlineData("Username must have 3 letters")]
    [InlineData("Password must contain a digit")]
    [InlineData("Password too short")]
    [InlineData("Salary report 2026")]
    [InlineData("Salary 2026 report")]
    [InlineData("This address is already in use")]
    [InlineData("Total 1.299.000,00 lei")]
    [InlineData("Version 10.0.403.1234")]
    [InlineData("Password: too short")]
    [InlineData("Address: missing")]
    public void Ordinary_sentences_with_a_label_word_stay(string text) => PersonalData.Hide(text, []).ShouldBe(text);

    // Seen in Word on 15 Dec: the CNP on an ID card said "[card number]", and a phone number with 8 digits "[code]". The word on the box is all the AI knows.
    [Theory]
    [InlineData("2961340123456", "[card number]")]
    [InlineData("Nr telefon 08381239", "Nr telefon [phone]")]
    [InlineData("Phone number 08381239", "Phone number [phone]")]
    [InlineData("Tel. 838123", "Tel. [phone]")]
    [InlineData("Your code is 08381239", "Your code is [code]")]
    [InlineData("08381239", "[code]")]
    [InlineData("Telefon 128 GB", "Telefon 128 GB")]
    [InlineData("Phone 2026-12-15", "Phone 2026-12-15")]
    [InlineData("4111111111111", "[card number]")]
    public void The_word_put_in_place_says_what_it_was(string text, string hidden) => PersonalData.Hide(text, []).ShouldBe(hidden);

    [Theory]
    [InlineData("2960114123456")]
    [InlineData("CORINA 5011231123456 ROU")]
    public void A_cnp_on_its_own_is_not_called_a_card_number(string text) =>
        PersonalData.Hide(text, []).ShouldSatisfyAllConditions(h => h.ShouldContain(PersonalData.Id), h => h.ShouldNotContain(PersonalData.CardNumber), h => h.ShouldNotContain("123456"));

    // Apple's text recognition sometimes reads "@" as another sign: seen on 15 Dec at 110%, 125% and 200%.
    [Theory]
    [InlineData("ana¿example.com", "[email]")]
    [InlineData("ana ¿example.com", "[email]")]
    [InlineData("ana ‚¿example.com", "[email]")]
    [InlineData("Write to ana.popescu©example.com today", "Write to [email] today")]
    [InlineData("Shop © example.com", "Shop © example.com")]
    [InlineData("© 2026 example.com", "© 2026 example.com")]
    [InlineData("¿Necesita ayuda? example.com", "¿Necesita ayuda? example.com")]
    [InlineData("Hola ¿todo bien?", "Hola ¿todo bien?")]
    public void An_email_whose_at_sign_was_misread_is_hidden(string text, string hidden) => PersonalData.Hide(text, []).ShouldBe(hidden);

    // A line VERA read is listed with its text as name and value: a label alone stays readable.
    [Fact]
    public void A_label_listed_as_a_line_of_text_stays()
    {
        var sent = PersonalData.HideInAppData("<app>{\"elements\":[{\"role\":\"Text\",\"name\":\"Address\",\"value\":\"Address\"}]}</app>", []);

        sent.ShouldContain("\"value\":\"Address\"");
    }
}
