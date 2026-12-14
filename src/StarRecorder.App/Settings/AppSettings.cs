using System;
using System.IO;

namespace StarRecorder.App.Settings;

public sealed class AppSettings
{
    public static string DefaultOutputFolder
    {
        get
        {
            string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

            if (string.IsNullOrWhiteSpace(videos))
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                videos = Path.Combine(profile, "Videos");
            }

            return Path.Combine(videos, "Star Recorder");
        }
    }

    public RecordingFps Fps { get; set; } = RecordingFps.Fps30;

    public RecordingResolution Resolution { get; set; } = RecordingResolution.Native;

    public VideoQuality Quality { get; set; } = VideoQuality.Medium;

    public bool ShowMouseCursor { get; set; } = true;

    public bool RecordSystemAudio { get; set; } = false;

    public bool RecordMicrophone { get; set; } = false;

    public bool WebcamEnabled { get; set; } = false;

    public string WebcamCamera { get; set; } = string.Empty;

    public WebcamCorner WebcamCorner { get; set; } = WebcamCorner.BottomRight;

    public WebcamSize WebcamSize { get; set; } = WebcamSize.Small;

    public int MonitorIndex { get; set; } = 0;

    public string OutputFolder { get; set; } = DefaultOutputFolder;

    public void EnsureValid()
    {
        if (Fps != RecordingFps.Fps30 && Fps != RecordingFps.Fps60)
        {
            Fps = RecordingFps.Fps30;
        }

        if (string.IsNullOrWhiteSpace(OutputFolder))
        {
            OutputFolder = DefaultOutputFolder;
        }

        if (string.IsNullOrWhiteSpace(WebcamCamera))
        {
            WebcamCamera = string.Empty;
        }

        if (MonitorIndex < 0)
        {
            MonitorIndex = 0;
        }
    }
}
