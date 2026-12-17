using MoonLeap.Core.Apps;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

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
    [InlineData("Message Julian Class Say hi from MoonLeap", "Julian Class", "hi from MoonLeap")]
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
    [InlineData("Message Anish class high from MoonLeap", "Anish class", "high from MoonLeap")]   // real transcript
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
    [InlineData("Send a message to print class. Tell him hi from MoonLeap", "print class", "hi from MoonLeap")]                      // real transcript
    [InlineData("Send a message to Prian Class Tell him this is a hi from MoonLeap", "Prian Class", "this is a hi from MoonLeap")]   // real transcript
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
    [InlineData("That's right.", Answer.Yes)]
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

    [Theory]
    [InlineData("Hey Moon, open Chrome", CommandVerb.Open, "chrome")]
    [InlineData("Hi Moon, close Notepad", CommandVerb.Close, "notepad")]
    [InlineData("Moon, open Spotify", CommandVerb.Open, "spotify")]
    [InlineData("Hey MoonLeap, open Chrome", CommandVerb.Open, "chrome")]
    [InlineData("Hey Moon Leap, close Chrome", CommandVerb.Close, "chrome")]
    [InlineData("open moon", CommandVerb.Open, "moon")]
    public void HeyMoonPrefixStripsCleanlyForAppCommands(string said, CommandVerb verb, string target)
    {
        var cmd = Assert.IsType<AppIntent>(IntentParser.Parse(said)).Command;
        Assert.Equal(verb, cmd.Verb);
        Assert.Equal(target, cmd.Target);
    }

    [Fact]
    public void HeyMoonWorksAcrossOtherIntentsAndRejectsChatter()
    {
        var files = Assert.IsType<FilesIntent>(IntentParser.Parse("Ok Moon, open downloads"));
        Assert.Equal(PlaceKind.Downloads, files.Place.Kind);
        Assert.Equal("keyboards", Assert.IsType<WebSearchIntent>(IntentParser.Parse("Hey Moon, search Chrome for keyboards")).Query);
        Assert.Equal("Task Manager", Assert.IsType<SystemSettingsIntent>(IntentParser.Parse("Hey Moon Leap, open task manager")).Target.Name);
        Assert.Null(IntentParser.Parse("Hey Moon"));
        Assert.Null(IntentParser.Parse("thanks moon"));
    }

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
        Assert.Equal(typed, MoonLeap.Core.Nlu.ContactResolver.SearchText(saved));

    // ---- files ----

    private static FilesIntent Files(string said) => Assert.IsType<FilesIntent>(IntentParser.Parse(said));

    [Theory]
    [InlineData("open downloads", PlaceKind.Downloads)]
    [InlineData("Open Downloads.", PlaceKind.Downloads)]
    [InlineData("open my documents", PlaceKind.Documents)]
    [InlineData("open documents", PlaceKind.Documents)]
    [InlineData("open the pictures folder", PlaceKind.Pictures)]
    [InlineData("open my pictures", PlaceKind.Pictures)]
    [InlineData("open the music folder", PlaceKind.Music)]
    [InlineData("open my videos", PlaceKind.Videos)]
    [InlineData("open the desktop folder", PlaceKind.Desktop)]
    [InlineData("open my desktop", PlaceKind.Desktop)]
    [InlineData("open my user folder", PlaceKind.Profile)]
    [InlineData("open recycle bin", PlaceKind.RecycleBin)]
    [InlineData("open the recycle bin", PlaceKind.RecycleBin)]
    [InlineData("open this pc", PlaceKind.ThisPc)]
    [InlineData("open quick access", PlaceKind.QuickAccess)]
    [InlineData("open recent files", PlaceKind.Recent)]
    [InlineData("open this folder", PlaceKind.Here)]
    [InlineData("open here", PlaceKind.Here)]
    [InlineData("go to downloads", PlaceKind.Downloads)]
    [InlineData("could you please open the downloads folder", PlaceKind.Downloads)]
    public void OpensAKnownPlace(string said, PlaceKind place)
    {
        var f = Files(said);
        Assert.Equal(FileAction.Open, f.Action);
        Assert.Equal(place, f.Place.Kind);
        Assert.Null(f.Place.Child);
    }

    [Theory]
    [InlineData("open the invoices folder", PlaceKind.Here, "invoices")]
    [InlineData("open the invoices folder in downloads", PlaceKind.Downloads, "invoices")]
    [InlineData("open the tax returns folder on the desktop", PlaceKind.Desktop, "tax returns")]
    public void OpensAChildFolder(string said, PlaceKind parent, string child)
    {
        var f = Files(said);
        Assert.Equal(FileAction.Open, f.Action);
        Assert.Equal(new FilePlace(parent, child), f.Place);
    }

    [Theory]
    [InlineData("open in terminal", PlaceKind.Here, FileTool.Terminal)]
    [InlineData("open downloads in terminal", PlaceKind.Downloads, FileTool.Terminal)]
    [InlineData("powershell here", PlaceKind.Here, FileTool.PowerShell)]
    [InlineData("open powershell here", PlaceKind.Here, FileTool.PowerShell)]
    [InlineData("open a terminal in this folder", PlaceKind.Here, FileTool.Terminal)]
    [InlineData("open this folder in command prompt", PlaceKind.Here, FileTool.CommandPrompt)]
    [InlineData("open cmd here", PlaceKind.Here, FileTool.CommandPrompt)]
    [InlineData("open the desktop in powershell", PlaceKind.Desktop, FileTool.PowerShell)] // not bare "desktop": the words around it make it the folder
    public void OpensATerminalInAFolder(string said, PlaceKind place, FileTool tool)
    {
        var f = Files(said);
        Assert.Equal(FileAction.OpenIn, f.Action);
        Assert.Equal(place, f.Place.Kind);
        Assert.Equal(tool, f.Tool);
    }

    [Theory]
    [InlineData("open this folder in vs code", PlaceKind.Here, "vs code")]
    [InlineData("open downloads in code", PlaceKind.Downloads, "code")]
    [InlineData("open the selected file in notepad", PlaceKind.Selection, "notepad")]
    public void OpensAPlaceInAnApp(string said, PlaceKind place, string app)
    {
        var f = Files(said);
        Assert.Equal(FileAction.OpenIn, f.Action);
        Assert.Equal(FileTool.App, f.Tool);
        Assert.Equal(place, f.Place.Kind);
        Assert.Equal(app, f.App);
    }

    [Theory]
    [InlineData("create a folder called invoices", "invoices", true, PlaceKind.Here)]
    [InlineData("new folder photos in downloads", "photos", true, PlaceKind.Downloads)]
    [InlineData("create a file called notes dot txt", "notes.txt", false, PlaceKind.Here)]
    [InlineData("make a text file named todo dot md on the desktop", "todo.md", false, PlaceKind.Desktop)]
    [InlineData("create a new folder called work in progress in downloads", "work in progress", true, PlaceKind.Downloads)]
    [InlineData("new folder", null, true, PlaceKind.Here)]
    [InlineData("create a folder in downloads", null, true, PlaceKind.Downloads)]
    [InlineData("create a new file", null, false, PlaceKind.Here)]
    public void CreatesAFolderOrFile(string said, string? name, bool folder, PlaceKind place)
    {
        var f = Files(said);
        Assert.Equal(FileAction.Create, f.Action);
        Assert.Equal(name, f.Name);
        Assert.Equal(folder, f.Folder);
        Assert.Equal(place, f.Place.Kind);
    }

    [Theory]
    [InlineData("copy this path", PlaceKind.Here)]
    [InlineData("copy path", PlaceKind.Here)]
    [InlineData("copy the downloads path", PlaceKind.Downloads)]
    [InlineData("copy the path of the selected file", PlaceKind.Selection)]
    [InlineData("copy the file path", PlaceKind.Selection)]
    [InlineData("copy the desktop path", PlaceKind.Desktop)]
    public void CopiesAPath(string said, PlaceKind place)
    {
        var f = Files(said);
        Assert.Equal(FileAction.CopyPath, f.Action);
        Assert.Equal(place, f.Place.Kind);
    }

    [Theory]
    [InlineData("open desktop")]
    [InlineData("go to desktop")]
    [InlineData("show desktop")]
    [InlineData("open pictures")]
    [InlineData("open music")]
    [InlineData("open videos")]
    [InlineData("open file explorer")]
    [InlineData("open chrome")]
    [InlineData("open chrome in a new window")]
    [InlineData("open terminal")]
    [InlineData("open notepad on desktop 2")]
    [InlineData("create a new desktop")]
    [InlineData("open the startup folder")]
    [InlineData("open folder options")]
    [InlineData("open the family group")]
    public void LeavesOtherCommandsAlone(string said) => Assert.IsNotType<FilesIntent>(IntentParser.Parse(said));

    [Fact]
    public void StartupFolderStaysASettingsCommand() =>
        Assert.Equal("Startup Folder", Assert.IsType<SystemSettingsIntent>(IntentParser.Parse("open the startup folder")).Target.Name);

    [Theory]
    [InlineData("invoices", null)]
    [InlineData("notes.txt", null)]
    [InlineData("New folder (2)", null)]
    [InlineData("", "empty")]
    [InlineData("..", "folder")]
    [InlineData(".", "folder")]
    [InlineData("a/b", "contain")]
    [InlineData("a\\b", "contain")]
    [InlineData("C:evil", "contain")]
    [InlineData("what?", "contain")]
    [InlineData("a|b", "contain")]
    [InlineData("quote\"", "contain")]
    [InlineData("CON", "reserved")]
    [InlineData("nul.txt", "reserved")]
    [InlineData("COM1", "reserved")]
    [InlineData("lpt9.log", "reserved")]
    [InlineData("trailing.", "end")]
    [InlineData("trailing ", "space")]
    public void ChecksSpokenNames(string name, string? problem)
    {
        var found = FileNames.Problem(name);
        if (problem is null) Assert.Null(found);
        else Assert.Contains(problem, found, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ANameCannotLeaveItsParent()
    {
        var parent = Path.Combine(Path.GetTempPath(), "moonleap-parent");
        Assert.True(FileNames.StaysInside(parent, "child"));
        Assert.False(FileNames.StaysInside(parent, "..\\child"));
        Assert.False(FileNames.StaysInside(parent, "sub\\child"));
        Assert.Null(FileNames.Check(parent, "child.txt"));
        Assert.NotNull(FileNames.Check(parent, "..\\x"));
    }

    [Fact]
    public void NumbersLikeExplorer()
    {
        var taken = new HashSet<string> { "New folder", "New folder (2)" };
        Assert.Equal("New folder (3)", FileNames.Numbered(FileNames.DefaultFolder, taken.Contains));
        Assert.Equal(FileNames.DefaultFile, FileNames.Numbered(FileNames.DefaultFile, taken.Contains));
        Assert.Equal("New Text Document (2).txt", FileNames.Numbered(FileNames.DefaultFile, n => n == FileNames.DefaultFile));
    }

    [Theory]
    [InlineData("invoices", "Invoices")]
    [InlineData("tax returns", "Tax_Returns")]
    [InlineData("inv", "Invoices")]            // one name starts with it
    [InlineData("photos", null)]               // nothing like it
    public void FindsTheChildThatWasMeant(string spoken, string? expected) =>
        Assert.Equal(expected, FileNames.FindChild(["Invoices", "Tax_Returns", "Work", "Archive 2023"], spoken));

    [Fact]
    public void AnAmbiguousChildIsNotGuessed() =>
        Assert.Null(FileNames.FindChild(["Invoices 2023", "Invoices 2024"], "inv"));

    [Theory]
    [InlineData("type hello world", "hello world")]
    [InlineData("Type: Hello, world.", "Hello, world.")]
    [InlineData("Type, see you at 5.", "see you at 5.")]
    [InlineData("dictate I'll be there soon!", "I'll be there soon!")]
    [InlineData("Write. Thanks for the update.", "Thanks for the update.")]
    [InlineData("Can you type hello there?", "hello there?")]
    [InlineData("Um, type, um, hi", "um, hi")]                      // only the hesitation before the verb goes
    [InlineData("type in chrome", "in chrome")]
    [InlineData("type message Mom", "message Mom")]                // wins over the WhatsApp shapes
    [InlineData("type open notepad", "open notepad")]              // and over app commands
    public void ParsesDictation(string said, string text) =>
        Assert.Equal(text, Assert.IsType<DictateIntent>(IntentParser.Parse(said)).Text);

    [Theory]
    [InlineData("type")]
    [InlineData("Type.")]
    [InlineData("dictate ...")]
    [InlineData("typewriter")]
    [InlineData("typed hello")]
    [InlineData("write a WhatsApp message to Rahul")]
    [InlineData("write a message to Mom saying hi")]
    [InlineData("open Notepad")]
    [InlineData("Hello, how are you?")]
    public void DoesNotParseDictation(string said) =>
        Assert.IsNotType<DictateIntent>(IntentParser.Parse(said));

    [Fact]
    public void DictationIsNotSplitIntoASequence() =>
        Assert.Equal(["type open chrome and then close it"], CommandSequence.Split("type open chrome and then close it"));
}
