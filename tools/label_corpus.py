#!/usr/bin/env python3
"""Hand-label the real voice recordings so a parser or model can be scored on what the recogniser actually heard.

    python3 tools/label_corpus.py label      # go through the unlabeled transcripts
    python3 tools/label_corpus.py coverage   # what the labeled set covers, and what still has to be recorded
    python3 tools/label_corpus.py status     # counts only

Input is %LOCALAPPDATA%\\MoonLeap\\corpus: a .txt next to each .wav holds what MoonLeap heard. The text is the INPUT that gets
scored; the label is what the speaker MEANT ("Open display cities." means Display Settings). Output is
data/commands/corpus_labeled.jsonl, the same shape as utterances.jsonl plus the wav name. It is a separate file on purpose:
utterances.jsonl is synthetic training data, and this one is the test set that must never be trained on.

The regex parse is shown as a suggestion. It is never saved as the label: you accept it with an explicit `y`, or type the label.
How often you accept is counted and reported, because a test that is mostly accepted suggestions is a copy of the regex.
"""

from __future__ import annotations

import argparse
import collections
import difflib
import json
import os
import re
import shlex
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT / "data" / "commands"
ON_WINDOWS = os.name == "nt"
# On Windows the folder is %LOCALAPPDATA%\\MoonLeap\\corpus; under WSL the same folder is reached through /mnt/c.
DEFAULT_CORPUS = (Path(os.environ["LOCALAPPDATA"]) if ON_WINDOWS and "LOCALAPPDATA" in os.environ else Path("/mnt/c/Users/user/AppData/Local")) / "MoonLeap" / "corpus"
EVAL_EXE = ROOT / "tools" / "MoonLeap.Eval" / "bin" / "Debug" / "net10.0" / "MoonLeap.Eval.exe"
BUILD = ["dotnet", "build", "tools\\MoonLeap.Eval", "--nologo", "-v", "q"] if ON_WINDOWS else ["cmd.exe", "/c", "dotnet build tools\\MoonLeap.Eval --nologo -v q"]

APP_VERBS = {"open", "close", "quit", "force close"}
WINDOW_VERBS = {"maximize", "minimize", "restore", "fullscreen", "shrink"}
DESKTOP_ACTIONS = {"go", "move", "open", "close"}
DESKTOP_WHERE = {"number", "new", "next", "previous", "current", "last", "other"}
INTENTS = {
    "app", "window", "desktop", "settings", "show_desktop", "web_search", "whatsapp_message", "whatsapp_call", "whatsapp_group",
    "whatsapp_compose", "whatsapp_search", "whatsapp_chat", "whatsapp_loose", "confirm", "none",
}
# Kept in step with the app's own groups (CommandCatalog): the rows a complete test set needs at least a few real recordings of.
EXPECTED = (
    [("app", f"verb={v}") for v in sorted(APP_VERBS)]
    + [("window", f"verb={v}") for v in sorted(WINDOW_VERBS)]
    + [("desktop", f"action={a}") for a in sorted(DESKTOP_ACTIONS)]
    + [("desktop", f"where={w}") for w in sorted(DESKTOP_WHERE)]
    + [(i, "") for i in ("settings", "show_desktop", "web_search", "whatsapp_message", "whatsapp_call", "whatsapp_group",
                         "whatsapp_compose", "whatsapp_search", "whatsapp_chat", "confirm", "none")]
)

HELP = """
  y                       accept the regex suggestion as the label (explicit; Enter alone does nothing)
  a                       accept Claude's proposed label (data/commands/corpus_proposed.json), if there is one; "(guess)" = check it
  open X | close X | quit X | force X        app command, X = the app MEANT
  set NAME | cset NAME    open / close a Windows settings page (NAME as in the list; `names TEXT` searches it)
  <intent> k=v k=v        any label, e.g.  window verb=maximize target=chrome   desktop action=go where=number number=2
                          settings name="Display Settings" close=true   web_search query="cats"   show_desktop
  c yes | c no            a spoken yes/no answer (scored apart from the intent parser)
  n [why]                 not a command
  m                       several commands in one take: left out of the single-intent score
  p                       split on sentences into separate items, each labeled on its own (the take becomes `multi`)
  p 4 9                   split after word 4 and word 9 instead
  s                       skip for now          u  undo the last label          q  save and quit          ?  this help
"""


