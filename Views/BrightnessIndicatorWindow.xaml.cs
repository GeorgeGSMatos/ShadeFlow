using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ShadeFlow.Models;
using ShadeFlow.Services;

namespace ShadeFlow.Views;

public partial class BrightnessIndicatorWindow : Window
{
    private const double BottomInsetDip = 12;
    private readonly DispatcherTimer _dismissTimer = new() { Interval = TimeSpan.FromSeconds(1.2) };
    private HwndSource? _source;
    private DisplayState? _display;
    private int _shownPercent = -1;

    public BrightnessIndicatorWindow()
    {
        InitializeComponent();
        _dismissTimer.Tick += OnDismissTimer;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        // CanMinimize makes the HWND eligible at creation. Strip the controls before showing it.
        WindowBackdropService.PrepareTransientFrame(handle);
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(IndicatorMessage);
        var styles = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GwlExStyle).ToInt64();
        // Translucent Windows ignores these extended styles. Keep focus handling in
        // ShowActivated, SetWindowPos and the window message hook instead.
        var desired = (styles | NativeMethods.WsExToolWindow) &
            ~(NativeMethods.WsExNoActivate | NativeMethods.WsExTransparent);
        if (desired == styles) return;
        Marshal.SetLastPInvokeError(0);
        var previous = NativeMethods.SetWindowLongPtr(handle, NativeMethods.GwlExStyle, new nint(desired));
        var error = Marshal.GetLastWin32Error();
        if (previous == 0 && error != 0) throw new Win32Exception(error);
    }

    internal nint NativeHandle => _source?.Handle ?? 0;

    internal void ShowLevel(DisplayState display, WorkArea workArea, nint overlayHandle)
    {
        DetachDisplay();
        _display = display;
        _display.PropertyChanged += OnBrightnessChanged;
        RefreshLevel(display.Brightness);
        RestartTimer();

        var handle = new WindowInteropHelper(this).EnsureHandle();
        // Keep all indicator pixels behind the monitor filter, including the white icon and text.
        var insertAfter = overlayHandle != 0 ? overlayHandle : NativeMethods.HwndTopmost;
        Position(handle, workArea, insertAfter, IsVisible ? 0u : NativeMethods.SwpFrameChanged);
        if (!IsVisible)
        {
            // A standard HWND and native frame let window customizers manage the surface.
            WindowBackdropService.Apply(this, WindowBackdrop.TransientWindow, darkMode: true,
                fallbackBackgroundKey: "BrightnessIndicatorBackgroundBrush");
            Show();
        }

        // Showing the window or moving across different DPI can change order or bounds.
        Position(handle, workArea, insertAfter);
    }

    private static nint IndicatorMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0021) // WM_MOUSEACTIVATE
        {
            handled = true;
            return 3; // MA_NOACTIVATE
        }
        if (message == 0x0084) // WM_NCHITTEST
        {
            handled = true;
            return -1; // HTTRANSPARENT
        }
        return 0;
    }

    private void Position(nint handle, WorkArea workArea, nint insertAfter, uint additionalFlags = 0)
    {
        if (!NativeMethods.GetWindowRect(handle, out var bounds))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var x = workArea.Left + Math.Max(0, (workArea.Width - width) / 2);
        var bottomInset = (int)Math.Round(BottomInsetDip * VisualTreeHelper.GetDpi(this).DpiScaleY);
        var y = Math.Max(workArea.Top, workArea.Bottom - height - bottomInset);
        if (!NativeMethods.SetWindowPos(handle, insertAfter, x, y, 0, 0,
            NativeMethods.SwpNoActivate | NativeMethods.SwpNoSize | NativeMethods.SwpNoOwnerZOrder | additionalFlags))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private void OnBrightnessChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DisplayState.Brightness) || _display is null) return;
        RefreshLevel(_display.Brightness);
        RestartTimer();
    }

    private void RefreshLevel(double brightness)
    {
        var percent = (int)Math.Round(brightness, MidpointRounding.AwayFromZero);
        if (percent == _shownPercent) return;

        _shownPercent = percent;
        PercentText.Text = $"{percent}%";
        FilledColumn.Width = new GridLength(percent, GridUnitType.Star);
        RemainingColumn.Width = new GridLength(100 - percent, GridUnitType.Star);
    }

    private void RestartTimer()
    {
        _dismissTimer.Stop();
        _dismissTimer.Start();
    }

    private void OnDismissTimer(object? sender, EventArgs e)
    {
        _dismissTimer.Stop();
        DetachDisplay();
        Hide();
    }

    private void DetachDisplay()
    {
        if (_display is not null) _display.PropertyChanged -= OnBrightnessChanged;
        _display = null;
    }

    protected override void OnClosed(EventArgs e)
    {
        _dismissTimer.Stop();
        _dismissTimer.Tick -= OnDismissTimer;
        _source?.RemoveHook(IndicatorMessage);
        DetachDisplay();
        base.OnClosed(e);
    }
}
