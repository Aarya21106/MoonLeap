"""Build data/commands/utterances.jsonl from MoonLeap's real intents.

Each line is one spoken command and the intent it should get. The settings
names and aliases are read from SystemSettings.cs so that list cannot drift.
Surface forms are the ways people say the command, including the mishearings
the parser already treats as numbers ("desktop to" is desktop 2).

Run from the repo root: python tools/generate_command_dataset.py
"""

from __future__ import annotations

import json
import re
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SETTINGS_CS = ROOT / "src" / "MoonLeap.Core" / "Nlu" / "SystemSettings.cs"
OUT = ROOT / "data" / "commands" / "utterances.jsonl"

# Spoken app names. Kept off words the window parser refuses (text, zoom, screen).
APPS = [
    "chrome", "spotify", "notepad", "vs code", "edge", "discord", "slack",
    "cursor", "firefox", "word", "excel", "whatsapp", "calculator", "steam",
    "paint", "outlook", "file explorer", "terminal", "photos", "notepad",
]
# A shorter set for the combinations that would otherwise repeat the same shape.
COMMON = ["chrome", "spotify", "notepad", "vs code", "edge", "discord", "cursor", "firefox", "word", "whatsapp"]
FRONT = [None]  # null target: the window in front

OPEN_VERBS = ["open", "launch", "start", "run", "fire up", "bring up", "switch to"]
CLOSE_VERBS = ["close", "quit", "exit", "shut down"]
FORCE_VERBS = ["force close", "force quit", "kill", "terminate"]


def load_settings() -> list[dict]:
    text = SETTINGS_CS.read_text(encoding="utf-8")
    body = text.split("public static readonly IReadOnlyList<SettingsTarget> All =", 1)[1]
    body = body.split("];", 1)[0]
    found = []
    for match in re.finditer(r"\bT\((.*?)\)\s*,", body, re.S):
        call = match.group(1)
        strings = re.findall(r'"([^"]*)"', call)
        if len(strings) < 2:
            continue
        name, file_name = strings[0], strings[1]
        # Third argument is either null or a quoted launch argument, then the spoken aliases.
        after_file = call.split(f'"{file_name}"', 1)[1]
        if re.match(r"\s*,\s*null\b", after_file):
            alias_source = after_file.split("null", 1)[1]
        else:
            alias_source = re.sub(r'^\s*,\s*"(?:[^"\\]|\\.)*"', "", after_file, count=1)
        aliases = [
            alias for alias in re.findall(r'"([^"]*)"', alias_source)
            if not re.search(r"[\\./]|shell:", alias)
        ]
        found.append({"name": name, "aliases": aliases})
    if len(found) < 80:
        raise SystemExit(f"expected the settings allowlist, parsed {len(found)}")
    return found


class Builder:
    def __init__(self) -> None:
        self.rows: list[dict] = []
        self.seen: set[str] = set()

    def add(self, text: str, intent: str, slots: dict, note: str | None = None) -> None:
        text = re.sub(r"\s+", " ", text).strip()
        key = re.sub(r"[^a-z0-9#]+", " ", text.lower()).strip()
        if not text or key in self.seen:
            return
        self.seen.add(key)
        row = {"text": text, "intent": intent, "slots": slots}
        if note:
            row["note"] = note
        self.rows.append(row)


def app(verb: str, target: str, all_: bool = False, then: str | None = None) -> dict:
    return {"verb": verb, "target": target, "all": all_, "then": then}


def window(verb: str, target: str | None) -> dict:
    return {"verb": verb, "target": target}


def desktop(action: str, where: str, number: int = 0, app_name: str | None = None) -> dict:
    return {"action": action, "where": where, "number": number, "app": app_name}