def key_of(text: str) -> str:
    return re.sub(r"\s+", " ", re.sub(r"[^a-z0-9+#\s]", " ", text.lower().replace("'", ""))).strip()


def load_jsonl(path: Path) -> list[dict]:
    if not path.exists():
        return []
    return [json.loads(l) for l in path.read_text(encoding="utf-8").splitlines() if l.strip()]


def save_jsonl(path: Path, rows: list[dict]) -> None:
    path.write_text("".join(json.dumps(r, ensure_ascii=False) + "\n" for r in rows), encoding="utf-8")


def read_corpus(corpus: Path) -> tuple[dict[str, dict], int, int]:
    """Distinct transcripts: key -> {text, count, wavs}. Returns also the number of files and of empty files."""
    items: dict[str, dict] = {}
    files = empty = 0
    for txt in sorted(corpus.glob("*.txt")):
        files += 1
        text = txt.read_text(encoding="utf-8-sig").strip()
        if not key_of(text):
            empty += 1
            continue
        it = items.setdefault(key_of(text), {"text": text, "count": 0, "wavs": []})
        it["count"] += 1
        it["wavs"].append(txt.with_suffix(".wav").name)
    return items, files, empty


def suggest(texts: list[str]) -> dict[str, dict]:
    """The regex parser's reading of each text, from tools/MoonLeap.Eval --parse. Empty when it cannot be built."""
    work_in, work_out = DATA / "_suggest_in.jsonl", DATA / "_suggest_out.jsonl"
    try:
        subprocess.run(BUILD, cwd=ROOT, check=True, capture_output=True, stdin=subprocess.DEVNULL)
        work_in.write_text("".join(json.dumps({"text": t}) + "\n" for t in texts), encoding="utf-8")
        subprocess.run([str(EVAL_EXE), "--parse", str(_win(work_in)), str(_win(work_out))], cwd=ROOT, check=True, capture_output=True, stdin=subprocess.DEVNULL)
        return {key_of(r["text"]): {"intent": r["intent"], "slots": r["slots"]} for r in load_jsonl(work_out)}
    except (subprocess.CalledProcessError, FileNotFoundError, OSError) as e:
        print(f"(no regex suggestions: {e})")
        return {}
    finally:
        work_in.unlink(missing_ok=True)
        work_out.unlink(missing_ok=True)


def _win(p: Path) -> str:
    if ON_WINDOWS:
        return str(p)
    return subprocess.run(["wslpath", "-w", str(p)], capture_output=True, text=True, stdin=subprocess.DEVNULL).stdout.strip()


def settings_names() -> list[str]:
    f = DATA / "settings_names.json"
    return json.loads(f.read_text(encoding="utf-8")) if f.exists() else []


def describe(label: dict | None) -> str:
    if not label:
        return "(none)"
    slots = {k: v for k, v in label["slots"].items() if v not in (None, False, 0, "")}
    return f"{label['intent']} " + " ".join(f"{k}={v}" for k, v in slots.items())


def coerce(v: str):
    low = v.lower()
    if low == "true":
        return True
    if low == "false":
        return False
    if low in ("null", "none", ""):
        return None
    return int(v) if re.fullmatch(r"-?\d+", v) else v


