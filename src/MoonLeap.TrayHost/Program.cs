using System.Diagnostics;
using System.Threading.Channels;
using MoonLeap.Core.Apps;
using MoonLeap.Core.Audio;
using MoonLeap.Core.Input;
using MoonLeap.Core.Models;
using MoonLeap.Core.Nlu;
using MoonLeap.Core.Settings;
using MoonLeap.Core.Ui;
using MoonLeap.Platform.Windows.Apps;
using MoonLeap.Platform.Windows.Audio;
using MoonLeap.Platform.Windows.Desktops;
using MoonLeap.Platform.Windows.Files;
using MoonLeap.Platform.Windows.Input;
using MoonLeap.Platform.Windows.Settings;
using MoonLeap.Platform.Windows.Ui;
using MoonLeap.Speech;
using MoonLeap.TrayHost;

// Usage: MoonLeap.TrayHost                      push-to-talk (Ctrl+Win)
//        MoonLeap.TrayHost --say "open chrome"  run a typed command; add --dry to only show what would happen
//        MoonLeap.TrayHost --agent "calculate 12 times 7" [--dry] [--app calculator]  one agent task on the window in front
//        MoonLeap.TrayHost --ask "say hi"     ask a brain (Settings > Brains); --local / --cloud force one
//        MoonLeap.TrayHost --import-contacts contacts.vcf [--country 91]  add phone contacts for WhatsApp
ParentConsole.Attach(); // before any Console.WriteLine: the host has no console window of its own
var dry = args.Contains("--dry");
if (await ElevatedHelper.RunIfHelperAsync(args) is { } helperExit) { Environment.Exit(helperExit); return; } // the one-shot administrator copy
if (args.Contains("--explorer")) // what File Explorer reports for the folder in front and the selection (read only)
{
    foreach (var line in FileCommands.Describe()) Console.WriteLine(line);
    return;
}
// Shows the Moon companion's states and flights, then checks it never took the focus and lets clicks through.
if (args.Contains("--companion-demo")) { await MoonLeap.Platform.Windows.Ui.CompanionDemo.RunAsync(args); return; }
// Runs the "Hey Moon" spotter over a WAV file and prints what it detects (see WakeTest.cs).
if (args.Contains("--wake-test")) { Environment.ExitCode = await WakeTest.RunAsync(args); return; }

