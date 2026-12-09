using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using NAudio.Wave;
using NVorbis;
using PakForge.Views.Models;

namespace PakForge.Services;

public sealed class AudioService : IDisposable
{
    private readonly object _gate = new();
    private WaveOutEvent? _waveOut;
    private WaveFileReader? _reader;
    private MemoryStream? _stream;
    private float _volume = 0.85f;
    private bool _isLooping;
    private bool _isPaused;
    private bool _manualStop;

    public event Action? PlaybackEnded;

    public bool IsLoaded
    {
        get { lock (_gate) return _reader != null; }
    }

    public bool IsPlaying
    {
        get { lock (_gate) return _waveOut?.PlaybackState == PlaybackState.Playing; }
    }

    public bool IsLooping
    {
        get { lock (_gate) return _isLooping; }
        set { lock (_gate) _isLooping = value; }
    }

    public float Volume
    {
        get { lock (_gate) return _volume; }
        set
        {
            var clamped = Math.Clamp(value, 0f, 1f);
            lock (_gate)
            {
                _volume = clamped;
                if (_waveOut != null)
                    _waveOut.Volume = clamped;
            }
        }
    }

    public TimeSpan CurrentTime
    {
        get
        {
            lock (_gate)
            {
                try { return _reader?.CurrentTime ?? TimeSpan.Zero; }
                catch { return TimeSpan.Zero; }
            }
        }
    }

    public TimeSpan TotalTime
    {
        get
        {
            lock (_gate)
            {
                try { return _reader?.TotalTime ?? TimeSpan.Zero; }
                catch { return TimeSpan.Zero; }
            }
        }
    }

    public void LoadWav(byte[] wavBytes)
    {
        lock (_gate)
        {
            DisposePlayerUnsafe();
            if (wavBytes.Length <= 44) return;

            _stream = new MemoryStream(wavBytes, writable: false);
            _reader = new WaveFileReader(_stream);
            _waveOut = new WaveOutEvent { Volume = _volume };
            _waveOut.PlaybackStopped += OnWaveOutStopped;
            _waveOut.Init(_reader);
            _isPaused = false;
            _manualStop = false;
        }
    }

