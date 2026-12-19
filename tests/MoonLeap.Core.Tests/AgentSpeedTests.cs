using System.Runtime.CompilerServices;
using MoonLeap.Core.Agent;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Safety;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Tests;

public class AgentSpeedTests
{
    static UiElement El(int r, string role, string name, string? value = null, string? layer = null) =>
        new(r, role, name, value, 10 * r, 20 + r, 80, 24, true, false, false, "", $"{role}:{name}", 1) { Layer = layer };

    static UiSnapshot Snap(string title, params UiElement[] els) => new("notepad", title, 42, els, DateTimeOffset.UnixEpoch);

    static readonly UiSnapshot Editor = Snap("Untitled - Notepad", El(1, "document", "Text editor"), El(2, "menuitem", "File"), El(3, "button", "Save"));

    sealed class FakeActor(params UiSnapshot?[] screens) : IScreenActor
    {
        int next;
        public readonly List<AgentCommand> Ran = [];
        public readonly List<string> Events = [];
        public Func<AgentCommand, ActResult>? Behaviour;
        public Task<UiSnapshot?> PerceiveAsync(CancellationToken ct)
        {
            Events.Add("perceive");
            return Task.FromResult(screens[Math.Min(next++, screens.Length - 1)]);
        }
        public Task<ActResult> ExecuteAsync(AgentCommand command, UiSnapshot? snapshot, ActionOrigin origin, ActMode mode, CancellationToken ct)
        {
            Ran.Add(command);
            Events.Add("run " + CommandGrammar.Format(command));
            return Task.FromResult(Behaviour?.Invoke(command) ?? new ActResult(ActStatus.Done, "ok"));
        }
    }

    /// <summary>Streams each reply in small pieces; logs when each piece is handed out, and whether it was cancelled.</summary>
    sealed class StreamingBrain(FakeActor log, params string[] replies)
    {
        int next;
        public readonly List<BrainRequest> Requests = [];
        public bool Cancelled;
        public int AskCalls;

        public async IAsyncEnumerable<string> Stream(BrainRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            Requests.Add(request);
            var text = replies[Math.Min(next++, replies.Length - 1)];
            for (int i = 0; i < text.Length; i += 4)
            {
                if (ct.IsCancellationRequested) { Cancelled = true; yield break; }
                await Task.Delay(5, CancellationToken.None);
                var piece = text.Substring(i, Math.Min(4, text.Length - i));
                if (piece.Contains('\n')) lock (log.Events) log.Events.Add("piece-nl");
                yield return piece;
            }
        }

        public Task<BrainReply> Ask(BrainRequest request, CancellationToken ct)
        {
            AskCalls++;
            Requests.Add(request);
            return Task.FromResult(new BrainReply(replies[Math.Min(next++, replies.Length - 1)], 10, 5, TimeSpan.Zero, BrainProvider.Ollama, "m"));
        }
    }

