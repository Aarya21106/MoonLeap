using MoonLeap.Core.Audio;
using NAudio.Wave;

namespace MoonLeap.Platform.Windows.Audio;

/// <summary>Day-2 capture via winmm (16 kHz mono 16-bit, 30 ms buffers). To be replaced by WASAPI event capture.</summary>
public sealed class WaveInCapture : IAudioCapture
{
    private readonly WaveIn _waveIn;
    private readonly ManualResetEventSlim _stopped = new(true); // set whenever the device is closed, whoever closed it
    private readonly object _gate = new();
    private volatile bool _stopping;

    public WaveInCapture(int deviceNumber = 0)
    {
        _waveIn = new WaveIn
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(IAudioCapture.SampleRate, 16, 1),
            BufferMilliseconds = 30,
            NumberOfBuffers = 3,
        };
        _waveIn.DataAvailable += OnData;
        _waveIn.RecordingStopped += (_, _) => _stopped.Set();
    }

    public event Action<float[]>? SamplesAvailable;

    /// <summary>Opens the device. Does nothing if it is already recording; reopens it if it stopped by itself (unplugged, taken away).</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (!_stopped.IsSet && !_stopping) return;
            // A stop still in flight has to finish first, or winmm reports "already recording".
            if (!_stopped.Wait(TimeSpan.FromSeconds(1))) throw new InvalidOperationException("The microphone is still closing.");
            _stopping = false;
            _stopped.Reset();
            try { _waveIn.StartRecording(); }
            catch
            {
                _stopped.Set();
                throw;
            }
        }
    }

    /// <summary>Stops capture and waits until the last buffer has been delivered. Does nothing if it is not recording.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (_stopped.IsSet) return;
            _stopping = true;
            _waveIn.StopRecording();
            _stopped.Wait(TimeSpan.FromMilliseconds(500));
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        int count = e.BytesRecorded / 2;
        if (count == 0) return;
        var samples = new float[count];
        for (int i = 0; i < count; i++)
            samples[i] = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
        SamplesAvailable?.Invoke(samples);
    }

    public void Dispose() => _waveIn.Dispose();
}