    public void Play()
    {
        lock (_gate)
        {
            if (_waveOut == null || _reader == null) return;
            if (!_isPaused && _reader.Position >= _reader.Length - 4)
                _reader.Position = 0;

            _manualStop = false;
            _isPaused = false;
            _waveOut.Play();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_waveOut?.PlaybackState == PlaybackState.Playing)
            {
                _isPaused = true;
                _waveOut.Pause();
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_waveOut == null || _reader == null) return;
            _manualStop = true;
            _isPaused = false;
            _waveOut.Stop();
            _reader.Position = 0;
        }
    }

    public void Seek(double normalized01)
    {
        lock (_gate)
        {
            if (_reader == null) return;
            var clamped = Math.Clamp(normalized01, 0.0, 1.0);
            var targetByte = (long)(_reader.Length * clamped);
            int align = Math.Max(1, _reader.WaveFormat.BlockAlign);
            targetByte = (targetByte / align) * align;
            _reader.Position = Math.Clamp(targetByte, 0, Math.Max(0, _reader.Length - align));
        }
    }

    private void OnWaveOutStopped(object? sender, StoppedEventArgs e)
    {
        bool shouldLoop = false;
        bool shouldNotifyEnd = false;

        lock (_gate)
        {
            if (_manualStop || _isPaused || _reader == null || _waveOut == null)
                return;

            if (_isLooping)
            {
                _reader.Position = 0;
                shouldLoop = true;
            }
            else
            {
                _reader.Position = 0;
                shouldNotifyEnd = true;
            }
        }

        if (shouldLoop)
        {
            lock (_gate) { _waveOut?.Play(); }
        }
        else if (shouldNotifyEnd)
        {
            PlaybackEnded?.Invoke();
        }
    }

    private void DisposePlayerUnsafe()
    {
        _manualStop = true;
        if (_waveOut != null)
        {
            _waveOut.PlaybackStopped -= OnWaveOutStopped;
            try { _waveOut.Stop(); } catch { }
            try { _waveOut.Dispose(); } catch { }
            _waveOut = null;
        }
        try { _reader?.Dispose(); } catch { }
        _reader = null;
        try { _stream?.Dispose(); } catch { }
        _stream = null;
    }

    public void Dispose()
    {
        lock (_gate) DisposePlayerUnsafe();
    }

    // ─── Static Decoding & Waveform Analysis ───

    public static bool EnsureDecoded(AudioTrackEntry track)
    {
        if (track.IsDecoded) return true;
        var wav = DecodeToWav(
            track.RawBytes,
            track.SourceFormat,
            out int sr,
            out int ch,
            out double dur,
            out var peaks,
            out var error);

        if (wav == null || wav.Length <= 44)
        {
            track.DecodeError = error ?? "Unsupported audio stream.";
            return false;
        }

        track.WavBytes = wav;
        track.SampleRate = sr;
        track.Channels = ch;
        track.DurationSeconds = dur;
        track.WaveformPeaks = peaks;
        track.DecodeError = null;
        return true;
    }

    public static byte[]? DecodeToWav(
        byte[] rawBytes,
        string sourceFormat,
        out int sampleRate,
        out int channels,
        out double durationSeconds,
        out float[] waveformPeaks,
        out string? error)
    {
        sampleRate = 0;
        channels = 0;
        durationSeconds = 0;
        waveformPeaks = [];
        error = null;

        if (rawBytes.Length == 0)
        {
            error = "Empty audio stream.";
            return null;
        }

        var ext = sourceFormat.TrimStart('.').ToLowerInvariant();
        byte[]? wavBytes = null;

        try
        {
            if (ext == "wav")
            {
                wavBytes = NormalizeWavToPcm16(rawBytes);
            }
            else if (ext == "ogg")
            {
                wavBytes = DecodeOggToWav(rawBytes);
            }
            else if (ext == "mp3")
            {
                wavBytes = DecodeMp3ToWav(rawBytes);
            }
        }
        catch
        {
            wavBytes = null;
        }

        // Wwise (.wem), UE5 (.binka, .rada, .opus), ADPCM WAV, or fallback -> vgmstream-cli
        if (wavBytes == null || wavBytes.Length <= 44)
        {
            wavBytes = DecodeWithVgmstream(rawBytes, string.IsNullOrEmpty(ext) ? "wem" : ext, out error);
        }

        if (wavBytes == null || wavBytes.Length <= 44)
        {
            error ??= $"Could not decode .{ext} audio stream.";
            return null;
        }

        try
        {
            using var ms = new MemoryStream(wavBytes, writable: false);
            using var reader = new WaveFileReader(ms);
            sampleRate = reader.WaveFormat.SampleRate;
            channels = reader.WaveFormat.Channels;
            durationSeconds = reader.TotalTime.TotalSeconds;
            waveformPeaks = ComputeWaveformPeaks(wavBytes, bucketCount: 220);
            return wavBytes;
        }
        catch (Exception ex)
        {
            error = $"Decoded WAV header error: {ex.Message}";
            return null;
        }
    }

    private static byte[]? NormalizeWavToPcm16(byte[] rawBytes)
    {
        using var ms = new MemoryStream(rawBytes, writable: false);
        using var reader = new WaveFileReader(ms);
        if (reader.WaveFormat.Encoding == WaveFormatEncoding.Pcm && reader.WaveFormat.BitsPerSample == 16)
            return rawBytes;

        using var pcmStream = WaveFormatConversionStream.CreatePcmStream(reader);
        using var outMs = new MemoryStream();
        WaveFileWriter.WriteWavFileToStream(outMs, pcmStream);
        return outMs.ToArray();
    }

    private static byte[] DecodeOggToWav(byte[] rawBytes)
    {
        using var inMs = new MemoryStream(rawBytes, writable: false);
        using var vorbis = new VorbisReader(inMs, closeOnDispose: false);
        var outFormat = new WaveFormat(vorbis.SampleRate, 16, vorbis.Channels);

        using var outMs = new MemoryStream();
        using (var writer = new WaveFileWriter(outMs, outFormat))
        {
            var floatBuf = new float[vorbis.SampleRate * vorbis.Channels / 4];
            var shortBuf = new short[floatBuf.Length];
            int read;
            while ((read = vorbis.ReadSamples(floatBuf, 0, floatBuf.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    float s = Math.Clamp(floatBuf[i], -1f, 1f);
                    shortBuf[i] = (short)(s * short.MaxValue);
                }
                writer.WriteSamples(shortBuf, 0, read);
            }
        }
        return outMs.ToArray();
    }

    private static byte[] DecodeMp3ToWav(byte[] rawBytes)
    {
        using var inMs = new MemoryStream(rawBytes, writable: false);
        using var mp3 = new Mp3FileReader(inMs);
        using var pcm = WaveFormatConversionStream.CreatePcmStream(mp3);
        using var outMs = new MemoryStream();
        WaveFileWriter.WriteWavFileToStream(outMs, pcm);
        return outMs.ToArray();
    }

    private static readonly object _vgmstreamExtractLock = new();
    private static string? _cachedVgmstreamCliPath;

    public static string? FindVgmstreamCliPath()
    {
        if (_cachedVgmstreamCliPath != null && File.Exists(_cachedVgmstreamCliPath))
            return _cachedVgmstreamCliPath;

        // Allow manual local override next to the executable if present
        string[] localOverrides =
        [
            Path.Combine(AppContext.BaseDirectory, "Tools", "vgmstream", "vgmstream-cli.exe"),
            Path.Combine(AppContext.BaseDirectory, "Resources", "Tools", "vgmstream", "vgmstream-cli.exe"),
            Path.Combine(AppContext.BaseDirectory, "vgmstream-cli.exe")
        ];

        foreach (var c in localOverrides)
        {
            if (File.Exists(c))
            {
                _cachedVgmstreamCliPath = c;
                return c;
            }
        }

        // Lazy-extract embedded vgmstream bundle into %AppData%\PakForge\Tools\vgmstream
        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PakForge", "Tools", "vgmstream");
        var appDataCli = Path.Combine(appDataDir, "vgmstream-cli.exe");

        var extracted = EnsureEmbeddedVgmstreamExtracted(appDataDir, appDataCli);
        if (extracted != null)
        {
            _cachedVgmstreamCliPath = extracted;
            return extracted;
        }

        if (File.Exists(appDataCli))
        {
            _cachedVgmstreamCliPath = appDataCli;
            return appDataCli;
        }

        return null;
    }

    private static string? EnsureEmbeddedVgmstreamExtracted(string targetDir, string cliPath)
    {
        const string resourceName = "PakForge.Resources.Tools.vgmstream.zip";
        var asm = typeof(AudioService).Assembly;
        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream == null)
            return null;

        var expectedStamp = stream.Length.ToString();
        var stampPath = Path.Combine(targetDir, ".bundle-size");

        // Fast path: already extracted and matches current embedded bundle
        if (File.Exists(cliPath) && File.Exists(stampPath))
        {
            try
            {
                if (File.ReadAllText(stampPath).Trim() == expectedStamp)
                    return cliPath;
            }
            catch { }
        }

        lock (_vgmstreamExtractLock)
        {
            if (File.Exists(cliPath) && File.Exists(stampPath))
            {
                try
                {
                    if (File.ReadAllText(stampPath).Trim() == expectedStamp)
                        return cliPath;
                }
                catch { }
            }

            try
            {
                Directory.CreateDirectory(targetDir);
                stream.Position = 0;
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                        continue;

                    var destPath = Path.Combine(targetDir, entry.Name);
                    entry.ExtractToFile(destPath, overwrite: true);
                }

                File.WriteAllText(stampPath, expectedStamp);
                return File.Exists(cliPath) ? cliPath : null;
            }
            catch
            {
                return File.Exists(cliPath) ? cliPath : null;
            }
        }
    }

    private static byte[]? DecodeWithVgmstream(byte[] rawBytes, string ext, out string? error)
    {
        error = null;
        var cliPath = FindVgmstreamCliPath();
        if (cliPath == null)
        {
            error = "vgmstream-cli.exe not found in Tools/vgmstream.";
            return null;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "PakForge_Audio");
        Directory.CreateDirectory(tempDir);
        var id = Guid.NewGuid().ToString("N");
        var inPath = Path.Combine(tempDir, $"{id}.{ext}");
        var outPath = Path.Combine(tempDir, $"{id}.wav");

        try
        {
            File.WriteAllBytes(inPath, rawBytes);
            var psi = new ProcessStartInfo
            {
                FileName = cliPath,
                Arguments = $"-o \"{outPath}\" \"{inPath}\"",
                WorkingDirectory = Path.GetDirectoryName(cliPath) ?? tempDir,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                error = "Failed to launch vgmstream-cli.";
                return null;
            }

            if (!proc.WaitForExit(15000))
            {
                try { proc.Kill(); } catch { }
                error = "vgmstream-cli timed out.";
                return null;
            }

            if (proc.ExitCode != 0 || !File.Exists(outPath))
            {
                var stderr = proc.StandardError.ReadToEnd().Trim();
                error = string.IsNullOrEmpty(stderr) ? $"vgmstream-cli failed (exit {proc.ExitCode})." : stderr;
                return null;
            }

            return File.ReadAllBytes(outPath);
        }
        catch (Exception ex)
        {
            error = $"vgmstream decode error: {ex.Message}";
            return null;
        }
        finally
        {
            try { if (File.Exists(inPath)) File.Delete(inPath); } catch { }
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
        }
    }

    public static float[] ComputeWaveformPeaks(byte[] wavBytes, int bucketCount = 220)
    {
        if (wavBytes.Length <= 44 || bucketCount <= 0)
            return [];

        try
        {
            using var ms = new MemoryStream(wavBytes, writable: false);
            using var reader = new WaveFileReader(ms);

            int bits = reader.WaveFormat.BitsPerSample;
            int bytesPerSample = Math.Max(1, bits / 8);
            bool isFloat = reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;
            long totalSamples = reader.Length / bytesPerSample;
            if (totalSamples <= 0) return [];

            var peaks = new float[bucketCount];
            var byteBuf = new byte[16384 * bytesPerSample];
            long sampleIndex = 0;
            float globalMax = 0.0001f;
            int bytesRead;

            while ((bytesRead = reader.Read(byteBuf, 0, byteBuf.Length)) > 0)
            {
                int sampleCount = bytesRead / bytesPerSample;
                for (int i = 0; i < sampleCount; i++)
                {
                    int off = i * bytesPerSample;
                    float abs;
                    if (isFloat && bytesPerSample == 4)
                    {
                        abs = MathF.Abs(BitConverter.ToSingle(byteBuf, off));
                    }
                    else if (bytesPerSample == 2)
                    {
                        short s = BitConverter.ToInt16(byteBuf, off);
                        abs = MathF.Abs(s / 32768f);
                    }
                    else if (bytesPerSample == 3)
                    {
                        int s24 = (byteBuf[off] | (byteBuf[off + 1] << 8) | ((sbyte)byteBuf[off + 2] << 16));
                        abs = MathF.Abs(s24 / 8388608f);
                    }
                    else if (bytesPerSample == 4)
                    {
                        int s32 = BitConverter.ToInt32(byteBuf, off);
                        abs = MathF.Abs(s32 / 2147483648f);
                    }
                    else
                    {
                        abs = MathF.Abs((byteBuf[off] - 128) / 128f);
                    }

                    int bucket = (int)Math.Min(bucketCount - 1, (sampleIndex * bucketCount) / totalSamples);
                    if (abs > peaks[bucket]) peaks[bucket] = abs;
                    if (abs > globalMax) globalMax = abs;
                    sampleIndex++;
                }
            }

            for (int i = 0; i < bucketCount; i++)
                peaks[i] = Math.Clamp(peaks[i] / globalMax, 0.03f, 1f);

            return peaks;
        }
        catch
        {
            return [];
        }
    }

    public static System.Collections.Generic.List<AudioTrackEntry> ExtractWwiseBankTracks(byte[] rawBytes, string extension)
    {
        var ext = extension.ToLowerInvariant();
        if (ext == ".pck")
            return ExtractWwisePckTracks(rawBytes);
        return ExtractWwiseBnkTracks(rawBytes);
    }

    private static System.Collections.Generic.List<AudioTrackEntry> ExtractWwiseBnkTracks(byte[] rawBytes)
    {
        var tracks = new System.Collections.Generic.List<AudioTrackEntry>();
        if (rawBytes.Length < 16) return tracks;

        var didxEntries = new System.Collections.Generic.List<(uint Id, uint Offset, uint Size)>();
        long dataOffset = -1;
        long dataLength = 0;

        using var ms = new MemoryStream(rawBytes, writable: false);
        using var br = new BinaryReader(ms);

        while (ms.Position + 8 <= ms.Length)
        {
            var tagBytes = br.ReadBytes(4);
            var tag = System.Text.Encoding.ASCII.GetString(tagBytes);
            uint chunkSize = br.ReadUInt32();
            long chunkStart = ms.Position;
            if (chunkStart + chunkSize > ms.Length) break;

            if (tag == "DIDX")
            {
                int count = (int)(chunkSize / 12);
                for (int i = 0; i < count; i++)
                {
                    uint id = br.ReadUInt32();
                    uint off = br.ReadUInt32();
                    uint size = br.ReadUInt32();
                    didxEntries.Add((id, off, size));
                }
            }
            else if (tag == "DATA")
            {
                dataOffset = chunkStart;
                dataLength = chunkSize;
            }

            ms.Position = chunkStart + chunkSize;
        }

        if (dataOffset < 0 || didxEntries.Count == 0)
            return tracks;

        foreach (var (id, off, size) in didxEntries)
        {
            long absStart = dataOffset + off;
            if (size == 0 || absStart < 0 || absStart + size > rawBytes.Length || off + size > dataLength)
                continue;

            var slice = new byte[size];
            Buffer.BlockCopy(rawBytes, (int)absStart, slice, 0, (int)size);
            tracks.Add(new AudioTrackEntry
            {
                Id = id.ToString(),
                Name = $"{id}.wem",
                SourceFormat = "WEM",
                RawBytes = slice
            });
        }

        return tracks;
    }

    private static System.Collections.Generic.List<AudioTrackEntry> ExtractWwisePckTracks(byte[] rawBytes)
    {
        var tracks = new System.Collections.Generic.List<AudioTrackEntry>();
        if (rawBytes.Length < 28) return tracks;

        using var ms = new MemoryStream(rawBytes, writable: false);
        using var br = new BinaryReader(ms);

        var magic = System.Text.Encoding.ASCII.GetString(br.ReadBytes(4));
        if (magic != "AKPK") return tracks;

        uint headerSize = br.ReadUInt32();
        uint endianFlag = br.ReadUInt32();
        if (endianFlag != 1) return tracks; // Little-endian PC/UE packages

        uint folderListSize = br.ReadUInt32();
        uint bankTableSize = br.ReadUInt32();
        uint soundTableSize = br.ReadUInt32();

        long afterHeaderTables = 8 + headerSize;
        if (afterHeaderTables > rawBytes.Length) return tracks;

        // Skip language/folder string table
        if (ms.Position + folderListSize > rawBytes.Length) return tracks;
        ms.Position += folderListSize;

        // Read embedded soundbanks (.bnk) and unpack any DIDX/DATA inside them
        long bankTableStart = ms.Position;
        if (bankTableSize >= 4 && bankTableStart + bankTableSize <= rawBytes.Length)
        {
            uint bankCount = br.ReadUInt32();
            for (uint i = 0; i < bankCount && ms.Position + 20 <= bankTableStart + bankTableSize; i++)
            {
                uint id = br.ReadUInt32();
                uint blockSize = Math.Max(1u, br.ReadUInt32());
                uint size = br.ReadUInt32();
                uint offsetBlock = br.ReadUInt32();
                _ = br.ReadUInt32(); // langId

                long absOffset = (long)offsetBlock * blockSize;
                if (size > 0 && absOffset >= 0 && absOffset + size <= rawBytes.Length)
                {
                    var bankSlice = new byte[size];
                    Buffer.BlockCopy(rawBytes, (int)absOffset, bankSlice, 0, (int)size);
                    tracks.AddRange(ExtractWwiseBnkTracks(bankSlice));
                }
            }
            ms.Position = bankTableStart + bankTableSize;
        }

        // Read loose embedded WEM streams in the sound table
        long soundTableStart = ms.Position;
        if (soundTableSize >= 4 && soundTableStart + soundTableSize <= rawBytes.Length)
        {
            uint soundCount = br.ReadUInt32();
            for (uint i = 0; i < soundCount && ms.Position + 20 <= soundTableStart + soundTableSize; i++)
            {
                uint id = br.ReadUInt32();
                uint blockSize = Math.Max(1u, br.ReadUInt32());
                uint size = br.ReadUInt32();
                uint offsetBlock = br.ReadUInt32();
                _ = br.ReadUInt32(); // langId

                long absOffset = (long)offsetBlock * blockSize;
                if (size > 0 && absOffset >= 0 && absOffset + size <= rawBytes.Length)
                {
                    var wemSlice = new byte[size];
                    Buffer.BlockCopy(rawBytes, (int)absOffset, wemSlice, 0, (int)size);
                    tracks.Add(new AudioTrackEntry
                    {
                        Id = id.ToString(),
                        Name = $"{id}.wem",
                        SourceFormat = "WEM",
                        RawBytes = wemSlice
                    });
                }
            }
        }

        return tracks;
    }
}
