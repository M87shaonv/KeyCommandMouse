using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using KeyCommandMouse.Models;

namespace KeyCommandMouse.Views;

/// <summary>
/// A transparent, topmost overlay that displays crosshair markers at each mapped
/// click position.  Also supports a "pick mode" that lets the user click
/// anywhere on screen to capture a coordinate.
/// </summary>
public partial class OverlayWindow : Window
{
    // ── Win32 ─────────────────────────────────────────────────
    private const int GWL_EXSTYLE = -20;
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private struct POINT { public int X; public int Y; }

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    // ── Fields ────────────────────────────────────────────────
    private bool _isPickMode;
    private bool _allowClose;
    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;
    private int _screenLeft;
    private int _screenTop;

    /// <summary>Fired when the user clicks during pick mode (physical screen coords).</summary>
    public event Action<int, int>? PositionPicked;

    /// <summary>Fired when the user presses Escape to cancel pick mode.</summary>
    public event Action? PickCancelled;

    public OverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        KeyDown += OnKeyDown;
        Closing += (s, e) =>
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                Hide(); // just hide, don't actually close
            }
        };
    }

    /// <summary>Allow the window to actually close (called on app shutdown).</summary>
    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    // ── Window setup ──────────────────────────────────────────

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;

        // Get virtual screen bounds (physical pixels)
        _screenLeft = GetSystemMetrics(SM_XVIRTUALSCREEN);
        _screenTop = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int screenWidth = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int screenHeight = GetSystemMetrics(SM_CYVIRTUALSCREEN);

        // Get DPI scale for converting physical → WPF device-independent pixels
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            _dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            _dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        // Position overlay to cover entire virtual screen (in DIP)
        this.Left = _screenLeft / _dpiScaleX;
        this.Top = _screenTop / _dpiScaleY;
        this.Width = screenWidth / _dpiScaleX;
        this.Height = screenHeight / _dpiScaleY;

        // Make window click-through by default
        SetClickThrough(hwnd, true);
    }

    private static void SetClickThrough(IntPtr hwnd, bool clickThrough)
    {
        IntPtr exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);

        if (clickThrough)
            exStyle = new IntPtr(exStyle.ToInt64() | (long)(WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        else
            exStyle = new IntPtr(exStyle.ToInt64() & ~(long)WS_EX_TRANSPARENT);

        SetWindowLongPtr(hwnd, GWL_EXSTYLE, exStyle);
    }

    // ── Markers ───────────────────────────────────────────────

    /// <summary>Redraw all position markers from the current mapping list.</summary>
    public void RefreshMarkers(IReadOnlyList<KeyMapping> mappings)
    {
        MarkerCanvas.Children.Clear();

        foreach (var mapping in mappings)
        {
            if (!mapping.IsEnabled) continue;
            DrawMarker(mapping);
        }
    }

    private void DrawMarker(KeyMapping mapping)
    {
        // Convert physical screen coordinates to WPF DIP, relative to overlay
        double localX = (mapping.X - _screenLeft) / _dpiScaleX;
        double localY = (mapping.Y - _screenTop) / _dpiScaleY;

        var brush = new SolidColorBrush(Color.FromRgb(0xFF, 0x44, 0x44));
        brush.Freeze();

        const double size = 14;
        const double gap = 3;

        // Crosshair — four line segments
        void AddLine(double x1, double y1, double x2, double y2)
        {
            MarkerCanvas.Children.Add(new Line
            {
                X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                Stroke = brush, StrokeThickness = 2,
                IsHitTestVisible = false
            });
        }

        AddLine(localX - size, localY, localX - gap, localY); // left
        AddLine(localX + gap, localY, localX + size, localY); // right
        AddLine(localX, localY - size, localX, localY - gap); // top
        AddLine(localX, localY + gap, localX, localY + size); // bottom

        // Center dot
        var dot = new Ellipse
        {
            Width = 6, Height = 6,
            Fill = Brushes.Red,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(dot, localX - 3);
        Canvas.SetTop(dot, localY - 3);
        MarkerCanvas.Children.Add(dot);

        // Label
        var label = new TextBlock
        {
            Text = mapping.DisplayLabel,
            Foreground = Brushes.White,
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            IsHitTestVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0x00, 0x00)),
            Padding = new Thickness(5, 2, 5, 2)
        };
        Canvas.SetLeft(label, localX + size + 4);
        Canvas.SetTop(label, localY - 8);
        MarkerCanvas.Children.Add(label);
    }

    // ── Pick mode ─────────────────────────────────────────────

    /// <summary>Enter pick mode: overlay captures the next click as a coordinate.</summary>
    public void EnterPickMode()
    {
        _isPickMode = true;
        this.Cursor = Cursors.Cross;

        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        SetClickThrough(hwnd, false);

        PickHintBorder.Visibility = Visibility.Visible;
        this.Focus();
    }

    /// <summary>Exit pick mode and return to click-through display mode.</summary>
    public void ExitPickMode()
    {
        _isPickMode = false;
        this.Cursor = Cursors.None;

        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        SetClickThrough(hwnd, true);

        PickHintBorder.Visibility = Visibility.Collapsed;
    }

    private void PickHintBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isPickMode) return;

        GetCursorPos(out POINT pt);
        ExitPickMode();
        PositionPicked?.Invoke(pt.X, pt.Y);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isPickMode)
        {
            ExitPickMode();
            PickCancelled?.Invoke();
            e.Handled = true;
        }
    }
}