def main() -> None:
    b = Builder()
    settings = load_settings()

    # --- Apps: open, close, quit, force close, close-all ---
    for verb in OPEN_VERBS:
        for name in COMMON:
            b.add(f"{verb} {name}", "app", app(verb if verb != "switch to" else "open", name))
    for verb in ("open", "launch", "start"):
        for name in APPS:
            b.add(f"{verb} {name}", "app", app(verb, name))
            b.add(f"{verb} the {name}", "app", app(verb, name))
    for name in ("spotify", "chrome", "notepad", "vs code", "discord"):
        b.add(f"please open {name}", "app", app("open", name))
        b.add(f"can you open {name}", "app", app("open", name))
        b.add(f"open {name} for me", "app", app("open", name))

    for verb in CLOSE_VERBS:
        for name in COMMON:
            b.add(f"{verb} {name}", "app", app("quit" if verb != "close" else "close", name))
    for name in ("chrome", "spotify", "cursor", "word", "excel"):
        b.add(f"close {name} please", "app", app("close", name))
        b.add(f"please quit {name}", "app", app("quit", name))
    b.add("open chrome no wait spotify", "app", app("open", "spotify"), "self-correction")
    b.add("close vs code i mean notepad", "app", app("close", "notepad"), "self-correction")
    b.add("quit whatsapp whatsapp", "app", app("quit", "whatsapp"), "stutter")
    b.add("close all chrome", "app", app("close", "chrome", all_=True))
    b.add("close all chrome windows", "app", app("close", "chrome", all_=True))
    b.add("close all browsers", "app", app("close", "browsers", all_=True))
    b.add("close all browser", "app", app("close", "browser", all_=True))
    b.add("quit all firefox", "app", app("quit", "firefox", all_=True))
    b.add("close all office apps", "app", app("close", "office apps", all_=True))
    b.add("close every chrome window", "app", app("close", "chrome", all_=True))

    for verb in FORCE_VERBS:
        for name in ("chrome", "notepad", "cursor", "discord", "spotify", "edge", "steam", "outlook"):
            b.add(f"{verb} {name}", "app", app("force close", name))
    b.add("force close notepad please", "app", app("force close", "notepad"))
    b.add("kill chrome", "app", app("force close", "chrome"), "always confirmed before it runs")

    # Open, then change the window as it appears.
    for name in COMMON:
        b.add(f"open {name} full screen", "app", app("open", name, then="fullscreen"))
        b.add(f"open {name} in full screen", "app", app("open", name, then="fullscreen"))
        b.add(f"launch {name} maximized", "app", app("open", name, then="maximize"))
        b.add(f"start {name} minimized", "app", app("open", name, then="minimize"))
        b.add(f"open {name} fullscreen", "app", app("open", name, then="fullscreen"))

    # --- Window state. target null means the window in front. ---
    lead = {
        "maximize": ["maximize", "maximise", "maximize the", "max"],
        "minimize": ["minimize", "minimise", "hide", "min"],
        "restore": ["restore", "unhide", "unmaximize", "unmaximise", "restore down"],
        "fullscreen": ["full screen", "fullscreen"],
        "shrink": ["shrink"],
    }
    for verb, forms in lead.items():
        for form in forms:
            for name in COMMON:
                b.add(f"{form} {name}", "window", window(verb, name))
            b.add(f"{form} this", "window", window(verb, None))
            b.add(f"{form} this window", "window", window(verb, None))
            b.add(f"{form} it", "window", window(verb, None))

    make_max = ["bigger", "big", "larger", "large"]
    for word in make_max:
        for name in COMMON:
            b.add(f"make {name} {word}", "window", window("maximize", name))
            b.add(f"{name} {word}", "window", window("maximize", name))
        b.add(f"make it {word}", "window", window("maximize", None))
        b.add(f"make this {word}", "window", window("maximize", None))
    for name in COMMON:
        b.add(f"enlarge {name}", "window", window("maximize", name))
        b.add(f"expand {name}", "window", window("maximize", name))
        b.add(f"make {name} full screen", "window", window("fullscreen", name))
        b.add(f"make {name} fullscreen", "window", window("fullscreen", name))
        b.add(f"put {name} in full screen", "window", window("fullscreen", name))
        b.add(f"put {name} in full screen mode", "window", window("fullscreen", name))
        b.add(f"{name} full screen", "window", window("fullscreen", name))
        b.add(f"{name} fullscreen", "window", window("fullscreen", name))
        b.add(f"{name} for screen", "window", window("fullscreen", name), "full heard as for")
        b.add(f"{name} full screen mode", "window", window("fullscreen", name))
        b.add(f"{name} maximized", "window", window("maximize", name))
        b.add(f"make {name} maximized", "window", window("maximize", name))
        b.add(f"make {name} smaller", "window", window("shrink", name), "restore if maximized, otherwise minimize")
        b.add(f"{name} smaller", "window", window("shrink", name))
        b.add(f"make {name} small", "window", window("shrink", name))
        b.add(f"send {name} to the taskbar", "window", window("minimize", name))
        b.add(f"put {name} on the taskbar", "window", window("minimize", name))
        b.add(f"{name} to the taskbar", "window", window("minimize", name))
        b.add(f"get {name} out of the way", "window", window("minimize", name))
        b.add(f"put {name} away", "window", window("minimize", name))
        b.add(f"tuck {name} away", "window", window("minimize", name))
        b.add(f"move {name} aside", "window", window("minimize", name))
        b.add(f"drop {name} down", "window", window("minimize", name))
        b.add(f"park {name}", "window", window("minimize", name))
        b.add(f"background {name}", "window", window("minimize", name))
        b.add(f"bring {name} back", "window", window("restore", name))
        b.add(f"get {name} back", "window", window("restore", name))
        b.add(f"put {name} back", "window", window("restore", name))
        b.add(f"pop {name} back up", "window", window("restore", name))
        b.add(f"show {name} again", "window", window("restore", name))
        b.add(f"{name} back", "window", window("restore", name))
        b.add(f"make {name} a window", "window", window("restore", name))
        b.add(f"put {name} in a window", "window", window("restore", name))
        b.add(f"{name} windowed", "window", window("restore", name))
        b.add(f"{name} windowed mode", "window", window("restore", name))
        b.add(f"{name} normal size", "window", window("restore", name))

    for text, verb in (
        ("go full screen", "fullscreen"),
        ("full screen", "fullscreen"),
        ("fullscreen", "fullscreen"),
        ("go fullscreen", "fullscreen"),
        ("full screen mode", "fullscreen"),
        ("exit full screen", "restore"),
        ("leave full screen", "restore"),
        ("get out of full screen", "restore"),
        ("restore down", "restore"),
        ("unmaximize", "restore"),
        ("windowed mode", "restore"),
        ("normal size", "restore"),
        ("make it normal", "restore"),
        ("make it a window", "restore"),
        ("make this a window", "restore"),
        ("bigger", "maximize"),
        ("fill the screen", "maximize"),
        ("take the whole screen", "maximize"),
        ("cover the screen", "maximize"),
        ("smaller", "shrink"),
        ("minimize this window", "minimize"),
        ("maximize it", "maximize"),
        ("hide this", "minimize"),
        ("hide it", "minimize"),
        ("maximize this one", "maximize"),
        ("minimize the window", "minimize"),
        ("restore this window", "restore"),
        ("make this bigger", "maximize"),
        ("make it smaller", "shrink"),
        ("make this full screen", "fullscreen"),
        ("put this in full screen", "fullscreen"),
        ("send this to the taskbar", "minimize"),
        ("get this out of the way", "minimize"),
        ("put it away", "minimize"),
        ("tuck it away", "minimize"),
        ("bring it back", "restore"),
        ("get it back", "restore"),
        ("this back", "restore"),
        ("show it again", "restore"),
        ("maximize the front window", "maximize"),
        ("minimize the window in front", "minimize"),
        ("hide the one in front", "minimize"),
    ):
        b.add(text, "window", window(verb, None), "the window in front, not an app of that name")

    # --- Show the desktop (every window), not a virtual desktop. ---
    for text in (
        "show desktop", "show the desktop", "show me the desktop", "go to desktop",
        "go to the desktop", "take me to the desktop", "switch to desktop",
        "minimize all", "minimize everything", "minimize all windows", "minimise everything",
        "hide everything", "hide all the windows", "hide all windows", "clear the screen",
        "clear screen", "get everything out of the way",
    ):
        b.add(text, "show_desktop", {})

    # --- Virtual desktops ---
    # Cardinals can follow the word desktop. Ordinals stand in front of it, and a few of them are mishearings.
    cardinals = {
        1: ["1", "one", "won"],
        2: ["2", "two", "to", "too"],
        3: ["3", "three"],
        4: ["4", "four", "for", "fore"],
        5: ["5", "five"],
        6: ["6", "six"],
        7: ["7", "seven"],
        8: ["8", "eight"],
        9: ["9", "nine"],
        10: ["10", "ten"],
    }
    ordinals = {
        1: ["first", "fist", "fast", "1st"],
        2: ["second", "sec", "2nd"],
        3: ["third", "3rd"],
        4: ["fourth", "4th"],
        5: ["fifth", "5th"],
    }
    for number, words in cardinals.items():
        for word in words:
            b.add(f"go to desktop {word}", "desktop", desktop("go", "number", number))
            b.add(f"switch to desktop {word}", "desktop", desktop("go", "number", number))
            b.add(f"desktop {word}", "desktop", desktop("go", "number", number))
            if number <= 5 and word in ("1", "2", "3", "4", "5", "one", "two", "three", "four", "five"):
                b.add(f"show desktop number {word}", "desktop", desktop("go", "number", number))
                b.add(f"jump to desktop {word}", "desktop", desktop("go", "number", number))
                b.add(f"take me to desktop {word}", "desktop", desktop("go", "number", number))
                b.add(f"bring me to desktop {word}", "desktop", desktop("go", "number", number))
                b.add(f"desk {word}", "desktop", desktop("go", "number", number), "desktop clipped to desk")
                b.add(f"go to district {word}", "desktop", desktop("go", "number", number), "desktop heard as district")
                b.add(f"go to disturb {word}", "desktop", desktop("go", "number", number), "desktop heard as disturb")
    for number, words in ordinals.items():
        for ordinal in words:
            b.add(f"the {ordinal} desktop", "desktop", desktop("go", "number", number))
            b.add(f"go to the {ordinal} desktop", "desktop", desktop("go", "number", number))
            b.add(f"{ordinal} desktop", "desktop", desktop("go", "number", number))
            if ordinal in ("first", "second", "third", "fourth", "fifth"):
                b.add(f"go to the {ordinal} one", "desktop", desktop("go", "number", number))
                b.add(f"take me to the {ordinal} one", "desktop", desktop("go", "number", number))

    b.add("go to the last desktop", "desktop", desktop("go", "last"))
    b.add("the last desktop", "desktop", desktop("go", "last"))
    b.add("last desktop", "desktop", desktop("go", "last"))
    b.add("go to the last one", "desktop", desktop("go", "last"))
    b.add("back to desktop 1", "desktop", desktop("go", "number", 1))
    b.add("go back to the first desktop", "desktop", desktop("go", "number", 1))
    b.add("back to the first desktop", "desktop", desktop("go", "number", 1))

    for text, where in (
        ("next desktop", "next"),
        ("the next desktop", "next"),
        ("go to the next desktop", "next"),
        ("switch to the next desktop", "next"),
        ("previous desktop", "previous"),
        ("the previous desktop", "previous"),
        ("switch to the previous desktop", "previous"),
        ("go to the previous desktop", "previous"),
        ("prev desktop", "previous"),
        ("other desktop", "other"),
        ("the other desktop", "other"),
        ("switch desktop", "other"),
        ("flip desktops", "other"),
        ("toggle desktop", "other"),
        ("desktop left", "previous"),
        ("desktop right", "next"),
        ("left desktop", "previous"),
        ("right desktop", "next"),
        ("next workspace", "next"),
        ("previous workspace", "previous"),
        ("next space", "next"),
        ("previous space", "previous"),
        ("other workspace", "other"),
    ):
        b.add(text, "desktop", desktop("go", where))

    for text in (
        "new desktop", "create a new desktop", "create a desktop", "add a desktop", "add desktop",
        "another desktop", "one more desktop", "give me a desktop", "give me a new desktop",
        "give me another desktop", "fresh desktop", "blank desktop", "a new one",
        "new workspace", "new space", "another space", "another workspace",
        "open a new desktop", "start a new desktop", "make a new desktop", "make a desktop",
        "i want a new desktop", "can i have a new desktop", "i need another desktop",
        "create a new virtual desktop", "add a virtual desktop", "new virtual desktop",
    ):
        b.add(text, "desktop", desktop("go", "new"))

    places = [
        ("desktop 2", "number", 2),
        ("desktop 3", "number", 3),
        ("desktop two", "number", 2),
        ("desktop to", "number", 2),
        ("desktop for", "number", 4),
        ("the second desktop", "number", 2),
        ("the third desktop", "number", 3),
        ("a new desktop", "new", 0),
        ("the next desktop", "next", 0),
        ("the last desktop", "last", 0),
        ("the other desktop", "other", 0),
    ]
    move_verbs = ["move", "send", "throw", "stick", "shift", "slide"]
    for name in ("chrome", "spotify", "notepad", "vs code", "edge", "discord"):
        for phrase, where, number in places:
            for verb in move_verbs[:4]:
                b.add(f"{verb} {name} to {phrase}", "desktop", desktop("move", where, number, name))
            b.add(f"{name} to {phrase}", "desktop", desktop("move", where, number, name))
            b.add(f"put {name} on {phrase}", "desktop", desktop("open", where, number, name), "put opens, or moves if it is already open")
            b.add(f"open {name} on {phrase}", "desktop", desktop("open", where, number, name))
            b.add(f"launch {name} on {phrase}", "desktop", desktop("open", where, number, name))
            b.add(f"run {name} on {phrase}", "desktop", desktop("open", where, number, name))
            b.add(f"{name} on {phrase}", "desktop", desktop("open", where, number, name))
    for phrase, where, number in places:
        b.add(f"move this to {phrase}", "desktop", desktop("move", where, number, None))
        b.add(f"send this window to {phrase}", "desktop", desktop("move", where, number, None))
        b.add(f"this to {phrase}", "desktop", desktop("move", where, number, None))
        b.add(f"move it to {phrase}", "desktop", desktop("move", where, number, None))
        b.add(f"throw this on {phrase}", "desktop", desktop("move", where, number, None))
    b.add("move chrome over to desktop 2", "desktop", desktop("move", "number", 2, "chrome"))
    b.add("slide spotify over to a new desktop", "desktop", desktop("move", "new", 0, "spotify"))
    b.add("i want notepad on desktop 2", "desktop", desktop("open", "number", 2, "notepad"))
    b.add("can i have chrome on a new desktop", "desktop", desktop("open", "new", 0, "chrome"))
    b.add("fire up notepad on desktop 3", "desktop", desktop("open", "number", 3, "notepad"))
    b.add("start spotify on the second desktop", "desktop", desktop("open", "number", 2, "spotify"))
    b.add("give me notepad on desktop 2", "desktop", desktop("open", "number", 2, "notepad"))

    for text, where, number in (
        ("close this desktop", "current", 0),
        ("close the current desktop", "current", 0),
        ("remove this desktop", "current", 0),
        ("delete this desktop", "current", 0),
        ("get rid of this desktop", "current", 0),
        ("drop this desktop", "current", 0),
        ("close desktop 2", "number", 2),
        ("close desktop 3", "number", 3),
        ("remove desktop 4", "number", 4),
        ("delete desktop two", "number", 2),
        ("close the second desktop", "number", 2),
        ("close the last desktop", "last", 0),
        ("delete the first desktop", "number", 1),
        ("get rid of desktop 2", "number", 2),
    ):
        b.add(text, "desktop", desktop("close", where, number))

    # --- Chrome search ---
    queries = [
        "best mechanical keyboard", "weather in pune", "cats", "youtube",
        "how to tie a tie", "cheap flights to delhi", "pasta recipe",
        "windows 11 shortcuts", "parakeet speech model", "nearest coffee",
        "python list comprehension", "ipl score",
    ]
    for query in queries:
        b.add(f"search chrome for {query}", "web_search", {"query": query})
        b.add(f"google {query}", "web_search", {"query": query})
        b.add(f"look up {query}", "web_search", {"query": query})
        b.add(f"look up {query} on chrome", "web_search", {"query": query})
        b.add(f"search for {query} on chrome", "web_search", {"query": query})
        b.add(f"find {query} on chrome", "web_search", {"query": query})
        b.add(f"open chrome and search for {query}", "web_search", {"query": query})
        b.add(f"search google chrome for {query}", "web_search", {"query": query})

    # --- WhatsApp ---
    contacts = ["Mom", "Dad", "Rahul", "Julian Class", "Priya"]
    bodies = ["I'll be late", "see you at 5", "on my way", "happy birthday"]
    for contact in contacts:
        b.add(f"message {contact} on WhatsApp", "whatsapp_compose", {"contact": contact})
        b.add(f"text {contact} on whatsapp", "whatsapp_compose", {"contact": contact})
        b.add(f"send a message to {contact}", "whatsapp_compose", {"contact": contact})
        b.add(f"open WhatsApp chat with {contact}", "whatsapp_chat", {"contact": contact})
        b.add(f"open chat with {contact} on WhatsApp", "whatsapp_chat", {"contact": contact})
        b.add(f"chat with {contact} on WhatsApp", "whatsapp_chat", {"contact": contact})
        b.add(f"call {contact}", "whatsapp_call", {"contact": contact, "video": False})
        b.add(f"call {contact} on WhatsApp", "whatsapp_call", {"contact": contact, "video": False})
        b.add(f"ring {contact}", "whatsapp_call", {"contact": contact, "video": False})
        b.add(f"video call {contact}", "whatsapp_call", {"contact": contact, "video": True})
        b.add(f"video call {contact} on WhatsApp", "whatsapp_call", {"contact": contact, "video": True})
        b.add(f"call {contact} with video", "whatsapp_call", {"contact": contact, "video": True})
        for body in bodies[:2]:
            b.add(f"message {contact} on WhatsApp {body}", "whatsapp_message", {"contact": contact, "body": body})
            b.add(f"text {contact} saying {body}", "whatsapp_message", {"contact": contact, "body": body})
            b.add(f"send a message to {contact} saying {body}", "whatsapp_message", {"contact": contact, "body": body})
            b.add(f"send {contact} a WhatsApp message saying {body}", "whatsapp_message", {"contact": contact, "body": body})
        b.add(f"message {contact} hi", "whatsapp_loose", {"words": f"{contact} hi"}, "name and words with no saying-marker")

    groups = ["family", "college", "work", "project"]
    for group in groups:
        b.add(f"open the {group} group", "whatsapp_group", {"group": group, "body": None})
        b.add(f"open the {group} group on WhatsApp", "whatsapp_group", {"group": group, "body": None})
        b.add(f"open WhatsApp group {group}", "whatsapp_group", {"group": group, "body": None})
        b.add(f"message the {group} group on WhatsApp see you at 5", "whatsapp_group", {"group": group, "body": "see you at 5"})
        b.add(f"send the {group} group saying I'll be late", "whatsapp_group", {"group": group, "body": "I'll be late"})

    for query in ("invoice", "the meeting", "rahul", "flight tickets", "birthday"):
        b.add(f"search WhatsApp for {query}", "whatsapp_search", {"query": query})
        b.add(f"find {query} on WhatsApp", "whatsapp_search", {"query": query})
        b.add(f"look up {query} on WhatsApp", "whatsapp_search", {"query": query})

    # --- Settings and Windows tools, one row per alias people actually say. ---
    verb_led = ("change", "check", "show", "uninstall", "add", "create", "forget", "make", "reset", "free", "remove", "enable")
    open_verbs = ["open", "show", "launch", "pull up", "change", "edit"]
    popular = {
        "Bluetooth Settings", "Wi-Fi Settings", "Windows Update", "Display Settings", "Sound Settings",
        "Task Manager", "Settings", "Windows Security", "Storage Settings", "Night Light", "VPN Settings",
        "Default Apps", "Startup Apps", "Microphone Privacy", "Personalization", "Delivery Optimization",
        "Core Isolation", "Registry Editor", "Device Manager", "Power & Sleep Settings",
    }
    for target in settings:
        spoken = target["aliases"] or [target["name"].lower()]
        primary = spoken[0]
        if primary.split()[0] not in verb_led:
            b.add(f"open {primary}", "settings", {"name": target["name"], "close": False})
            b.add(f"close {primary}", "settings", {"name": target["name"], "close": True})
            if target["name"] in popular:
                for verb in open_verbs[1:]:
                    b.add(f"{verb} {primary}", "settings", {"name": target["name"], "close": False})
        else:
            b.add(primary, "settings", {"name": target["name"], "close": False}, "the alias is the whole phrase")
        for alias in spoken[1:]:
            if alias.split()[0] in verb_led:
                b.add(alias, "settings", {"name": target["name"], "close": False})
            else:
                b.add(f"open {alias}", "settings", {"name": target["name"], "close": False})

    # --- Yes / no, only the short answers the confirmation parser accepts. ---
    for text in (
        "yes", "yeah", "yep", "yup", "yea", "sure", "ok", "okay", "correct", "confirm",
        "affirmative", "absolutely", "definitely", "right", "do it", "go ahead",
        "that's right", "sounds good", "please do", "send it", "yes please", "go for it", "let's go",
    ):
        b.add(text, "confirm", {"answer": "yes"})
    for text in (
        "no", "nope", "nah", "cancel", "nevermind", "wrong", "negative", "abort", "don't",
        "stop", "never mind", "not that", "do not", "no no",
    ):
        b.add(text, "confirm", {"answer": "no"})

    # --- Not a command. These are the collisions the parser must not fire on. ---
    negatives = [
        ("zoom chrome", "zoom is the browser zoom, not maximize"),
        ("zoom in", "zoom is not a window command"),
        ("snap chrome left", "snap is not maximize or a desktop"),
        ("put chrome on the left", "snap, not a desktop move"),
        ("put it on the left", "snap"),
        ("half screen", "snap"),
        ("split screen", "snap"),
        ("tile windows", "snap, not a command MoonLeap has"),
        ("turn the volume up", "volume is not a MoonLeap command"),
        ("mute", "volume is not a MoonLeap command"),
        ("lock the pc", "not a MoonLeap command"),
        ("what time is it", "chatter"),
        ("tell me a joke", "chatter"),
        ("play some jazz", "chatter"),
        ("open the door", "not an app"),
        ("close the door", "not an app"),
        ("thanks", "chatter"),
        ("thanks moon", "chatter"),
        ("how are you", "chatter"),
        ("i'm heading out", "chatter"),
        ("move on", "not a desktop move"),
        ("move chrome to desktop", "no desktop number"),
        ("go to desktop 0", "desktops start at 1"),
        ("desktop zero", "desktops start at 1"),
        ("open desktop", "not a new virtual desktop"),
        ("chrome", "a name with no verb"),
        ("next", "next with no desktop"),
        ("switch", "switch with no target"),
        ("kill the window", "kill without an app is not force close"),
        ("yeet spotify", "not a close or a hide"),
        ("make it pop", "not maximize"),
        ("remind me to call mom", "not a WhatsApp call"),
        ("call me maybe", "not a contact"),
        ("message in a bottle", "not a WhatsApp message"),
        ("text me when you land", "not a saved contact command"),
        ("search my email for the invoice", "not WhatsApp and not Chrome"),
        ("open the pod bay doors", "not an app"),
        ("make the font in word bigger", "a document zoom, not the window and not Text Size"),
        ("restore my files", "not restore-window and not system restore"),
        ("i need a new keyboard", "chatter, not a new desktop"),
        ("the desktop is messy", "chatter"),
        ("close but no wait", "correction with nothing after it"),
        ("force", "force with no app"),
        ("hide", "hide with no window"),
        ("full", "full with no screen and no app"),
    ]
    for text, why in negatives:
        b.add(text, "none", {"reason": why}, why)

    # A polite or hesitant surface on a spread of the commands, so the set is not only bare templates.
    extras = []
    for index, row in enumerate(b.rows):
        if row["intent"] == "none" or index % 11 != 0:
            continue
        if row["text"].startswith(("please ", "can you ", "um ", "hey ")):
            continue
        extras.append(("please " + row["text"], row))
        if index % 22 == 0:
            extras.append(("can you " + row["text"], row))
        if index % 33 == 0:
            extras.append(("um " + row["text"], row))
    for text, row in extras:
        b.add(text, row["intent"], row["slots"], row.get("note"))

    rows = []
    per_intent: dict[str, int] = {}
    for source in b.rows:
        per_intent[source["intent"]] = per_intent.get(source["intent"], 0) + 1
        material = f"{source['intent']}|{source['text']}".encode()
        row = {
            "id": f"{source['intent']}-{per_intent[source['intent']]:04d}",
            "split": "test" if zlib.crc32(material) % 10 == 0 else "train",
            "text": source["text"],
            "intent": source["intent"],
            "slots": source["slots"],
        }
        if "note" in source:
            row["note"] = source["note"]
        rows.append(row)

    OUT.parent.mkdir(parents=True, exist_ok=True)
    with OUT.open("w", encoding="utf-8", newline="\n") as handle:
        for row in rows:
            handle.write(json.dumps(row, ensure_ascii=False) + "\n")

    counts: dict[str, int] = {}
    splits = {"train": 0, "test": 0}
    for row in rows:
        counts[row["intent"]] = counts.get(row["intent"], 0) + 1
        splits[row["split"]] += 1
    print(f"wrote {len(rows)} rows to {OUT.relative_to(ROOT)}")
    print(f"train {splits['train']}  test {splits['test']}")
    for intent in sorted(counts):
        print(f"  {intent:20} {counts[intent]}")


if __name__ == "__main__":
    main()
