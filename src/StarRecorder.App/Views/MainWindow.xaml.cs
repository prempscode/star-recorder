using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using StarRecorder.App.Helpers;
using StarRecorder.App.Recording;
using StarRecorder.App.Settings;
using Application = System.Windows.Application;
using Brushes = System.Windows.Media.Brushes;
using ComboBox = System.Windows.Controls.ComboBox;
using DispatcherTimer = System.Windows.Threading.DispatcherTimer;
using MessageBox = System.Windows.MessageBox;

using Color = System.Windows.Media.Color;
namespace StarRecorder.App.Views;

public partial class MainWindow : Window
{
    private sealed record Option<T>(string Name, T Value)
    {
        public override string ToString()
        {
            return Name;
        }
    }

    private readonly SettingsService _settingsService;
    private readonly RecorderService _recorderService;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly TrayIconService _trayService;
    private readonly DispatcherTimer _timer;

    private bool _loadingUi;
    private bool _exitRequested;
    private string? _lastSavedPath;

    public MainWindow()
    {
        InitializeComponent();

        _settingsService = new SettingsService();
        _recorderService = new RecorderService();
        _hotkeyService = new GlobalHotkeyService();
        _trayService = new TrayIconService();

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };

        _recorderService.StatusChanged += RecorderService_StatusChanged;
        _recorderService.Finished += RecorderService_Finished;
        _recorderService.ErrorOccurred += RecorderService_ErrorOccurred;

        _hotkeyService.HotkeyPressed += HotkeyService_HotkeyPressed;
        _hotkeyService.RegistrationFailed += HotkeyService_RegistrationFailed;

        _trayService.ShowWindowRequested += TrayService_ShowWindowRequested;
        _trayService.ExitRequested += TrayService_ExitRequested;

        _timer.Tick += Timer_Tick;

        InitializeCombos();
        LoadDevices();
        ApplySettingsToUi();
        SetupSettingsEvents();