// Read-only check: which WhatsApp Web tabs MoonLeap can see in Chrome (nothing is focused or clicked).
if (args.Contains("--whatsapp-tabs"))
{
    var names = MoonLeap.Platform.Windows.Apps.WhatsAppWeb.OpenTabNames();
    Console.WriteLine(names.Count == 0 ? "No WhatsApp Web tab is open in Chrome." : $"{names.Count} WhatsApp Web tab(s): " + string.Join(" | ", names));
    return;
}
if (args.Contains("--list-running"))
{
    foreach (var a in RunningApps.Snapshot(ProcessMap.Load(), AppCatalog.LoadCached().Apps, includeBackground: true)) Console.WriteLine($"{a.Id,-24} {a.DisplayName}");
    return;
}
// Read-only: the window in front (after --delay N seconds, default 3, to switch to it) or --hwnd H, as the agent will read it.
if (args.Contains("--uia-dump"))
{
    static string? After(string[] a, string flag) => Array.IndexOf(a, flag) is var i && i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    var target = long.TryParse(After(args, "--hwnd"), out var h) ? (nint)h : 0;
    if (target == 0) Thread.Sleep(TimeSpan.FromSeconds(double.TryParse(After(args, "--delay"), out var d) ? d : 3));
    var snap = target == 0 ? MoonLeap.Platform.Windows.Automation.UiaSnapshotReader.CaptureForeground()
        : MoonLeap.Platform.Windows.Automation.UiaSnapshotReader.Capture(target, MoonLeap.Core.Agent.UiSnapshot.MaxElements);
    if (snap is null) { Console.WriteLine("UI Automation could not read that window."); return; }
    var text = MoonLeap.Core.Agent.TreeText.Render(snap, withBounds: true);
    var info = MoonLeap.Platform.Windows.Automation.UiaSnapshotReader.LastCapture;
    Console.Write(text);
    Console.WriteLine($"{snap.Elements.Count} elements (of {info?.RawCount} raw) in {info?.Milliseconds:F0} ms, ~{MoonLeap.Core.Agent.TreeText.EstimateTokens(MoonLeap.Core.Agent.TreeText.Render(snap))} tokens"
        + (info?.ChromeNudged == true ? ", Chrome accessibility woken" : "")
        + (MoonLeap.Platform.Windows.Automation.UiaSnapshotReader.SelfCheck((nint)snap.WindowHandle) ? "" : ", SLOT CHECK FAILED"));
    return;
}
var importIndex = Array.IndexOf(args, "--import-contacts");
if (importIndex >= 0)
{
    if (importIndex + 1 >= args.Length || !File.Exists(args[importIndex + 1])) { Console.WriteLine("Usage: MoonLeap.TrayHost --import-contacts <file.vcf> [--country 91]"); return; }
    var cIndex = Array.IndexOf(args, "--country");
    var (added, skipped) = MoonLeap.Platform.Windows.Apps.ContactStore.ImportVcf(args[importIndex + 1], cIndex >= 0 && cIndex + 1 < args.Length ? args[cIndex + 1] : "91");
    Console.WriteLine($"Imported {added} contacts ({skipped} skipped: already saved or no usable number) into {MoonLeap.Platform.Windows.Apps.ContactStore.FilePath}");
    return;
}
// One question to a brain (Settings > Brains): prints which brain answered, local or cloud, the time and the tokens.
// Agent command lines run once against the window in front after 3 s: --act "press ctrl+t" --act "type \"hi\"" [--expect chrome] [--background].
if (args.Contains("--act")) { Environment.ExitCode = await ActCli.RunAsync(args); return; }
var askIndex = Array.IndexOf(args, "--ask");
if (askIndex >= 0) { Environment.ExitCode = await BrainDesk.RunCliAsync(askIndex + 1 < args.Length ? args[askIndex + 1] : null, args); return; }
// One agent task on the window in front (Phase 7): --agent "goal" [--dry|--drive|--background] [--local|--cloud] [--app name].
var agentIndex = Array.IndexOf(args, "--agent");
if (agentIndex >= 0)
{
    using var agentHost = await MoonLeapHost.CreateAsync(dry, agentIndex + 1 < args.Length ? args[agentIndex + 1] : "");
    Environment.ExitCode = await agentHost.RunAgentCliAsync(args);
    return;
}
var sayIndex = Array.IndexOf(args, "--say");
string? typed = sayIndex >= 0 && sayIndex + 1 < args.Length ? args[sayIndex + 1] : null;

// One push-to-talk host per user: a second copy would install a second Ctrl+Win hook. Starting MoonLeap again (the Start menu
// shortcut, a sign-in launch) opens the settings window instead. Typed commands (--say) and the other flags skip this.
Mutex? singleInstance = null;
if (typed is null)
{
    singleInstance = new Mutex(true, @"Local\MoonLeap.TrayHost.SingleInstance", out var firstInstance);
    if (!firstInstance)
    {
        singleInstance.Dispose();
        SettingsApp.Open();
        return;
    }
}
using var singleInstanceLease = singleInstance; // held until the host exits


// Everything else lives in MoonLeapHost (Host.cs and its Host.*.cs parts), split by stage: Hear, Route, Apps, Desktops, Files,
// WhatsApp, Ask. Disposed before the single-instance lease above, as before.
foreach (var path in LegacyDataMigration.MigrateFromDaxon()) Console.WriteLine($"Moved from the old Daxon folder: {path}");
using var host = await MoonLeapHost.CreateAsync(dry, typed);
if (typed is not null)
{
    await host.RunTypedAsync();
    return;
}
await host.RunPushToTalkAsync();