def parse_label(line: str, names: list[str]) -> tuple[dict | None, str]:
    """(label, error). The label is {intent, slots}."""
    try:
        words = shlex.split(line)
    except ValueError as e:
        return None, str(e)
    if not words:
        return None, "empty"
    head, rest = words[0].lower(), words[1:]
    tail = " ".join(rest)

    def need_name(name: str) -> tuple[str | None, str]:
        exact = next((n for n in names if n.lower() == name.lower()), None)
        if exact or not names:
            return exact or name, ""
        close = difflib.get_close_matches(name, names, n=4, cutoff=0.5)
        return None, f"no settings page called \"{name}\"" + (f"; did you mean: {', '.join(close)}" if close else "; try `names TEXT`")

    if head in ("open", "close", "quit", "force") and rest:
        return {"intent": "app", "slots": {"verb": "force close" if head == "force" else head, "target": tail, "all": False, "then": None}}, ""
    if head in ("set", "cset") and rest:
        name, err = need_name(tail)
        return ({"intent": "settings", "slots": {"name": name, "close": head == "cset"}}, "") if name else (None, err)
    if head == "c" and tail in ("yes", "no"):
        return {"intent": "confirm", "slots": {"answer": tail}}, ""
    if head not in INTENTS:
        return None, f"unknown intent \"{head}\" (? for help)"

    slots: dict = {}
    for w in rest:
        if "=" not in w:
            return None, f"expected key=value, got \"{w}\""
        k, v = w.split("=", 1)
        slots[k] = coerce(v)
    if head == "app":
        slots = {"verb": None, "target": None, "all": False, "then": None} | slots
        if slots["verb"] not in APP_VERBS or not slots["target"]:
            return None, f"app needs verb in {sorted(APP_VERBS)} and a target"
    elif head == "window":
        slots = {"verb": None, "target": None} | slots
        if slots["verb"] not in WINDOW_VERBS:
            return None, f"window needs verb in {sorted(WINDOW_VERBS)} (target omitted = the window in front)"
    elif head == "desktop":
        slots = {"action": None, "where": None, "number": 0, "app": None} | slots
        if slots["action"] not in DESKTOP_ACTIONS or slots["where"] not in DESKTOP_WHERE:
            return None, f"desktop needs action in {sorted(DESKTOP_ACTIONS)} and where in {sorted(DESKTOP_WHERE)}"
        if slots["where"] == "number" and not slots["number"]:
            return None, "where=number needs number=N"
    elif head == "settings":
        slots = {"name": None, "close": False} | slots
        name, err = need_name(str(slots["name"] or ""))
        if not name:
            return None, err or "settings needs name=..."
        slots["name"] = name
    elif head == "confirm" and slots.get("answer") not in ("yes", "no"):
        return None, "confirm needs answer=yes or answer=no"
    return {"intent": head, "slots": slots}, ""


def sentence_parts(text: str, cuts: list[int]) -> list[str]:
    if cuts:
        w = text.split()
        edges = [0, *[c for c in sorted(set(cuts)) if 0 < c < len(w)], len(w)]
        return [" ".join(w[a:b]) for a, b in zip(edges, edges[1:])]
    return [p.strip() for p in re.split(r"(?<=[.?!])\s+", text) if key_of(p)]


