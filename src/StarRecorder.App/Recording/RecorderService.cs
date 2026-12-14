using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ScreenRecorderLib;
using StarRecorder.App.Settings;

namespace StarRecorder.App.Recording;

public enum RecordingState
{
    Idle,
    Recording,
    Paused,
    Finishing,
    Error
}

public sealed record DisplayDevice(
    int Index,
    string Name,
    string DeviceName);

public sealed record CameraDevice(
    string Name,
    string DeviceName);

public sealed class RecordingStatusChangedEventArgs : EventArgs
{
    public RecordingState State { get; }

    public RecordingStatusChangedEventArgs(RecordingState state)
    {
        State = state;
    }
}

public sealed class RecordingFinishedEventArgs : EventArgs
{
    public string FilePath { get; }

    public RecordingFinishedEventArgs(string filePath)
    {
        FilePath = filePath;
    }
}

public sealed class RecordingErrorEventArgs : EventArgs
{
    public string Message { get; }
    public bool IsFatal { get; }

    public RecordingErrorEventArgs(string message, bool isFatal)
    {
        Message = message;
        IsFatal = isFatal;
    }
}

public sealed class RecorderService : IDisposable
{
    private readonly object _sync = new();
    private readonly Stopwatch _stopwatch = new();

    private Recorder? _recorder;
    private EventHandler<RecordingCompleteEventArgs>? _completedHandler;
    private EventHandler<RecordingFailedEventArgs>? _failedHandler;
    private EventHandler<RecordingStatusEventArgs>? _statusHandler;

    private List<object> _ownedResources = new();
    private AppSettings? _currentSettings;
    private string? _currentOutputPath;

    private bool _hardwareEncodingAttempt;
    private bool _softwareRetryDone;
    private bool _disposed;
    private int _generation;
    private const int SaveTimeoutSeconds = 20;

    private RecordingState _state = RecordingState.Idle;

    public event EventHandler<RecordingStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<RecordingFinishedEventArgs>? Finished;
    public event EventHandler<RecordingErrorEventArgs>? ErrorOccurred;

    public RecordingState State
    {
        get
        {
            lock (_sync)
            {
                return _state;
            }
        }
    }

    public TimeSpan Elapsed
    {
        get
        {
            lock (_sync)
            {
                return _stopwatch.Elapsed;
            }
        }
    }

    public IReadOnlyList<DisplayDevice> GetDisplays()
    {
        try
        {
            return Recorder.GetDisplays()
                .Select((display, index) => new DisplayDevice(
                    index,
                    display.FriendlyName,
                    display.DeviceName))
                .ToList();
        }
        catch (Exception ex)
        {
            RaiseError("Could not read monitors: " + ex.Message, false);
            return Array.Empty<DisplayDevice>();
        }
    }

    public IReadOnlyList<CameraDevice> GetCameras()
    {
        try
        {
            return Recorder.GetSystemVideoCaptureDevices()
                .Select(camera => new CameraDevice(
                    camera.FriendlyName,
                    camera.DeviceName))
                .ToList();
        }
        catch (Exception ex)
        {
            RaiseError("Could not read cameras: " + ex.Message, false);
            return Array.Empty<CameraDevice>();
        }
    }

    public void Start(AppSettings settings)
    {
        if (_disposed)
        {
            return;
        }

        RecordingState state = State;

        if (state != RecordingState.Idle && state != RecordingState.Error)
        {
            return;
        }

        AppSettings snapshot = CloneSettings(settings);
        snapshot.EnsureValid();

        lock (_sync)
        {
            _softwareRetryDone = false;
        }

        SetState(RecordingState.Finishing);
        StartAttempt(snapshot, true);
    }

    public void Stop()
    {
        Recorder? foundRecorder;

        lock (_sync)
        {
            foundRecorder = _recorder;

            if (foundRecorder is null ||
                _state == RecordingState.Idle ||
                _state == RecordingState.Error)
            {
                return;
            }
        }

        Recorder currentRecorder = foundRecorder;
        SetState(RecordingState.Finishing);

        _ = Task.Run(() =>
        {
            try
            {
                currentRecorder.Stop();
            }
            catch (Exception ex)
            {
                RaiseError("Could not stop recording cleanly: " + ex.Message, true);
                InvalidateGeneration();
                CleanupRecorder(false);
                SetState(RecordingState.Error);
            }
        });
    }

