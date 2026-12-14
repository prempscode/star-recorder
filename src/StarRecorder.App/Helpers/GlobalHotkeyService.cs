using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace StarRecorder.App.Helpers;

public enum HotkeyAction
{
    StartStop,
    PauseResume
}

public sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotKey = 0x0312;
    private const int StartStopHotKeyId = 1;
    private const int PauseResumeHotKeyId = 2;

    private HwndSource? _source;
    private bool _hookAdded;
    private bool _disposed;
    private IntPtr _handle = IntPtr.Zero;

    public event EventHandler<HotkeyAction>? HotkeyPressed;
    public event EventHandler<string>? RegistrationFailed;

    public void Attach(IntPtr handle)
    {
        if (_disposed || handle == IntPtr.Zero)
        {
            return;
        }

        if (_handle == handle && _source is not null)
        {
            return;
        }

        Detach();

        _handle = handle;
        _source = HwndSource.FromHwnd(handle);

        if (_source is not null)
        {
            _source.AddHook(WndProc);
            _hookAdded = true;
        }

        RegisterHotkeys();
    }

    public void Detach()
    {
        if (_handle != IntPtr.Zero)
        {
            UnregisterHotKey(_handle, StartStopHotKeyId);
            UnregisterHotKey(_handle, PauseResumeHotKeyId);
        }

        if (_source is not null && _hookAdded)
        {
            _source.RemoveHook(WndProc);
        }

        _hookAdded = false;
        _source = null;
        _handle = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
    }

    private void RegisterHotkeys()
    {
        if (_handle == IntPtr.Zero)
        {
            return;
        }

        uint f9Key = (uint)KeyInterop.VirtualKeyFromKey(Key.F9);
        uint f10Key = (uint)KeyInterop.VirtualKeyFromKey(Key.F10);

        bool startStopOk = RegisterHotKey(_handle, StartStopHotKeyId, 0, f9Key);
        bool pauseResumeOk = RegisterHotKey(_handle, PauseResumeHotKeyId, 0, f10Key);

        if (!startStopOk)
        {
            RegistrationFailed?.Invoke(
                this,
                "F9 could not be registered. It may be used by another app.");
        }

        if (!pauseResumeOk)
        {
            RegistrationFailed?.Invoke(
                this,
                "F10 could not be registered. It may be used by another app.");
        }
    }

    private IntPtr WndProc(
        IntPtr hwnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (msg == WmHotKey)
        {
            int id = wParam.ToInt32();

            if (id == StartStopHotKeyId)
            {
                HotkeyPressed?.Invoke(this, HotkeyAction.StartStop);
                handled = true;
            }
            else if (id == PauseResumeHotKeyId)
            {
                HotkeyPressed?.Invoke(this, HotkeyAction.PauseResume);
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(
        IntPtr hWnd,
        int id,
        uint fsModifiers,
        uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(
        IntPtr hWnd,
        int id);
}