def run_label(args) -> None:
    corpus = Path(args.corpus)
    out = Path(args.out)
    if not corpus.is_dir():
        sys.exit(f"corpus folder not found: {corpus}\nPass it with --corpus \"C:\\Users\\you\\AppData\\Local\\MoonLeap\\corpus\"")
    items, files, empty = read_corpus(corpus)
    labeled = load_jsonl(out)
    done = {r["key"] for r in labeled}
    queue = [(k, v) for k, v in items.items() if k not in done]
    print(f"{files} files, {empty} empty, {len(items)} distinct transcripts, {len(done)} labeled, {len(queue)} to go.  ? for help")
    if len(sys.argv) > 0 and not sys.stdin.isatty():
        print("(reading answers from a pipe)")
    if not queue:
        return
    sugg = suggest([v["text"] for _, v in queue])
    names = settings_names()
    proposed = json.loads((DATA / "corpus_proposed.json").read_text(encoding="utf-8")) if (DATA / "corpus_proposed.json").exists() else {}
    next_id = 1 + max([int(m.group(1)) for r in labeled if (m := re.match(r"rec-(\d+)", r["id"]))] or [0])
    history: list[list[dict]] = []
    skipped: list = []

    def add(rows: list[dict]) -> None:
        labeled.extend(rows)
        history.append(rows)
        save_jsonl(out, labeled)

    while queue:
        k, v = queue.pop(0)
        if any(r["key"] == k for r in labeled):
            continue  # a piece of a split take that was already labeled as a take of its own
        s = sugg.get(k)
        multi_hint = "   <- several sentences? try `p`" if len(sentence_parts(v["text"], [])) > 1 else ""
        print(f"\n[{len(labeled)} labeled, {len(queue) + 1} left]  x{v['count']}  {v['wavs'][0]}")
        print(f"  heard:   {v['text']}{multi_hint}")
        print(f"  regex:   {describe(s)}")
        prop = proposed.get(k)
        if prop:
            print(f"  claude:  {describe(prop['label'])}{'   (guess)' if prop['guess'] else ''}")
        while True:
            try:
                line = input("label> ").strip()
            except EOFError:
                line = "q"
            low = line.lower()
            if not line:
                continue
            if low == "?":
                print(HELP)
            elif low == "q":
                save_jsonl(out, labeled)
                print(f"saved {len(labeled)} labels to {out}")
                return
            elif low == "s":
                skipped.append((k, v))
                break
            elif low == "u":
                if history:
                    gone = history.pop()
                    for r in gone:
                        labeled.remove(r)
                    save_jsonl(out, labeled)
                    queue[:] = [q for q in queue if q[1].get("from") not in {r["id"] for r in gone}]  # pieces of an undone split
                    queue.insert(0, (k, v))
                    queue.insert(0, (gone[0]["key"], {"text": gone[0]["text"], "count": gone[0]["count"], "wavs": gone[0]["wavs"]}))
                    print("undone; that transcript comes back next")
                    break
                print("nothing to undo")
            elif low.startswith("names"):
                q = line[5:].strip().lower()
                print("\n".join(n for n in names if q in n.lower()) or "(none)")
            elif low == "m" or low.startswith("p"):
                if low == "m":
                    label, rows_extra = {"intent": "multi", "slots": {}}, []
                else:
                    cuts = [int(x) for x in line.split()[1:] if x.isdigit()]
                    parts = sentence_parts(v["text"], cuts)
                    if len(parts) < 2:
                        print("only one sentence; use `p 4 9` to cut after words, or `m`")
                        continue
                    label = {"intent": "multi", "slots": {"parts": len(parts)}}
                    rows_extra = [(key_of(p), {"text": p, "count": v["count"], "wavs": v["wavs"], "from": f"rec-{next_id:04d}"}) for p in parts]
                add([_row(next_id, k, v, label, s, False)])
                next_id += 1
                for part in reversed(rows_extra):
                    queue.insert(0, part)
                break
            else:
                accepted = low == "y"
                took_proposal = low == "a"
                if took_proposal:
                    if not prop:
                        print("no proposal for this one")
                        continue
                    label = prop["label"]
                elif accepted:
                    if not s:
                        print("no suggestion to accept")
                        continue
                    label = {"intent": s["intent"], "slots": s["slots"]}
                elif low.startswith("n") and (low == "n" or low.startswith("n ")):
                    label = {"intent": "none", "slots": {"reason": line[2:].strip() or "not a command"}}
                else:
                    label, err = parse_label(line, names)
                    if label is None:
                        print(f"  {err}")
                        continue
                row = _row(next_id, k, v, label, s, accepted)
                row["proposed"] = prop["label"] if prop else None
                row["accepted_proposal"] = took_proposal
                next_id += 1
                add([row])
                break
        if not queue and skipped:
            print(f"\n{len(skipped)} skipped; going through them again")
            queue, skipped = skipped, []
    save_jsonl(out, labeled)
    print(f"\nall done. saved {len(labeled)} labels to {out}")
    status(out)


def _row(n: int, k: str, v: dict, label: dict, s: dict | None, accepted: bool) -> dict:
    row = {
        "id": f"rec-{n:04d}", "split": "test", "source": "recording", "text": v["text"], "intent": label["intent"], "slots": label["slots"],
        "wav": v["wavs"][0], "wavs": v["wavs"], "count": v["count"], "key": k,
        "suggested": s, "accepted_suggestion": accepted,
    }
    if v.get("from"):
        row["from"] = v["from"]
    return row