        _timer.Start();
        UpdateUiForState();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        IntPtr handle = new WindowInteropHelper(this).Handle;
        _hotkeyService.Attach(handle);
        ApplyRoundedWindowCorners(handle);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);

        if (IsActiveRecording &&
            WindowState == System.Windows.WindowState.Minimized &&
            IsVisible)
        {
            Hide();
            _trayService.ShowMessage(
                "Star Recorder",
                "Recording continues in the system tray.");
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exitRequested && IsActiveRecording)
        {
            _exitRequested = true;
            _recorderService.Stop();

            _trayService.ShowMessage(
                "Star Recorder",
                "Recording is stopping. The app will close when saving finishes.");

            Hide();
            e.Cancel = true;
            return;
        }

        _timer.Stop();
        _hotkeyService.Dispose();
        _trayService.Dispose();
        _recorderService.Dispose();

        base.OnClosing(e);
    }

    private bool IsActiveRecording
    {
        get
        {
            RecordingState state = _recorderService.State;

            return state == RecordingState.Recording ||
                   state == RecordingState.Paused ||
                   state == RecordingState.Finishing;
        }
    }

    private void InitializeCombos()
    {
        cmbFps.Items.Add(new Option<RecordingFps>("30 FPS", RecordingFps.Fps30));
        cmbFps.Items.Add(new Option<RecordingFps>("60 FPS", RecordingFps.Fps60));

        cmbResolution.Items.Add(new Option<RecordingResolution>("Native", RecordingResolution.Native));
        cmbResolution.Items.Add(new Option<RecordingResolution>("1080p", RecordingResolution.Fhd1080p));
        cmbResolution.Items.Add(new Option<RecordingResolution>("720p", RecordingResolution.Hd720p));

        cmbQuality.Items.Add(new Option<VideoQuality>("Low", VideoQuality.Low));
        cmbQuality.Items.Add(new Option<VideoQuality>("Medium", VideoQuality.Medium));
        cmbQuality.Items.Add(new Option<VideoQuality>("High", VideoQuality.High));

        cmbWebcamCorner.Items.Add(new Option<WebcamCorner>("Top left", WebcamCorner.TopLeft));
        cmbWebcamCorner.Items.Add(new Option<WebcamCorner>("Top right", WebcamCorner.TopRight));
        cmbWebcamCorner.Items.Add(new Option<WebcamCorner>("Bottom left", WebcamCorner.BottomLeft));
        cmbWebcamCorner.Items.Add(new Option<WebcamCorner>("Bottom right", WebcamCorner.BottomRight));

        cmbWebcamSize.Items.Add(new Option<WebcamSize>("Small", WebcamSize.Small));
        cmbWebcamSize.Items.Add(new Option<WebcamSize>("Medium", WebcamSize.Medium));
        cmbWebcamSize.Items.Add(new Option<WebcamSize>("Large", WebcamSize.Large));

        cmbMonitor.DisplayMemberPath = nameof(DisplayDevice.Name);
        cmbCamera.DisplayMemberPath = nameof(CameraDevice.Name);
    }

    private void LoadDevices()
    {
        cmbMonitor.Items.Clear();

        IReadOnlyList<DisplayDevice> displays = _recorderService.GetDisplays();

        if (displays.Count == 0)
        {
            cmbMonitor.Items.Add(new DisplayDevice(0, "Main monitor", string.Empty));
        }
        else
        {
            foreach (DisplayDevice display in displays)
            {
                cmbMonitor.Items.Add(display);
            }
        }

        cmbCamera.Items.Clear();

        IReadOnlyList<CameraDevice> cameras = _recorderService.GetCameras();

        if (cameras.Count == 0)
        {
            cmbCamera.Items.Add(new CameraDevice("No camera found", string.Empty));
        }
        else
        {
            foreach (CameraDevice camera in cameras)
            {
                cmbCamera.Items.Add(camera);
            }
        }
    }

    private void ApplySettingsToUi()
    {
        _loadingUi = true;

        AppSettings settings = _settingsService.Settings;

        SelectMonitor(settings.MonitorIndex);
        SelectByValue(cmbFps, settings.Fps);
        SelectByValue(cmbResolution, settings.Resolution);
        SelectByValue(cmbQuality, settings.Quality);
        SelectByValue(cmbWebcamCorner, settings.WebcamCorner);
        SelectByValue(cmbWebcamSize, settings.WebcamSize);
        SelectCamera(settings.WebcamCamera);

        chkShowCursor.IsChecked = settings.ShowMouseCursor;
        chkSystemAudio.IsChecked = settings.RecordSystemAudio;
        chkMicrophone.IsChecked = settings.RecordMicrophone;
        chkWebcam.IsChecked = settings.WebcamEnabled;

        txtOutputFolder.Text = settings.OutputFolder;

        _loadingUi = false;
    }

    private void SetupSettingsEvents()
    {
        cmbMonitor.SelectionChanged += Settings_SelectionChanged;
        cmbFps.SelectionChanged += Settings_SelectionChanged;
        cmbResolution.SelectionChanged += Settings_SelectionChanged;
        cmbQuality.SelectionChanged += Settings_SelectionChanged;
        cmbCamera.SelectionChanged += Settings_SelectionChanged;
        cmbWebcamCorner.SelectionChanged += Settings_SelectionChanged;
        cmbWebcamSize.SelectionChanged += Settings_SelectionChanged;

        chkShowCursor.Checked += Settings_CheckedChanged;
        chkShowCursor.Unchecked += Settings_CheckedChanged;
        chkSystemAudio.Checked += Settings_CheckedChanged;
        chkSystemAudio.Unchecked += Settings_CheckedChanged;
        chkMicrophone.Checked += Settings_CheckedChanged;
        chkMicrophone.Unchecked += Settings_CheckedChanged;
        chkWebcam.Checked += Settings_CheckedChanged;
        chkWebcam.Unchecked += Settings_CheckedChanged;
    }

    private void Settings_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi)
        {
            return;
        }

        SaveSettingsFromUi();
    }

    private void Settings_CheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_loadingUi)
        {
            return;
        }

        SaveSettingsFromUi();
    }

    private AppSettings ReadSettingsFromUi()
    {
        AppSettings settings = new AppSettings();

        settings.MonitorIndex = cmbMonitor.SelectedItem is DisplayDevice display
            ? display.Index
            : 0;

        settings.Fps = GetSelectedValue(cmbFps, RecordingFps.Fps30);
        settings.Resolution = GetSelectedValue(cmbResolution, RecordingResolution.Native);
        settings.Quality = GetSelectedValue(cmbQuality, VideoQuality.Medium);
        settings.WebcamCorner = GetSelectedValue(cmbWebcamCorner, WebcamCorner.BottomRight);
        settings.WebcamSize = GetSelectedValue(cmbWebcamSize, WebcamSize.Small);

        settings.ShowMouseCursor = chkShowCursor.IsChecked == true;
        settings.RecordSystemAudio = chkSystemAudio.IsChecked == true;
        settings.RecordMicrophone = chkMicrophone.IsChecked == true;
        settings.WebcamEnabled = chkWebcam.IsChecked == true;

        settings.WebcamCamera = cmbCamera.SelectedItem is CameraDevice camera
            ? camera.DeviceName
            : string.Empty;

        settings.OutputFolder = txtOutputFolder.Text;

        settings.EnsureValid();
        return settings;
    }

    private void SaveSettingsFromUi()
    {
        AppSettings settings = ReadSettingsFromUi();
        _settingsService.Save(settings);
    }

    private void SelectMonitor(int index)
    {
        foreach (object item in cmbMonitor.Items)
        {
            if (item is DisplayDevice display && display.Index == index)
            {
                cmbMonitor.SelectedItem = item;
                return;
            }
        }

        if (cmbMonitor.Items.Count > 0)
        {
            cmbMonitor.SelectedIndex = 0;
        }
    }

    private void SelectCamera(string deviceName)
    {
        foreach (object item in cmbCamera.Items)
        {
            if (item is CameraDevice camera &&
                string.Equals(camera.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
            {
                cmbCamera.SelectedItem = item;
                return;
            }
        }

        if (cmbCamera.Items.Count > 0)
        {
            cmbCamera.SelectedIndex = 0;
        }
    }

    private static void SelectByValue<T>(ComboBox combo, T value)
    {
        foreach (object item in combo.Items)
        {
            if (item is Option<T> option && EqualityComparer<T>.Default.Equals(option.Value, value))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private static T GetSelectedValue<T>(ComboBox combo, T fallback)
    {
        return combo.SelectedItem is Option<T> option
            ? option.Value
            : fallback;
    }

    private void RecordButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleStartStop();
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        TogglePauseResume();
    }

    private void btnBrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        string? picked = FolderPickerService.PickFolder(
            txtOutputFolder.Text,
            "Choose the Star Recorder output folder");

        if (!string.IsNullOrWhiteSpace(picked))
        {
            txtOutputFolder.Text = picked;
            SaveSettingsFromUi();
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsActiveRecording)
        {
            Hide();
            _trayService.ShowMessage(
                "Star Recorder",
                "Recording continues in the system tray.");
        }
        else
        {
            WindowState = System.Windows.WindowState.Minimized;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        OpenLastFolder();
    }

    private void ToggleStartStop()
    {
        RecordingState state = _recorderService.State;

        if (state == RecordingState.Idle || state == RecordingState.Error)
        {
            StartRecording();
        }
        else if (state == RecordingState.Recording || state == RecordingState.Paused)
        {
            _recorderService.Stop();
        }
    }

    private void TogglePauseResume()
    {
        RecordingState state = _recorderService.State;

        if (state == RecordingState.Recording)
        {
            _recorderService.Pause();
        }
        else if (state == RecordingState.Paused)
        {
            _recorderService.Resume();
        }
    }

    private void StartRecording()
    {
        AppSettings settings = ReadSettingsFromUi();
        _settingsService.Save(settings);

        LatestFileText.Text = "Recording started";
        OpenFolderButton.IsEnabled = false;

        _recorderService.Start(settings);
        UpdateUiForState();
    }

    private void RecorderService_StatusChanged(
        object? sender,
        RecordingStatusChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(UpdateUiForState));
    }

    private void RecorderService_Finished(
        object? sender,
        RecordingFinishedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _lastSavedPath = e.FilePath;

            if (!string.IsNullOrWhiteSpace(e.FilePath))
            {
                LatestFileText.Text = "Saved: " + e.FilePath;
                LatestFileText.ToolTip = e.FilePath;
                OpenFolderButton.IsEnabled = true;
                OpenFolderButton.ToolTip = e.FilePath;

                _trayService.ShowMessage(
                    "Recording saved",
                    e.FilePath);
            }

            UpdateUiForState();

            if (_exitRequested)
            {
                Close();
            }
        }));
    }

    private void RecorderService_ErrorOccurred(
        object? sender,
        RecordingErrorEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            MessageBox.Show(
                this,
                e.Message,
                "Star Recorder",
                MessageBoxButton.OK,
                e.IsFatal ? MessageBoxImage.Error : MessageBoxImage.Information);

            UpdateUiForState();

            if (e.IsFatal && _exitRequested)
            {
                Close();
            }
        }));
    }

    private void HotkeyService_HotkeyPressed(
        object? sender,
        HotkeyAction action)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (action == HotkeyAction.StartStop)
            {
                ToggleStartStop();
            }
            else if (action == HotkeyAction.PauseResume)
            {
                TogglePauseResume();
            }
        }));
    }

    private void HotkeyService_RegistrationFailed(
        object? sender,
        string message)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _trayService.ShowMessage("Star Recorder hotkey", message);
        }));
    }

    private void TrayService_ShowWindowRequested(
        object? sender,
        EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Show();

            if (WindowState == System.Windows.WindowState.Minimized)
            {
                WindowState = System.Windows.WindowState.Normal;
            }

            Activate();
        }));
    }

    private void TrayService_ExitRequested(
        object? sender,
        EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _exitRequested = true;

            if (IsActiveRecording)
            {
                _recorderService.Stop();

                _trayService.ShowMessage(
                    "Star Recorder",
                    "Recording is stopping. The app will close when saving finishes.");
            }
            else
            {
                Close();
            }
        }));
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        TimerText.Text = FormatElapsed(_recorderService.Elapsed);
    }

    private void UpdateUiForState()
    {
        RecordingState state = _recorderService.State;

        StatusText.Text = state switch
        {
            RecordingState.Recording => "Recording",
            RecordingState.Paused => "Paused",
            RecordingState.Finishing => "Saving...",
            RecordingState.Error => "Error",
            _ => "Ready"
        };

        StatusDot.Fill = state switch
        {
            RecordingState.Recording => Brushes.White,
            RecordingState.Paused => Brushes.DarkGray,
            RecordingState.Error => Brushes.LightGray,
            _ => Brushes.Gray
        };

        bool idle = state == RecordingState.Idle || state == RecordingState.Error;

        RecordButton.Content = idle
            ? "START RECORDING"
            : "STOP RECORDING";

        if (idle)
        {
            RecordButton.Background = new SolidColorBrush(Color.FromRgb(245, 245, 245));
            RecordButton.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 245, 245));
            RecordButton.Foreground = new SolidColorBrush(Color.FromRgb(11, 11, 11));
        }
        else
        {
            RecordButton.Background = new SolidColorBrush(Color.FromRgb(45, 45, 45));
            RecordButton.BorderBrush = new SolidColorBrush(Color.FromRgb(90, 90, 90));
            RecordButton.Foreground = Brushes.White;
        }

        RecordButton.IsEnabled = state != RecordingState.Finishing;

        PauseButton.Content = state == RecordingState.Paused
            ? "RESUME"
            : "PAUSE";

        PauseButton.IsEnabled =
            state == RecordingState.Recording ||
            state == RecordingState.Paused;

        TimerText.Text = FormatElapsed(_recorderService.Elapsed);

        string trayText = state switch
        {
            RecordingState.Recording => "Star Recorder - recording",
            RecordingState.Paused => "Star Recorder - paused",
            RecordingState.Finishing => "Star Recorder - saving",
            RecordingState.Error => "Star Recorder - error",
            _ => "Star Recorder"
        };

        _trayService.SetText(trayText);
    }

    private void OpenLastFolder()
    {
        try
        {
            string folder;

            if (!string.IsNullOrWhiteSpace(_lastSavedPath) &&
                !Directory.Exists(_lastSavedPath))
            {
                string? parent = Path.GetDirectoryName(_lastSavedPath);

                folder = string.IsNullOrWhiteSpace(parent)
                    ? _settingsService.Settings.OutputFolder
                    : parent;
            }
            else
            {
                folder = string.IsNullOrWhiteSpace(_lastSavedPath)
                    ? _settingsService.Settings.OutputFolder
                    : _lastSavedPath!;
            }

            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = AppSettings.DefaultOutputFolder;
            }

            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                "Could not open folder: " + ex.Message,
                "Star Recorder",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private static string FormatElapsed(TimeSpan value)
    {
        return string.Format(
            "{0:00}:{1:00}:{2:00}",
            (int)value.TotalHours,
            value.Minutes,
            value.Seconds);
    }

    private static void ApplyRoundedWindowCorners(IntPtr handle)
    {
        try
        {
            const int DwmwaWindowCornerPreference = 33;
            const int DwmwcpRound = 2;

            int value = DwmwcpRound;

            DwmSetWindowAttribute(
                handle,
                DwmwaWindowCornerPreference,
                ref value,
                4);
        }
        catch
        {
            // Windows 10 may ignore this. The app still works.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);
}



