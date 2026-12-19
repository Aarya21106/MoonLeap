namespace MoonLeap.Core.Nlu;

// The keyboard-sized commands for the window in front (InstantCommands), questions about the screen, and agent tasks: listed in the
// guide so they can be found by search. They have no switch on the Commands page (Agent settings turn them off as a whole).
public static partial class CommandCatalog
{
    private static void AddGuideEntries(List<CatalogEntry> list)
    {
        list.AddRange(
        [
            E(GroupBrowser, "New tab, close tab, reopen", "Works in the browser in front (Chrome, Edge, Firefox, Brave). “Reopen tab” brings back the one you just closed.",
                ["new tab", "close this tab", "reopen the closed tab", "next tab", "previous tab"], CommandFeature.Always,
                ["open a new tab", "close tab"], ["browser", "tabs", "chrome", "edge", "ctrl t"]),
            E(GroupBrowser, "Go to a website", "Types the address into the browser's address bar and opens it.",
                ["go to youtube.com", "open wikipedia.org", "take me to github.com"], CommandFeature.Always,
                ["visit", "navigate to"], ["url", "site", "address", "link", "web page"]),
            E(GroupBrowser, "Search in a new tab", "Opens a new tab and searches for what you said.",
                ["search cats in a new tab", "open a new tab and search for train times"], CommandFeature.Always,
                null, ["google", "look up", "web"]),
            E(GroupBrowser, "Scroll the page", "Scrolls the window in front. Add “a little” or “a lot”, or say “again” to repeat. “Go to the top” and “go to the bottom” jump.",
                ["scroll down", "scroll up a little", "scroll down a lot", "go to the top", "page down", "again"], CommandFeature.Always,
                ["page up", "page down"], ["move", "read", "wheel", "bottom", "top"]),
            E(GroupBrowser, "Back, forward and refresh", "Goes to the previous or next page in the browser, or reloads it.",
                ["go back", "go forward", "refresh the page"], CommandFeature.Always, ["reload"], ["previous page", "history", "f5"]),
            E(GroupBrowser, "Zoom and find on the page", "Makes the page bigger or smaller, or finds a word on it.",
                ["zoom in", "zoom out", "reset zoom", "find price on this page"], CommandFeature.Always, null, ["bigger", "smaller", "ctrl f", "search page"]),

            E(GroupEditing, "Select, copy and paste", "Presses the usual shortcut in the app in front.",
                ["select all", "copy", "copy all", "paste", "cut"], CommandFeature.Always, null, ["clipboard", "highlight", "ctrl c", "ctrl v"]),
            E(GroupEditing, "Erase text", "“Erase it” clears the text box you are typing in; it only works in a text box, never on files. “Delete the last word” removes one word. Say “undo” to bring it back.",
                ["erase it", "delete the last word", "backspace"], CommandFeature.Always, ["clear it", "wipe it", "erase everything"], ["remove", "wipe", "clear"]),
            E(GroupEditing, "Undo and redo", "Takes back the last change, or puts it back again.",
                ["undo", "redo"], CommandFeature.Always, null, ["mistake", "ctrl z", "go back"]),
            E(GroupEditing, "Save", "Saves the document in front. “Save as” lets you pick a new name.",
                ["save", "save it", "save as"], CommandFeature.Always, null, ["ctrl s", "document", "file"]),
            E(GroupEditing, "Press any keys", "Presses a shortcut you name, for apps that have their own.",
                ["press control shift t", "press escape", "press alt f4"], CommandFeature.Always, ["press"], ["shortcut", "hotkey", "keyboard", "key"]),

            E(GroupScreen, "Ask about the screen", "MoonLeap looks at the window in front and answers. The picture is used for that one answer and not saved; it only goes to a cloud brain if you allowed cloud brains.",
                ["what's on my screen", "what does this error mean"], CommandFeature.Always,
                null, ["screenshot", "see", "look", "read", "explain", "vision"]),
            E(GroupScreen, "Where is…", "Shows you where something is: the Moon flies to it and the notch says where. Nothing is clicked.",
                ["where is the Wi-Fi setting", "where's the download button", "show me the volume mixer"], CommandFeature.Always,
                ["show me"], ["find", "locate", "point", "button", "menu"]),
            E(GroupScreen, "How do I…", "Walks you through it on the screen in front, one pointer at a time, so you learn the steps.",
                ["how do I change my wallpaper", "how can I turn on dark mode"], CommandFeature.Always, null, ["help", "teach", "steps", "tutorial"]),

            E(GroupAgent, "Do a task for me", "For things that take several steps. A brain reads the window in front and works through it, showing each step on the notch. Press Esc twice to stop it at any time. It asks before anything risky: sending, deleting, buying, or closing unsaved work.",
                ["open Notepad and write a shopping list", "turn on dark mode", "add 25 and 3 in the calculator"], CommandFeature.Always,
                null, ["agent", "automate", "steps", "do it for me", "task", "stop", "escape"]),
        ]);
    }
}
