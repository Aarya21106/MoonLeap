using Daxon.Core.Audio;
using NAudio.Wave;

namespace Daxon.Platform.Windows.Audio;

/// <summary>Day-2 capture via winmm (16 kHz mono 16-bit, 30 ms buffers). To be replaced by WASAPI event capture.</summary>
public sealed class WaveInCapture : IAudioCapture
{
    private readonly WaveIn _waveIn;
    private readonly ManualResetEventSlim _stopped = new(true);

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

    public void Start()
    {
        _stopped.Reset();
        _waveIn.StartRecording();
    }

    /// <summary>Stops capture and waits until the last buffer has been delivered.</summary>
    public void Stop()
    {
        _waveIn.StopRecording();
        _stopped.Wait(TimeSpan.FromMilliseconds(500));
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
