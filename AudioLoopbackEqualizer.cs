using System.Numerics;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace BatteryGlass;

internal sealed class AudioLoopbackEqualizer : IDisposable
{
    private const int FftSize = 1024;
    private const int BandCount = 5;
    private static readonly (float Min, float Max)[] FrequencyBands =
    [
        (30, 180),
        (180, 500),
        (500, 2000),
        (2000, 6000),
        (6000, 16000)
    ];

    private readonly object _sync = new();
    private readonly Complex[] _fftBuffer = new Complex[FftSize];
    private readonly float[] _windowSamples = new float[FftSize];
    private readonly float[] _levels = new float[BandCount];
    private readonly double[] _bandEnergy = new double[BandCount];
    private readonly int[] _bandBinCounts = new int[BandCount];
    private WasapiLoopbackCapture? _capture;
    private BufferedWaveProvider? _waveBuffer;
    private ISampleProvider? _sampleProvider;
    private float[] _sampleBuffer = [];
    private int _windowSampleCount;
    private bool _isCapturing;
    private Exception? _failure;

    public bool IsCapturing
    {
        get
        {
            lock (_sync)
                return _isCapturing;
        }
    }

    public Exception? Failure
    {
        get
        {
            lock (_sync)
                return _failure;
        }
    }

    public void Start()
    {
        Stop();
        var capture = new WasapiLoopbackCapture();
        try
        {
            var waveFormat = capture.WaveFormat.AsStandardWaveFormat();
            if (waveFormat.Encoding is not (WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat))
                throw new NotSupportedException($"Неподдерживаемый формат системного звука: {capture.WaveFormat}.");

            var waveBuffer = new BufferedWaveProvider(waveFormat)
            {
                BufferDuration = TimeSpan.FromMilliseconds(200),
                DiscardOnBufferOverflow = true,
                ReadFully = false
            };
            var sampleProvider = waveBuffer.ToSampleProvider();
            var sampleCapacity = (waveFormat.SampleRate * waveFormat.Channels / 4) + waveFormat.Channels;

            lock (_sync)
            {
                _capture = capture;
                _waveBuffer = waveBuffer;
                _sampleProvider = sampleProvider;
                _sampleBuffer = new float[sampleCapacity];
                _windowSampleCount = 0;
                _failure = null;
                Array.Clear(_levels);
                _isCapturing = true;
            }

            capture.DataAvailable += OnDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;
            capture.StartRecording();
        }
        catch
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.RecordingStopped -= OnRecordingStopped;
            lock (_sync)
            {
                if (ReferenceEquals(_capture, capture))
                    ClearCaptureState();
            }
            capture.Dispose();
            throw;
        }
    }

    public float[] GetLevels()
    {
        lock (_sync)
            return (float[])_levels.Clone();
    }

    public void Stop()
    {
        WasapiLoopbackCapture? capture;
        bool wasCapturing;
        lock (_sync)
        {
            capture = _capture;
            wasCapturing = _isCapturing;
            if (capture is null)
            {
                Array.Clear(_levels);
                return;
            }

            ClearCaptureState();
        }

        capture.DataAvailable -= OnDataAvailable;
        capture.RecordingStopped -= OnRecordingStopped;
        try
        {
            if (wasCapturing)
                capture.StopRecording();
        }
        finally
        {
            capture.Dispose();
        }
    }

    public void Dispose() => Stop();

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        lock (_sync)
        {
            if (!_isCapturing ||
                !ReferenceEquals(sender, _capture) ||
                _waveBuffer is null ||
                _sampleProvider is null ||
                e.BytesRecorded == 0)
            {
                return;
            }

            _waveBuffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
            var sampleCount = _sampleProvider.Read(_sampleBuffer, 0, _sampleBuffer.Length);
            var channels = _waveBuffer.WaveFormat.Channels;
            for (var index = 0; index + channels <= sampleCount; index += channels)
            {
                var monoSample = 0f;
                for (var channel = 0; channel < channels; channel++)
                    monoSample += _sampleBuffer[index + channel];

                ProcessSample(monoSample / channels, _waveBuffer.WaveFormat.SampleRate);
            }
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_sync)
        {
            if (!ReferenceEquals(sender, _capture))
                return;

            _isCapturing = false;
            _failure = e.Exception ?? new InvalidOperationException("Захват системного звука неожиданно остановился.");
        }
    }

    private void ProcessSample(float sample, int sampleRate)
    {
        _windowSamples[_windowSampleCount++] = sample;
        if (_windowSampleCount < FftSize)
            return;

        for (var index = 0; index < FftSize; index++)
        {
            var hannWindow = 0.5 - 0.5 * Math.Cos(2 * Math.PI * index / (FftSize - 1));
            _fftBuffer[index] = new Complex(_windowSamples[index] * hannWindow, 0);
        }

        Transform();
        UpdateBandLevels(sampleRate);
        _windowSampleCount = 0;
    }

    private void UpdateBandLevels(int sampleRate)
    {
        Array.Clear(_bandEnergy);
        Array.Clear(_bandBinCounts);
        var nyquist = sampleRate / 2d;

        for (var bin = 1; bin < FftSize / 2; bin++)
        {
            var frequency = bin * sampleRate / (double)FftSize;
            for (var band = 0; band < BandCount; band++)
            {
                var (min, max) = FrequencyBands[band];
                if (frequency < min || frequency >= Math.Min(max, nyquist))
                    continue;

                var magnitude = _fftBuffer[bin].Magnitude * (2d / FftSize);
                _bandEnergy[band] += magnitude * magnitude;
                _bandBinCounts[band]++;
                break;
            }
        }

        for (var band = 0; band < BandCount; band++)
        {
            var rms = _bandBinCounts[band] == 0
                ? 0
                : Math.Sqrt(_bandEnergy[band] / _bandBinCounts[band]);
            var target = (float)Math.Clamp(rms * 14, 0, 1);
            if (target < 0.015f)
                target = 0;

            var smoothing = target > _levels[band] ? 0.58f : 0.2f;
            _levels[band] += (target - _levels[band]) * smoothing;
        }
    }

    private void Transform()
    {
        var j = 0;
        for (var i = 1; i < FftSize; i++)
        {
            var bit = FftSize >> 1;
            while ((j & bit) != 0)
            {
                j ^= bit;
                bit >>= 1;
            }
            j ^= bit;
            if (i < j)
                (_fftBuffer[i], _fftBuffer[j]) = (_fftBuffer[j], _fftBuffer[i]);
        }

        for (var length = 2; length <= FftSize; length <<= 1)
        {
            var angle = -2 * Math.PI / length;
            var root = new Complex(Math.Cos(angle), Math.Sin(angle));
            for (var start = 0; start < FftSize; start += length)
            {
                var factor = Complex.One;
                var halfLength = length / 2;
                for (var offset = 0; offset < halfLength; offset++)
                {
                    var even = _fftBuffer[start + offset];
                    var odd = _fftBuffer[start + offset + halfLength] * factor;
                    _fftBuffer[start + offset] = even + odd;
                    _fftBuffer[start + offset + halfLength] = even - odd;
                    factor *= root;
                }
            }
        }
    }

    private void ClearCaptureState()
    {
        _capture = null;
        _waveBuffer = null;
        _sampleProvider = null;
        _sampleBuffer = [];
        _windowSampleCount = 0;
        _isCapturing = false;
        Array.Clear(_levels);
    }
}