    public void Pause()
    {
        Recorder? foundRecorder;

        lock (_sync)
        {
            foundRecorder = _recorder;

            if (foundRecorder is null || _state != RecordingState.Recording)
            {
                return;
            }
        }

        Recorder currentRecorder = foundRecorder;

        _ = Task.Run(() =>
        {
            try
            {
                currentRecorder.Pause();

                lock (_sync)
                {
                    _stopwatch.Stop();
                }

                SetState(RecordingState.Paused);
            }
            catch (Exception ex)
            {
                RaiseError("Could not pause recording: " + ex.Message, true);
                InvalidateGeneration();
                CleanupRecorder(false);
                SetState(RecordingState.Error);
            }
        });
    }

    public void Resume()
    {
        Recorder? foundRecorder;

        lock (_sync)
        {
            foundRecorder = _recorder;

            if (foundRecorder is null || _state != RecordingState.Paused)
            {
                return;
            }
        }

        Recorder currentRecorder = foundRecorder;

        _ = Task.Run(() =>
        {
            try
            {
                currentRecorder.Resume();

                lock (_sync)
                {
                    _stopwatch.Start();
                }

                SetState(RecordingState.Recording);
            }
            catch (Exception ex)
            {
                RaiseError("Could not resume recording: " + ex.Message, true);
                InvalidateGeneration();
                CleanupRecorder(false);
                SetState(RecordingState.Error);
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_sync)
        {
            _disposed = true;
            _generation++;
        }

        CleanupRecorder(true);
    }

    private void StartAttempt(AppSettings settings, bool useHardware)
    {
        int generation = NewGeneration();

        if (generation < 0)
        {
            return;
        }

        try
        {
            string outputPath = CreateOutputPath(settings.OutputFolder);
            StartAttemptCore(settings, outputPath, useHardware, generation);
        }
        catch (Exception ex)
        {
            HandleStartException(generation, useHardware, ex, settings, null);
        }
    }

    private void StartAttempt(AppSettings settings, string outputPath, bool useHardware)
    {
        int generation = NewGeneration();

        if (generation < 0)
        {
            return;
        }

        try
        {
            StartAttemptCore(settings, outputPath, useHardware, generation);
        }
        catch (Exception ex)
        {
            HandleStartException(generation, useHardware, ex, settings, outputPath);
        }
    }

    private void StartAttemptCore(
        AppSettings settings,
        string outputPath,
        bool useHardware,
        int generation)
    {
        if (!IsCurrent(generation))
        {
            return;
        }

        List<object> ownedResources = new();
        RecorderOptions options = BuildOptions(settings, ownedResources, useHardware);
        Recorder recorder = Recorder.CreateRecorder(options);

        if (!IsCurrent(generation))
        {
            DisposeRecorderObject(recorder);
            DisposeResources(ownedResources);
            return;
        }

        CleanupRecorder(true);

        lock (_sync)
        {
            _recorder = recorder;
            _ownedResources = ownedResources;
            _currentSettings = settings;
            _currentOutputPath = outputPath;
            _hardwareEncodingAttempt = useHardware;
            _stopwatch.Reset();
            _stopwatch.Start();
            _state = RecordingState.Recording;
        }

        AttachHandlers(recorder, generation);
        RaiseStatus(RecordingState.Recording);

        try
        {
            recorder.Record(outputPath);
        }
        catch (Exception ex)
        {
            HandleStartException(generation, useHardware, ex, settings, outputPath);
        }
    }

    private RecorderOptions BuildOptions(
        AppSettings settings,
        List<object> ownedResources,
        bool useHardware)
    {
        EnsureOutputFolder(settings.OutputFolder);

        double baseWidth = 1920;
        double baseHeight = 1080;

        RecordingSourceBase displaySource;
        List<RecordableDisplay> displays = Recorder.GetDisplays();

        if (displays.Count > 0)
        {
            int monitorIndex = settings.MonitorIndex;

            if (monitorIndex < 0 || monitorIndex >= displays.Count)
            {
                monitorIndex = 0;
            }

            RecordableDisplay selectedDisplay = displays[monitorIndex];

            DisplayRecordingSource source = new(selectedDisplay.DeviceName)
            {
                RecorderApi = RecorderApi.DesktopDuplication,
                IsCursorCaptureEnabled = settings.ShowMouseCursor,
                IsBorderRequired = false,
                IsVideoFramePreviewEnabled = false
            };

            ownedResources.Add(source);
            displaySource = source;

            try
            {
                OutputDimensions dimensions =
                    Recorder.GetOutputDimensionsForRecordingSources(new[] { displaySource });

                if (dimensions.CombinedOutputSize.Width > 0 &&
                    dimensions.CombinedOutputSize.Height > 0)
                {
                    baseWidth = dimensions.CombinedOutputSize.Width;
                    baseHeight = dimensions.CombinedOutputSize.Height;
                }
            }
            catch
            {
                // Native size is optional. Keep the fallback size.
            }
        }
        else
        {
            DisplayRecordingSource source = DisplayRecordingSource.MainMonitor;
            source.RecorderApi = RecorderApi.DesktopDuplication;
            source.IsCursorCaptureEnabled = settings.ShowMouseCursor;
            source.IsBorderRequired = false;
            source.IsVideoFramePreviewEnabled = false;
            displaySource = source;
        }

        if (settings.Resolution == RecordingResolution.Fhd1080p)
        {
            baseWidth = 1920;
            baseHeight = 1080;
        }
        else if (settings.Resolution == RecordingResolution.Hd720p)
        {
            baseWidth = 1280;
            baseHeight = 720;
        }

        int quality = settings.Quality switch
        {
            VideoQuality.Low => 72,
            VideoQuality.High => 90,
            _ => 82
        };

        int bitrate = settings.Quality switch
        {
            VideoQuality.Low => 4_000_000,
            VideoQuality.High => 16_000_000,
            _ => 10_000_000
        };

        if (settings.Fps == RecordingFps.Fps60)
        {
            bitrate = (int)(bitrate * 1.25);
        }

        H264VideoEncoder encoder = new()
        {
            BitrateMode = H264BitrateControlMode.Quality,
            EncoderProfile = H264Profile.High
        };

        RecorderOptions options = new()
        {
            LogOptions = new LogOptions
            {
                IsLogEnabled = false,
                LogSeverityLevel = LogLevel.Warn
            },
            SnapshotOptions = new SnapshotOptions(),
            OverlayOptions = new OverLayOptions(),
            MouseOptions = new MouseOptions
            {
                IsMousePointerEnabled = settings.ShowMouseCursor,
                IsMouseClicksDetected = false
            },
            AudioOptions = new AudioOptions(),
            OutputOptions = new OutputOptions(),
            SourceOptions = new SourceOptions(),
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Encoder = encoder,
                IsHardwareEncodingEnabled = useHardware,
                IsLowLatencyEnabled = false,
                IsThrottlingDisabled = false,
                IsFixedFramerate = true,
                IsFragmentedMp4Enabled = true,
                IsMp4FastStartEnabled = false,
                Framerate = (int)settings.Fps,
                Quality = quality,
                Bitrate = bitrate
            }
        };

        options.OutputOptions.RecorderMode = RecorderMode.Video;
        options.OutputOptions.Stretch = StretchMode.Uniform;
        options.OutputOptions.IsVideoFramePreviewEnabled = false;

        if (settings.Resolution != RecordingResolution.Native)
        {
            options.OutputOptions.OutputFrameSize = new ScreenSize(baseWidth, baseHeight);
        }

        options.SourceOptions.RecordingSources.Clear();
        options.SourceOptions.RecordingSources.Add(displaySource);

        options.AudioOptions.AudioSources.Clear();
        options.AudioOptions.IsAudioEnabled = false;

        if (settings.RecordSystemAudio)
        {
            options.AudioOptions.AudioSources.Add(LoopbackAudioSource.Default);
            options.AudioOptions.IsAudioEnabled = true;
        }

        if (settings.RecordMicrophone)
        {
            options.AudioOptions.AudioSources.Add(CaptureAudioSource.Default);
            options.AudioOptions.IsAudioEnabled = true;
        }

        options.OverlayOptions.Overlays.Clear();

        if (settings.WebcamEnabled)
        {
            List<RecordableCamera> cameras = Recorder.GetSystemVideoCaptureDevices();

            RecordableCamera? selectedCamera = cameras.FirstOrDefault(c =>
                string.Equals(c.DeviceName, settings.WebcamCamera, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.FriendlyName, settings.WebcamCamera, StringComparison.OrdinalIgnoreCase));

            selectedCamera ??= cameras.FirstOrDefault();

            if (selectedCamera is null)
            {
                RaiseError("No camera found. Webcam overlay was skipped.", false);
            }
            else
            {
                VideoCaptureOverlay overlay = new(selectedCamera.DeviceName)
                {
                    AnchorPoint = MapAnchor(settings.WebcamCorner),
                    Size = GetWebcamSize(settings.WebcamSize, baseWidth, baseHeight),
                    Offset = new ScreenSize(24, 24),
                    Stretch = StretchMode.Uniform
                };

                ownedResources.Add(overlay);
                options.OverlayOptions.Overlays.Add(overlay);
            }
        }

        return options;
    }

    private void AttachHandlers(Recorder recorder, int generation)
    {
        _completedHandler = (_, e) => HandleRecorderComplete(generation, e);
        _failedHandler = (_, e) => HandleRecorderFailed(generation, e);
        _statusHandler = (_, e) => HandleRecorderStatus(generation, e);

        recorder.OnRecordingComplete += _completedHandler;
        recorder.OnRecordingFailed += _failedHandler;
        recorder.OnStatusChanged += _statusHandler;
    }

    private void HandleRecorderComplete(
        int generation,
        RecordingCompleteEventArgs e)
    {
        if (!IsCurrent(generation))
        {
            return;
        }

        string path = string.IsNullOrWhiteSpace(e.FilePath)
            ? _currentOutputPath ?? string.Empty
            : e.FilePath;

        lock (_sync)
        {
            _stopwatch.Stop();

            // Important: old recorder events must not fire again.
            _generation++;
        }

        // Important: do NOT call Stop() here. That caused the save loop.
        CleanupRecorder(false);

        SetState(RecordingState.Idle);
        Finished?.Invoke(this, new RecordingFinishedEventArgs(path));
    }

    private void HandleRecorderFailed(
        int generation,
        RecordingFailedEventArgs e)
    {
        if (!IsCurrent(generation))
        {
            return;
        }

        string error = string.IsNullOrWhiteSpace(e.Error)
            ? "Unknown encoder error."
            : e.Error;

        AppSettings settingsToUse;
        string? outputPath;
        bool retry;

        lock (_sync)
        {
            _stopwatch.Stop();
            settingsToUse = _currentSettings ?? new AppSettings();
            outputPath = _currentOutputPath;
            retry = _hardwareEncodingAttempt && !_softwareRetryDone;

            if (retry)
            {
                _softwareRetryDone = true;
            }

            _generation++;
        }

        if (retry)
        {
            RaiseError("Hardware encoding failed. Trying software encoding. " + error, false);
            CleanupRecorder(false);
            TryDeleteOutputFile(outputPath);
            SetState(RecordingState.Finishing);

            _ = Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(outputPath))
                {
                    StartAttempt(settingsToUse, false);
                }
                else
                {
                    StartAttempt(settingsToUse, outputPath!, false);
                }
            });