    static readonly AgentLimits Limits = new(15, 40_000, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5), ActMode.Background);

    static Task<AgentRunResult> Run(FakeActor actor, StreamingBrain brain, AgentRunOptions? options = null, string goal = "save") =>
        AgentLoop.RunAsync(goal, actor, brain.Ask, (_, _) => Task.FromResult(true), null, Limits,
            options ?? new AgentRunOptions { Stream = brain.Stream }, default);

    [Fact]
    public async Task Streaming_runs_the_first_command_before_the_reply_is_finished()
    {
        var actor = new FakeActor(Editor);
        var brain = new StreamingBrain(actor, "click #3\npress ctrl+s\nscroll down 2\n", "done \"Saved\"");
        var result = await Run(actor, brain);
        Assert.True(result.Success);
        Assert.Equal([new ClickCommand(3), new PressCommand("ctrl+s"), new ScrollCommand("down", 2)], actor.Ran.Take(3));
        int firstRun = actor.Events.IndexOf("run click #3");
        int lastNewline = actor.Events.LastIndexOf("piece-nl");
        Assert.True(firstRun < lastNewline, string.Join(",", actor.Events)); // acted while the brain was still writing
        Assert.Equal(0, brain.AskCalls);
        Assert.Equal("click #3\npress ctrl+s\nscroll down 2\n", brain.Requests[1].Messages[^2].Content);
    }

    [Fact]
    public async Task A_stale_target_cancels_the_stream_and_keeps_only_the_consumed_text()
    {
        var actor = new FakeActor(Editor) { Behaviour = c => c is ClickCommand ? new(ActStatus.StaleTarget, "moved") : new(ActStatus.Done, "ok") };
        var brain = new StreamingBrain(actor, "click #2\npress enter\npress enter\npress enter\n", "done");
        var result = await Run(actor, brain);
        Assert.True(result.Success);
        Assert.DoesNotContain(actor.Ran, c => c is PressCommand);
        Assert.Equal("click #2\n", brain.Requests[1].Messages[^2].Content);
    }

    [Fact]
    public async Task A_new_window_after_an_action_ends_the_batch()
    {
        var other = Snap("Save as", El(1, "edit", "File name"), El(2, "button", "Save"));
        var actor = new FakeActor(Editor, other, other);
        var brain = new StreamingBrain(actor, "click #3\npress enter\n", "done \"ok\"");
        var result = await Run(actor, brain, new AgentRunOptions { Stream = brain.Stream, ProbeOutcome = true, Settle = TimeSpan.Zero });
        Assert.True(result.Success);
        Assert.Equal([new ClickCommand(3)], actor.Ran);
        Assert.Contains("a new window or page opened", brain.Requests[1].Messages[^1].Content + brain.Requests[1].Messages[1].Content);
    }

    [Fact]
    public async Task Same_first_line_to_the_same_screen_counts_as_stuck()
    {
        var actor = new FakeActor(Editor) { Behaviour = _ => new(ActStatus.Done, "ok") };
        var brain = new StreamingBrain(actor, "scroll down 1\n");
        var result = await Run(actor, brain);
        Assert.False(result.Success);
        Assert.Contains("Stuck", result.Summary);
        Assert.Single(actor.Ran); // the repeats never ran
    }

    [Fact]
    public async Task A_brain_that_cannot_stream_falls_back_to_ask()
    {
        var actor = new FakeActor(Editor);
        var brain = new StreamingBrain(actor, "press ctrl+s", "done \"Saved\"");
        static async IAsyncEnumerable<string> NoStream(BrainRequest r, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            throw new NotSupportedException("no SSE");
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }
        var result = await Run(actor, brain, new AgentRunOptions { Stream = NoStream });
        Assert.True(result.Success);
        Assert.Equal(2, brain.AskCalls);
    }

    [Fact]
    public async Task Timings_are_recorded_per_action_without_screen_text()
    {
        var actor = new FakeActor(Editor);
        var brain = new StreamingBrain(actor, "type #1 \"secret words\"\n", "done");
        var timings = new List<ActionTiming>();
        await Run(actor, brain, new AgentRunOptions { Stream = brain.Stream, Timings = timings.Add });
        var t = Assert.Single(timings, x => x.Kind == "type");
        Assert.True(t.Streamed);
        Assert.DoesNotContain("secret", t.ToJson());
        Assert.Contains("\"disp\":", t.ToJson());
    }

    [Fact]
    public async Task Done_claiming_a_result_the_screen_does_not_show_is_not_accepted()
    {
        var calc = Snap("Calculator", El(1, "text", "Display is 0"), El(2, "button", "Memory add"));
        var actor = new FakeActor(calc);
        var brain = new StreamingBrain(actor, "done \"12*7=84\"");
        var result = await AgentLoop.RunAsync("12 times 7", actor, brain.Ask, (_, _) => Task.FromResult(true), null, Limits, default);
        Assert.False(result.Success);
        Assert.Contains("does not show 84", brain.Requests[1].Messages[^1].Content);
    }

    [Fact]
    public void Done_result_check_finds_the_number_on_screen()
    {
        var calc = Snap("Calculator", El(1, "text", "Display is 84"));
        Assert.Null(AgentLoop.UnsupportedResult("12*7 = 84", calc));
        Assert.Equal("84", AgentLoop.UnsupportedResult("12*7=84", Snap("Calculator", El(1, "text", "Display is 0"))));
        Assert.Null(AgentLoop.UnsupportedResult("Saved", calc));
    }

    [Fact]
    public void Line_assembler_yields_complete_lines_and_drops_resent_chunks()
    {
        var a = new LineAssembler();
        Assert.Empty(a.Push("click "));
        Assert.Equal(["click #3"], a.Push("#3\npre"));
        Assert.Empty(a.Push("ss en"));
        Assert.Empty(a.Push("ss en")); // resent
        Assert.Equal(["press enter"], a.Push("ter\r\n"));
        Assert.Equal("click #3\npress enter\r\n", a.Consumed);
        a.Push("done");
        Assert.Equal("done", a.Flush());
    }

    [Fact]
    public void Outcome_lines_come_from_the_tree_diff()
    {
        var changed = Editor with { Elements = [El(1, "document", "Text editor", "hi"), El(2, "menuitem", "File"), El(3, "button", "Save")] };
        Assert.Equal(ScreenChange.NoChange, ActionOutcome.Classify(Editor, Editor));
        Assert.Equal(ScreenChange.Changed, ActionOutcome.Classify(Editor, changed));
        Assert.Equal(ScreenChange.NewWindow, ActionOutcome.Classify(Editor, Editor with { Title = "Save as" }));
        Assert.Equal("no visible change", ActionOutcome.Line(ScreenChange.NoChange));
        Assert.True(ActionOutcome.EndsBatch(ScreenChange.NewWindow));
        Assert.False(ActionOutcome.EndsBatch(ScreenChange.Changed));
    }

    [Fact]
    public void Takeover_ignores_our_own_tagged_input_and_small_moves()
    {
        var d = new TakeoverDetector();
        d.Arm();
        Assert.False(d.OnMouseMove(100, 100, 0));            // first move sets the baseline
        Assert.False(d.OnMouseMove(500, 500, TakeoverDetector.InputTag)); // our click moved the pointer: new baseline
        Assert.False(d.OnMouseMove(510, 510, 0));            // a small nudge from there
        Assert.True(d.OnMouseMove(600, 600, 0));             // a real move
        Assert.False(d.OnMouseButton(TakeoverDetector.InputTag));
        Assert.True(d.OnMouseButton(0));
        Assert.False(d.OnKey(0x11, true, 0));                // Ctrl (push-to-talk release) never counts
        Assert.False(d.OnKey(0x41, true, TakeoverDetector.InputTag));
        Assert.True(d.OnKey(0x42, true, 0));
        Assert.False(d.OnKey(0x42, true, 0));                // auto-repeat
        d.Suspend(true);
        Assert.False(d.OnKey(0x59, true, 0));                // answering a confirmation
        Assert.False(d.OnMouseButton(0));
        d.Disarm();
        d.Suspend(false);
        Assert.False(d.OnMouseButton(0));
    }

    static List<UiElement> BusyTree()
    {
        var list = new List<UiElement>();
        for (int i = 1; i <= 150; i++)
            list.Add(i switch
            {
                5 => El(i, "edit", "Search mail"),
                9 => El(i, "button", "OK", layer: "dialog"),
                77 => El(i, "button", "Compose message"),
                _ => El(i, i % 3 == 0 ? "text" : "listitem", $"Item number {i} from someone"),
            });
        return list;
    }

    [Fact]
    public void Goal_filter_keeps_dialog_focus_typing_and_matching_items_and_cuts_tokens()
    {
        var snap = Snap("Inbox", [.. BusyTree()]);
        var (kept, omitted) = TableFilter.Focus(snap.Elements, "compose a new message", keep: 40);
        Assert.Contains(kept, e => e.Name == "Compose message");
        Assert.Contains(kept, e => e.Name == "Search mail");
        Assert.Contains(kept, e => e.Layer == "dialog");
        Assert.True(omitted > 100);
        int full = TreeText.EstimateTokens(TreeText.Render(snap));
        int filtered = TreeText.EstimateTokens(TableFilter.Render(snap, "compose a new message", keep: 40));
        Assert.True(filtered * 100 / full < 30, $"{full} -> {filtered} tokens"); // measured: about 80% fewer on this tree
    }

    [Fact]
    public void Dialog_elements_are_listed_first_and_marked()
    {
        var raw = new List<UiElement>
        {
            new(0, "button", "Back", null, 0, 0, 40, 20, true, false, false, "", "button\"Back\"", 1),
            new(0, "button", "Delete", null, 100, 300, 40, 20, true, false, false, "", "button\"Delete\"", 2) { Layer = "dialog" },
        };
        var pruned = TreePruner.Prune(raw);
        Assert.Equal("Delete", pruned[0].Name);
        Assert.Equal(1, pruned[0].Ref);
        Assert.EndsWith("(in open dialog)", TreeText.Row(pruned[0]));
    }

    [Fact]
    public void Calculator_gets_a_hint_in_the_turn_and_other_apps_do_not()
    {
        var calc = AgentPrompt.BuildTurn("calculate 12 times 7", "table", [], app: "calculatorapp").Messages[^1].Content;
        var other = AgentPrompt.BuildTurn("calculate 12 times 7", "table", [], app: "notepad").Messages[^1].Content;
        Assert.Contains("Hint: this is a calculator", calc);
        Assert.DoesNotContain("Hint:", other);
    }
}