def import_proposals(args) -> None:
    """Write every proposed label (data/commands/corpus_proposed.json) as a label, for when the proposals file has been reviewed by hand.
    Transcripts without a proposal stay unlabeled; labels already in the output file win."""
    out = Path(args.out)
    items, _, _ = read_corpus(Path(args.corpus))
    proposed = json.loads((DATA / "corpus_proposed.json").read_text(encoding="utf-8"))
    labeled = load_jsonl(out)
    have = {r["key"] for r in labeled}
    n = 1 + max([int(m.group(1)) for r in labeled if (m := re.match(r"rec-(\d+)", r["id"]))] or [0])
    for k, v in items.items():
        if k in have or k not in proposed:
            continue
        row = _row(n, k, v, proposed[k]["label"], None, False)
        row.update(proposed=proposed[k]["label"], accepted_proposal=True, reviewed="proposals file checked by hand", guess=proposed[k]["guess"])
        labeled.append(row)
        n += 1
    save_jsonl(out, labeled)
    print(f"{len(labeled)} labels in {out}; {len(items) - len({r['key'] for r in labeled})} transcripts still unlabeled")


def status(out: Path) -> None:
    rows = load_jsonl(out)
    if not rows:
        print("nothing labeled yet")
        return
    scored = [r for r in rows if r["intent"] not in ("multi", "confirm")]
    accepted = sum(r["accepted_suggestion"] for r in rows)
    print(f"{len(rows)} labeled ({sum(r['count'] for r in rows)} recordings); {len(scored)} single-intent rows go to the parser score; "
          f"{sum(r['intent'] == 'multi' for r in rows)} multi, {sum(r['intent'] == 'confirm' for r in rows)} confirm (scored apart)")
    rate = accepted / len(rows)
    print(f"regex suggestions accepted as is: {accepted}/{len(rows)} ({rate:.0%})"
          + ("   <- high: the test is mostly the regex's own answers, check the accepted rows" if rate > 0.9 and len(rows) > 20 else ""))
    took = sum(bool(r.get("accepted_proposal")) for r in rows)
    if took:
        print(f"Claude's proposals accepted as is: {took}/{len(rows)} ({took / len(rows):.0%}); the rest you typed or changed")


def coverage(out: Path) -> None:
    rows = load_jsonl(out)
    status(out)
    if not rows:
        return
    print(f"\n{'intent':<18}{'distinct':>9}{'recordings':>12}")
    by = collections.defaultdict(lambda: [0, 0])
    for r in rows:
        by[r["intent"]][0] += 1
        by[r["intent"]][1] += r["count"]
    for i, (d, c) in sorted(by.items(), key=lambda x: -x[1][0]):
        print(f"{i:<18}{d:>9}{c:>12}")

    def has(i: str, cond: str) -> int:
        n = 0
        for r in rows:
            if r["intent"] != i:
                continue
            if not cond or str(r["slots"].get(cond.split("=")[0])) == cond.split("=")[1]:
                n += 1
        return n

    print(f"\n{'needed':<30}{'real rows':>10}")
    gaps = []
    for i, cond in EXPECTED:
        n = has(i, cond)
        print(f"{(i + ' ' + cond).strip():<30}{n:>10}{'   <- record this' if n < 3 else ''}")
        if n < 3:
            gaps.append((i + " " + cond).strip())
    print(f"\n{len(gaps)} of {len(EXPECTED)} kinds have fewer than 3 real rows." if gaps else "\nevery kind has at least 3 real rows.")


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("command", choices=["label", "coverage", "status", "import-proposals"])
    ap.add_argument("--corpus", default=str(DEFAULT_CORPUS))
    ap.add_argument("--out", default=str(DATA / "corpus_labeled.jsonl"))
    args = ap.parse_args()
    if args.command == "label":
        run_label(args)
    elif args.command == "import-proposals":
        import_proposals(args)
    elif args.command == "coverage":
        coverage(Path(args.out))
    else:
        status(Path(args.out))


if __name__ == "__main__":
    sys.exit(main())
