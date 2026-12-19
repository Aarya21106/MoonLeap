using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace MoonLeap.Platform.Windows.Audio;

/// <summary>
/// Speaks short answers with the Windows voice (SAPI 5, ISpVoice), through raw COM and function pointers: no interop assembly, no
/// reflection, AOT-safe. One background thread owns the voice; a new answer cuts off the one still being spoken. Text is spoken as
/// plain text (never parsed as SAPI XML), capped at <see cref="MaxChars"/> characters.
/// </summary>
public static unsafe partial class SapiVoice
{
    /// <summary>Longer text is cut: an answer read aloud should be a sentence or three.</summary>
    public const int MaxChars = 600;

    // ISpVoice vtable: IUnknown (0-2), ISpNotifySource (3-9), ISpEventSource (10-12), then SetOutput 13 … Speak 20 … GetVolume 31,
    // WaitUntilDone 32.
    const int SlotGetStatus = 22, SlotSpeak = 20, SlotGetVolume = 31, SlotWaitUntilDone = 32;
    const uint SpfAsync = 1, SpfPurgeBeforeSpeak = 2, SpfIsNotXml = 0x10;
    const uint ClsctxAll = 0x17;
    static readonly Guid ClsidSpVoice = new("96749377-3391-11d2-9ee3-00c04f797396");
    static readonly Guid IidISpVoice = new("6c44df74-72b9-4992-a1ec-ef996e0422d4");

    static readonly BlockingCollection<Job> Jobs = new();
    static readonly Lock Gate = new();
    static Thread? worker;
    static nint liveVoice;      // the worker's voice (free-threaded), for IsSpeaking
    static int queued;          // jobs not yet handed to the voice
    static long lastSpokeAt;    // when the last Speak call was made (Stopwatch ticks)

    /// <summary>
    /// True while the voice is speaking or about to (a job queued, or Speak called a moment ago). For muting a microphone so MoonLeap
    /// does not hear itself.
    /// </summary>
    public static bool IsSpeaking
    {
        get
        {
            if (Volatile.Read(ref queued) > 0) return true;
            var voice = Volatile.Read(ref liveVoice);
            if (voice == 0) return false;
            if (System.Diagnostics.Stopwatch.GetElapsedTime(Interlocked.Read(ref lastSpokeAt)) < TimeSpan.FromMilliseconds(250)) return true;
            try
            {
                var status = stackalloc uint[16]; // SPVOICESTATUS is 52 bytes
                nint bookmark = 0;
                var get = (delegate* unmanaged[Stdcall]<nint, uint*, nint*, int>)(*(nint**)voice)[SlotGetStatus];
                int hr = get(voice, status, &bookmark);
                if (bookmark != 0) Marshal.FreeCoTaskMem(bookmark);
                return hr == 0 && (status[3] & 2) != 0; // dwRunningState & SPRS_IS_SPEAKING
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
        }
    }

    sealed record Job(string Text, TaskCompletionSource<int>? Done, int WaitMs);

    /// <summary>Speaks <paramref name="text"/> in the background, cutting off whatever is being said. Empty text just stops speaking.</summary>
    public static void Speak(string? text) => Enqueue(new Job(Clean(text), null, 0));

    /// <summary>Stops speaking.</summary>
    public static void Stop() => Enqueue(new Job("", null, 0));

    /// <summary>
    /// Speaks and waits until done (or <paramref name="timeout"/>); for one-shot command-line runs that exit afterwards. Returns the
    /// HRESULT of Speak (0 = S_OK), or a negative value if the voice could not be created.
    /// </summary>
    public static Task<int> SpeakAndWaitAsync(string? text, TimeSpan timeout)
    {
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(new Job(Clean(text), done, (int)Math.Clamp(timeout.TotalMilliseconds, 0, 120_000)));
        return done.Task;
    }

    static string Clean(string? text)
    {
        var t = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return t.Length <= MaxChars ? t : t[..MaxChars];
    }

    static void Enqueue(Job job)
    {
        lock (Gate)
        {
            if (worker is null)
            {
                worker = new Thread(Run) { IsBackground = true, Name = "MoonLeap voice" };
                worker.Start();
            }
        }
        Interlocked.Increment(ref queued);
        Jobs.Add(job);
    }

    static void Run()
    {
        CoInitializeEx(0, 0); // multithreaded: SAPI's voice is free-threaded and speaks asynchronously on its own thread
        nint voice = 0;
        int created = CoCreateInstance(in ClsidSpVoice, 0, ClsctxAll, in IidISpVoice, out voice);
        if (created == 0) Volatile.Write(ref liveVoice, voice);
        foreach (var job in Jobs.GetConsumingEnumerable())
        {
            Interlocked.Exchange(ref lastSpokeAt, System.Diagnostics.Stopwatch.GetTimestamp());
            Interlocked.Decrement(ref queued);
            if (created != 0 || voice == 0) { job.Done?.TrySetResult(created != 0 ? created : -1); continue; }
            try
            {
                var vtable = *(nint**)voice;
                var speak = (delegate* unmanaged[Stdcall]<nint, char*, uint, uint*, int>)vtable[SlotSpeak];
                int hr;
                fixed (char* p = job.Text) hr = speak(voice, p, SpfAsync | SpfPurgeBeforeSpeak | SpfIsNotXml, null);
                if (job.Done is { } done)
                {
                    if (hr == 0 && job.WaitMs > 0)
                    {
                        var wait = (delegate* unmanaged[Stdcall]<nint, uint, int>)vtable[SlotWaitUntilDone];
                        wait(voice, (uint)job.WaitMs);
                    }
                    done.TrySetResult(hr);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { job.Done?.TrySetResult(-2); }
        }
    }

    /// <summary>A self-check for the vtable layout: GetVolume (slot 31) succeeds and gives 0-100 on a real voice.</summary>
    public static int CheckVolume()
    {
        var result = -1;
        var t = new Thread(() =>
        {
            CoInitializeEx(0, 0);
            if (CoCreateInstance(in ClsidSpVoice, 0, ClsctxAll, in IidISpVoice, out var v) != 0 || v == 0) return;
            try
            {
                var vtable = *(nint**)v;
                ushort volume;
                var get = (delegate* unmanaged[Stdcall]<nint, ushort*, int>)vtable[SlotGetVolume];
                result = get(v, &volume) == 0 ? volume : -1;
            }
            finally { Marshal.Release(v); }
        });
        t.Start();
        t.Join();
        return result;
    }

    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint flags);
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);
}
