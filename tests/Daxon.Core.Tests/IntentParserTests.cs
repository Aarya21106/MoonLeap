using Daxon.Core.Apps;
using Daxon.Core.Nlu;

namespace Daxon.Core.Tests;

public class IntentParserTests
{
    [Theory]
    [InlineData("Open Chrome and search for YouTube.", "YouTube")]          // real transcript that failed before
    [InlineData("search Chrome for best mechanical keyboard", "best mechanical keyboard")]
    [InlineData("Search for cat videos on Chrome.", "cat videos")]
    [InlineData("google weather in Chennai", "weather in Chennai")]
    [InlineData("please look up how to tie a tie", "how to tie a tie")]
    [InlineData("Can you search for python tutorials?", "python tutorials")]
    public void ParsesChromeSearch(string said, string query) =>
        Assert.Equal(query, Assert.IsType<WebSearchIntent>(IntentParser.Parse(said)).Query);

    [Theory]
    [InlineData("Message Rahul on WhatsApp I'll be late.", "Rahul", "I'll be late")]
    [InlineData("message Mom on WhatsApp saying happy birthday", "Mom", "happy birthday")]
    [InlineData("Send Rahul a WhatsApp message saying I'm on my way.", "Rahul", "I'm on my way")]
    [InlineData("Message Julian Class Say hi from Daxon", "Julian Class", "hi from Daxon")]
    [InlineData("text Mom saying I'm late", "Mom", "I'm late")]
    [InlineData("text Priya on whatsapp that the meeting moved to 5", "Priya", "the meeting moved to 5")]
    public void ParsesWhatsAppMessage(string said, string contact, string body)
    {
        var intent = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse(said));
        Assert.Equal(contact, intent.Contact);
        Assert.Equal(body, intent.Text);
    }

    [Theory]
    [InlineData("open WhatsApp chat with Mom", "Mom")]
    [InlineData("Open chat with Rahul on WhatsApp.", "Rahul")]
    public void ParsesWhatsAppChat(string said, string contact) =>
        Assert.Equal(contact, Assert.IsType<WhatsAppChatIntent>(IntentParser.Parse(said)).Contact);

    [Theory]
    [InlineData("Message Julian Class", "Julian Class", null)]
    [InlineData("Message Julian Glass High from Water", "Julian Glass", "High from Water")] // real transcript
    [InlineData("Message Anish class high from Daxon", "Anish class", "high from Daxon")]   // real transcript
    public void SplitsLooseMessageAgainstContacts(string said, string name, string? body)
    {
        var contacts = new[] { "Julian Class", "Aanish Class", "Arjun Class", "Priyan Class", "Mom", "Rahul" }.Select(n => new AppEntry(n, "919000000000")).ToList();
        var loose = Assert.IsType<WhatsAppLooseIntent>(IntentParser.Parse(said));
        var split = ContactResolver.SplitLeading(loose.Words, contacts);
        Assert.NotNull(split);
        Assert.Equal(name, split!.Value.Name);
        Assert.Equal(body, split.Value.Body);
    }

    [Fact]
    public void LooseMessageWithNoContactMatchIsNotSplit() =>
        Assert.Null(ContactResolver.SplitLeading("zzz qqq", [new AppEntry("Mom", "919000000000")]));

    [Theory]
    [InlineData("Send a message to Julian Class.", "Julian Class")]          // real transcript
    [InlineData("message Mom on WhatsApp", "Mom")]
    [InlineData("write a WhatsApp message to Rahul", "Rahul")]
    public void SendAMessageStartsCompose(string said, string contact) =>
        Assert.Equal(contact, Assert.IsType<WhatsAppComposeIntent>(IntentParser.Parse(said)).Contact);

    [Theory]
    [InlineData("Send a message to Julie class. Tell him that his shoelace is not tied", "Julie class", "his shoelace is not tied")] // real transcript
    [InlineData("Send a message to print class. Tell him hi from Daxon", "print class", "hi from Daxon")]                      // real transcript
    [InlineData("Send a message to Prian Class Tell him this is a hi from Daxon", "Prian Class", "this is a hi from Daxon")]   // real transcript
    [InlineData("send a message to Mom saying happy birthday", "Mom", "happy birthday")]
    [InlineData("send a message to Mom on WhatsApp tell her I'm late", "Mom", "I'm late")]
    public void SendAMessageWithWords(string said, string contact, string body)
    {
        var m = Assert.IsType<WhatsAppMessageIntent>(IntentParser.Parse(said));
        Assert.Equal(contact, m.Contact);
        Assert.Equal(body, m.Text);
    }

    [Theory]
    [InlineData("Call Julian class.", "Julian class", false)]                       // real transcript
    [InlineData("Call Julian Class via WhatsApp", "Julian Class", false)]           // real transcript
    [InlineData("call Mom on WhatsApp", "Mom", false)]
    [InlineData("video call Mom", "Mom", true)]
    [InlineData("call Mom with video", "Mom", true)]
    [InlineData("WhatsApp video call Rahul", "Rahul", true)]
    public void ParsesWhatsAppCall(string said, string contact, bool video)
    {
        var c = Assert.IsType<WhatsAppCallIntent>(IntentParser.Parse(said));
        Assert.Equal(contact, c.Contact);
        Assert.Equal(video, c.Video);
    }

    [Theory]
    [InlineData("No, Julian Glass.", "Julian Glass")]       // real transcript
    [InlineData("no it's Priyan class", "Priyan class")]
    [InlineData("no", null)]
    [InlineData("yes", null)]
    public void ReadsANameCorrection(string said, string? name) => Assert.Equal(name, ConfirmationParser.Correction(said));

    [Theory]
    [InlineData("send it, bro", Answer.Yes)]   // real transcript
    [InlineData("send it", Answer.Yes)]
    [InlineData("don't send", Answer.No)]
    [InlineData("send a message to Mom", Answer.None)]
    public void SendIsAYes(string said, Answer expected) => Assert.Equal(expected, ConfirmationParser.Parse(said));

    [Theory]
    [InlineData("open the family group", "family", null)]
    [InlineData("Open the college group on WhatsApp.", "college", null)]
    [InlineData("open WhatsApp group book club", "book club", null)]
    [InlineData("message the family group on WhatsApp I'll be late", "family", "I'll be late")]
    [InlineData("send the college group saying see you at 5", "college", "see you at 5")]
    public void ParsesWhatsAppGroup(string said, string group, string? text)
    {
        var intent = Assert.IsType<WhatsAppGroupIntent>(IntentParser.Parse(said));
        Assert.Equal(group, intent.Group);
        Assert.Equal(text, intent.Text);
    }

    [Theory]
    [InlineData("search WhatsApp for invoice", "invoice")]
    [InlineData("Search for the invoice on WhatsApp.", "the invoice")]
    [InlineData("Search WhatsApp", "")]
    [InlineData("Search whatsapp.", "")]
    [InlineData("search in WhatsApp", "")]
    public void ParsesWhatsAppSearch(string said, string query) =>
        Assert.Equal(query, Assert.IsType<WhatsAppSearchIntent>(IntentParser.Parse(said)).Query);

    [Theory]
    [InlineData("Open environment variables.", "Environment Variables")]
    [InlineData("edit the environmental variables", "Environment Variables")]
    [InlineData("open power plan", "Power Options")]
    [InlineData("Change my power plan please", "Power Options")]
    [InlineData("open device manager", "Device Manager")]
    [InlineData("open the Wi-Fi settings", "Wi-Fi Settings")]
    [InlineData("open windows update settings", "Windows Update")]
    [InlineData("can you open task manager", "Task Manager")]
    [InlineData("Open Advanced Display Settings.", "Advanced Display Settings")]
    [InlineData("open display", "Display Settings")]
    public void ParsesSystemSettings(string said, string name) =>
        Assert.Equal(name, Assert.IsType<SystemSettingsIntent>(IntentParser.Parse(said)).Target.Name);

    [Theory]
    [InlineData("open environment variance", "Environment Variables")]
    [InlineData("open power plant", "Power Options")]
    [InlineData("open devise manager", "Device Manager")]
    public void ToleratesSlightlyMangledSettingsNames(string said, string name) =>
        Assert.Equal(name, Assert.IsType<SystemSettingsIntent>(IntentParser.Parse(said)).Target.Name);

    [Theory]
    [InlineData("Close environment variables.", "Environment Variables")]
    [InlineData("close the power plan", "Power Options")]
    public void ParsesSettingsClose(string said, string name)
    {
        var intent = Assert.IsType<SystemSettingsIntent>(IntentParser.Parse(said));
        Assert.True(intent.Close);
        Assert.Equal(name, intent.Target.Name);
    }

    [Theory]
    [InlineData("open spotify")]
    [InlineData("open settings of nothing")]
    [InlineData("open network drivers")]
    [InlineData("open services manager pro")]
    public void NonSettingsStayAppIntents(string said) =>
        Assert.IsType<AppIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("Coast calculator.", CommandVerb.Close, "calculator")]
    [InlineData("Course calculator", CommandVerb.Close, "calculator")]
    [InlineData("Hope notepad", CommandVerb.Open, "notepad")]
    public void MishearingsOfTheFirstWordAreFixed(string said, CommandVerb verb, string target)
    {
        var cmd = Assert.IsType<AppIntent>(IntentParser.Parse(said)).Command;
        Assert.Equal(verb, cmd.Verb);
        Assert.Equal(target, cmd.Target);
    }

    // Ordinary talking must never turn into an action, however much a word in it sounds like an app or setting.
    [Theory]
    [InlineData("Okay Claude added some multiple passes. Let's see how each of them works.")]
    [InlineData("Hope you are doing well today and that the project is going great")]
    [InlineData("Set up the environment variables for my project tomorrow morning before the meeting")]
    [InlineData("Start by opening the settings and then change the power plan later on")]
    [InlineData("Close to the end of the day I want to check the device manager and the services")]
    [InlineData("Cost of the calculator was around five hundred rupees last year")]
    [InlineData("I was talking about Chrome and the way it handles memory")]
    [InlineData("")]
    public void OrdinarySpeechIsNotACommand(string said) => Assert.Null(IntentParser.Parse(said));

    [Fact]
    public void SettingsTargetsAreAllFixedAndUnique()
    {
        Assert.All(SystemSettings.All, t => Assert.False(string.IsNullOrWhiteSpace(t.FileName)));
        var owners = SystemSettings.All.SelectMany(t => t.Aliases.Append(t.Name).Select(a => (Key: TextNormalizer.Squash(a), t.Name))).Distinct().GroupBy(x => x.Key);
        Assert.All(owners, g => Assert.Single(g));
    }

    [Theory]
    [InlineData("open chrome")]
    [InlineData("Close Microsoft Store.")]
    [InlineData("open whatsapp")]
    public void PlainAppCommandsStayAppIntents(string said) =>
        Assert.IsType<AppIntent>(IntentParser.Parse(said));

    [Fact]
    public void ContactNamesAreMatchedBySoundToo()
    {
        AppEntry[] contacts = [new("Rahul", "911"), new("Priyanka", "912"), new("Mom", "913")];
        Assert.Equal("Rahul", ContactResolver.Resolve("Rahool", contacts).Contact?.DisplayName);
        Assert.Equal(ContactResolution.NotFound, ContactResolver.Resolve("Zxqv", contacts).Kind);
    }
}

public class ContactSearchTextTests
{
    [Theory]
    [InlineData("Priyan Class", "Priyan Class")]
    [InlineData("Ammu Akka\U0001F929\U0001F929", "Ammu Akka")]
    [InlineData("Mithun God? \U0001F970", "Mithun God")]
    [InlineData("Guvaan ⚡", "Guvaan")]
    [InlineData("Jayati. C. Banerjee Ma'am", "Jayati. C. Banerjee Ma'am")]
    public void KeepsOnlyTypeableNameCharacters(string saved, string typed) =>
        Assert.Equal(typed, Daxon.Core.Nlu.ContactResolver.SearchText(saved));
}