            return;
        }

        CleanupRecorder(false);
        SetState(RecordingState.Error);
        RaiseError("Recording failed: " + error, true);
    }

    private void HandleRecorderStatus(
        int generation,
        RecordingStatusEventArgs e)
    {
        if (!IsCurrent(generation))
        {
            return;
        }

        switch (e.Status)
        {
            case RecorderStatus.Recording:
                SetState(RecordingState.Recording);
                break;

            case RecorderStatus.Paused:
                SetState(RecordingState.Paused);
                break;

            case RecorderStatus.Finishing:
                SetState(RecordingState.Finishing);
                break;
        }
    }

    private void HandleStartException(
        int generation,
        bool useHardware,
        Exception exception,
        AppSettings? settings,
        string? outputPath)
    {
        if (!IsCurrent(generation))
        {
            return;
        }

        AppSettings settingsToUse = settings ?? _currentSettings ?? new AppSettings();

        bool retry;

        lock (_sync)
        {
            retry = useHardware && !_softwareRetryDone;

            if (retry)
            {
                _softwareRetryDone = true;
            }

            _generation++;
        }

        if (retry)
        {
            RaiseError(
                "Hardware encoding did not start. Trying software encoding. " + exception.Message,
                false);

            CleanupRecorder(false);
            TryDeleteOutputFile(outputPath);
            SetState(RecordingState.Finishing);

            _ = Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(outputPath))
                {
                    StartAttempt(settingsToUse, false);
                }
                else
                {
                    StartAttempt(settingsToUse, outputPath!, false);
                }
            });

            return;
        }

        CleanupRecorder(false);
        SetState(RecordingState.Error);
        RaiseError("Could not start recording: " + exception.Message, true);
    }

    private void CleanupRecorder(bool stopRecorder)
    {
        Recorder? recorder;
        EventHandler<RecordingCompleteEventArgs>? completedHandler;
        EventHandler<RecordingFailedEventArgs>? failedHandler;
        EventHandler<RecordingStatusEventArgs>? statusHandler;
        List<object> resources;

        lock (_sync)
        {
            recorder = _recorder;
            completedHandler = _completedHandler;
            failedHandler = _failedHandler;
            statusHandler = _statusHandler;
            resources = _ownedResources;

            _recorder = null;
            _completedHandler = null;
            _failedHandler = null;
            _statusHandler = null;
            _ownedResources = new List<object>();
        }

        if (recorder is not null)
        {
            if (completedHandler is not null)
            {
                recorder.OnRecordingComplete -= completedHandler;
            }

            if (failedHandler is not null)
            {
                recorder.OnRecordingFailed -= failedHandler;
            }

            if (statusHandler is not null)
            {
                recorder.OnStatusChanged -= statusHandler;
            }

            if (stopRecorder)
            {
                try
                {
                    recorder.Stop();
                }
                catch
                {
                    // Stop may fail if the recorder already finished.
                }
            }

            try
            {
                recorder.Dispose();
            }
            catch
            {
                // Dispose must never crash the app.
            }
        }

        DisposeResources(resources);
    }

    private static void DisposeRecorderObject(Recorder recorder)
    {
        try
        {
            recorder.Dispose();
        }
        catch
        {
            // Dispose must never crash the app.
        }
    }

    private static void DisposeResources(List<object> resources)
    {
        foreach (object resource in resources)
        {
            try
            {
                if (resource is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
            catch
            {
                // Ignore cleanup errors.
            }
        }
    }

    private void SetState(RecordingState state)
    {
        lock (_sync)
        {
            if (_state == state)
            {
                return;
            }

            _state = state;
        }

        RaiseStatus(state);
    }

    private void RaiseStatus(RecordingState state)
    {
        StatusChanged?.Invoke(this, new RecordingStatusChangedEventArgs(state));
    }

    private void RaiseError(string message, bool isFatal)
    {
        ErrorOccurred?.Invoke(this, new RecordingErrorEventArgs(message, isFatal));
    }

    private bool IsCurrent(int generation)
    {
        lock (_sync)
        {
            return !_disposed && _generation == generation;
        }
    }

    private int NewGeneration()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return -1;
            }

            _generation++;
            return _generation;
        }
    }

    private void InvalidateGeneration()
    {
        lock (_sync)
        {
            _generation++;
        }
    }

    private static AppSettings CloneSettings(AppSettings settings)
    {
        string json = JsonSerializer.Serialize(settings);
        return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
    }

    private static void EnsureOutputFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            folder = AppSettings.DefaultOutputFolder;
        }

        Directory.CreateDirectory(folder);
    }

    private static string CreateOutputPath(string folder)
    {
        EnsureOutputFolder(folder);

        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

        for (int number = 1; ; number++)
        {
            string suffix = number == 1 ? string.Empty : "_" + number;
            string fileName = "StarRecorder_" + stamp + suffix + ".mp4";
            string path = Path.Combine(folder, fileName);

            if (!File.Exists(path))
            {
                return path;
            }
        }
    }

    private static void TryDeleteOutputFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Never crash because a failed partial file cannot be deleted.
        }
    }

    private static ScreenSize GetWebcamSize(
        WebcamSize size,
        double baseWidth,
        double baseHeight)
    {
        double ratio = size switch
        {
            WebcamSize.Medium => 0.24,
            WebcamSize.Large => 0.34,
            _ => 0.16
        };

        double width = baseWidth * ratio;
        width = Math.Max(160, Math.Min(width, 640));

        double height = width * 9.0 / 16.0;

        double maxHeight = baseHeight * 0.45;

        if (height > maxHeight)
        {
            height = maxHeight;
            width = height * 16.0 / 9.0;
        }

        return new ScreenSize(Math.Round(width), Math.Round(height));
    }

    private static Anchor MapAnchor(WebcamCorner corner)
    {
        return corner switch
        {
            WebcamCorner.TopLeft => Anchor.TopLeft,
            WebcamCorner.TopRight => Anchor.TopRight,
            WebcamCorner.BottomLeft => Anchor.BottomLeft,
            _ => Anchor.BottomRight
        };
    }
}


