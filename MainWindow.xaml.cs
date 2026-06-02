using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KeyCommandMouse.Models;
using KeyCommandMouse.Services;
using KeyCommandMouse.Views;

namespace KeyCommandMouse;

public partial class MainWindow : Window
{
    // ── State ─────────────────────────────────────────────────
    private List<MappingProfile> _profiles = new() { new MappingProfile { Name = "默认" } };
    private int _currentProfileIndex;
    private MappingProfile CurrentProfile => _profiles[_currentProfileIndex];

    private readonly GlobalKeyboardHook _keyboardHook = new();
    private readonly OverlayWindow _overlayWindow;
    private readonly HashSet<int> _pressedKeys = new();

    private enum AddStep { Idle, WaitingForKey, WaitingForPosition }
    private AddStep _addStep = AddStep.Idle;
    private KeyMapping? _pendingMapping;
    private KeyMapping? _pickTarget;

    private bool _isGlobalEnabled = true;
    private bool _isOverlayVisible = true;
    private CancellationTokenSource? _flashCts; // for overlay auto-hide after profile switch

    // ── Persistence ───────────────────────────────────────────
    private static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KeyCommandMouse");
    private static readonly string DataFile = Path.Combine(DataDir, "profiles.json");

    // ── Win32 VK codes ────────────────────────────────────────
    private const int VK_ESCAPE = 0x1B;
    private const int VK_SPACE = 0x20;

    // ── Constructor ───────────────────────────────────────────
    public MainWindow()
    {
        InitializeComponent();

        _overlayWindow = new OverlayWindow();
        _overlayWindow.PositionPicked += OnPositionPicked;
        _overlayWindow.PickCancelled += OnPickCancelled;

        _keyboardHook.KeyPressed += OnKeyPressed;
        _keyboardHook.Install();

        this.PreviewKeyDown += OnWindowPreviewKeyDown;

        // Set initial toggle states after InitializeComponent
        ToggleGlobalEnabled.IsChecked = true;
        ToggleShowOverlay.IsChecked = true;

        LoadProfiles();
        RefreshUi();
        UpdateStatus();

        _overlayWindow.Show();
        _overlayWindow.RefreshMarkers(CurrentProfile.Mappings);
    }

    // ── Persistence ───────────────────────────────────────────

    private void SaveProfiles()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var data = new { profiles = _profiles, currentProfileIndex = _currentProfileIndex };
            var json = JsonSerializer.Serialize(data,
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(DataFile, json);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Write($"[SaveProfiles] {ex.Message}");
        }
    }

    private void LoadProfiles()
    {
        try
        {
            if (!File.Exists(DataFile)) return;
            var json = File.ReadAllText(DataFile);
            var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("profiles", out var profilesEl))
            {
                var loaded = JsonSerializer.Deserialize<List<MappingProfile>>(
                    profilesEl.GetRawText());
                if (loaded != null && loaded.Count > 0)
                {
                    _profiles = loaded;
                }
            }
            if (doc.RootElement.TryGetProperty("currentProfileIndex", out var idxEl))
            {
                _currentProfileIndex = idxEl.GetInt32();
                if (_currentProfileIndex < 0 || _currentProfileIndex >= _profiles.Count)
                    _currentProfileIndex = 0;
            }
        }
        catch (Exception ex)
        {
            DiagnosticLog.Write($"[LoadProfiles] {ex.Message}");
            _profiles = new() { new MappingProfile { Name = "默认" } };
            _currentProfileIndex = 0;
        }
    }

    // ── UI refresh ────────────────────────────────────────────

    private void RefreshUi()
    {
        // Profile display
        TxtProfileName.Text = CurrentProfile.Name;
        TxtProfileCounter.Text = $"{_currentProfileIndex + 1}/{_profiles.Count}";

        // Mappings list
        var mappings = CurrentProfile.Mappings;
        MappingListView.ItemsSource = null;
        MappingListView.ItemsSource = mappings;

        bool hasItems = mappings.Count > 0;
        TxtEmptyHint.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        MappingListView.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        TxtMappingCount.Text = $"共 {mappings.Count} 个映射";

        // Overlay
        if (_isOverlayVisible)
            _overlayWindow.RefreshMarkers(mappings);
    }

    private void UpdateStatus()
    {
        if (_isGlobalEnabled)
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
            TxtStatus.Text = $"运行中 — 配置: {CurrentProfile.Name} — 空格键切换配置";
        }
        else
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xE7, 0x4C, 0x3C));
            TxtStatus.Text = "已暂停 — 点击「启用映射」开关激活";
        }
    }

    // ── Toggle handlers ───────────────────────────────────────

    private void ToggleGlobalEnabled_Changed(object sender, RoutedEventArgs e)
    {
        _isGlobalEnabled = ToggleGlobalEnabled.IsChecked == true;
        UpdateStatus();
    }

    private void ToggleShowOverlay_Changed(object sender, RoutedEventArgs e)
    {
        _isOverlayVisible = ToggleShowOverlay.IsChecked == true;
        if (_isOverlayVisible)
        {
            _overlayWindow.Show();
            _overlayWindow.RefreshMarkers(CurrentProfile.Mappings);
        }
        else
        {
            // Cancel any pending flash before hiding
            _flashCts?.Cancel();
            _overlayWindow.Hide();
        }
    }

    // ── Profile switching ─────────────────────────────────────

    private void SwitchToProfile(int index)
    {
        if (index < 0 || index >= _profiles.Count) return;

        // Cancel any previous flash
        _flashCts?.Cancel();

        _currentProfileIndex = index;
        SaveProfiles();
        RefreshUi();
        UpdateStatus();

        // Always update overlay markers when switching
        _overlayWindow.RefreshMarkers(CurrentProfile.Mappings);

        // Brief flash: if overlay is hidden, show it temporarily
        if (!_isOverlayVisible && _profiles.Count > 1)
        {
            _overlayWindow.Show();
            _flashCts = new CancellationTokenSource();
            var token = _flashCts.Token;
            _ = Task.Delay(2000, token).ContinueWith(_ =>
            {
                if (!token.IsCancellationRequested)
                {
                    Dispatcher.Invoke(() =>
                    {
                        // Only hide if user hasn't manually enabled overlay during the flash
                        if (!_isOverlayVisible)
                            _overlayWindow.Hide();
                    });
                }
            }, token, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private void BtnPrevProfile_Click(object sender, RoutedEventArgs e)
    {
        int idx = _currentProfileIndex - 1;
        if (idx < 0) idx = _profiles.Count - 1;
        SwitchToProfile(idx);
    }

    private void BtnNextProfile_Click(object sender, RoutedEventArgs e)
    {
        int idx = (_currentProfileIndex + 1) % _profiles.Count;
        SwitchToProfile(idx);
    }

    private void BtnAddProfile_Click(object sender, RoutedEventArgs e)
    {
        var profile = new MappingProfile { Name = $"配置 {_profiles.Count + 1}" };
        _profiles.Add(profile);
        _currentProfileIndex = _profiles.Count - 1;
        SaveProfiles();
        RefreshUi();
        UpdateStatus();
    }

    private void BtnRenameProfile_Click(object sender, RoutedEventArgs e)
    {
        var input = Microsoft.VisualBasic.Interaction.InputBox(
            "输入新名称:", "重命名配置", CurrentProfile.Name);
        if (!string.IsNullOrWhiteSpace(input))
        {
            CurrentProfile.Name = input.Trim();
            SaveProfiles();
            RefreshUi();
            UpdateStatus();
        }
    }

    private void BtnDeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_profiles.Count <= 1)
        {
            TxtAddHint.Text = "⚠ 至少保留一个配置";
            _ = ClearHintAfterDelay(2000);
            return;
        }

        var result = MessageBox.Show(
            $"确定要删除配置「{CurrentProfile.Name}」吗？",
            "删除确认", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            _profiles.RemoveAt(_currentProfileIndex);
            if (_currentProfileIndex >= _profiles.Count)
                _currentProfileIndex = _profiles.Count - 1;
            SaveProfiles();
            RefreshUi();
            UpdateStatus();
        }
    }

    // ── Global keyboard hook handler ──────────────────────────

    /// <summary>Returns true to block the key from reaching other apps.</summary>
    private bool OnKeyPressed(int vkCode)
    {
        // ESC during position-picking cancels the operation
        if (vkCode == VK_ESCAPE && _addStep == AddStep.WaitingForPosition)
        {
            Dispatcher.Invoke(() =>
            {
                _overlayWindow.ExitPickMode();
                this.WindowState = WindowState.Normal;
                this.Activate();
                CancelAddFlow();
            });
            return true; // block ESC
        }

        // SPACE: cycle to next profile (always available, even when disabled)
        if (vkCode == VK_SPACE && _addStep == AddStep.Idle && _profiles.Count > 1)
        {
            Dispatcher.Invoke(() =>
            {
                int next = (_currentProfileIndex + 1) % _profiles.Count;
                SwitchToProfile(next);
                TxtAddHint.Text = $"✅ 已切换到「{CurrentProfile.Name}」";
                _ = ClearHintAfterDelay(2000);
            });
            return true; // block Space — consumed for profile switching
        }

        // Don't fire mappings while disabled or adding/picking
        if (!_isGlobalEnabled || _addStep != AddStep.Idle)
        {
            DiagnosticLog.Write(
                $"[MainWindow] Key ignored: vkCode={vkCode}, enabled={_isGlobalEnabled}, step={_addStep}");
            return false;
        }

        // Anti-repeat
        if (_pressedKeys.Contains(vkCode)) return false;
        _pressedKeys.Add(vkCode);

        // Find matches for the active profile
        var matches = CurrentProfile.Mappings
            .Where(m => m.IsEnabled && m.KeyCode == vkCode)
            .ToList();

        DiagnosticLog.Write(
            $"[MainWindow] Key vkCode={vkCode}, matches={matches.Count}, stored=[{string.Join(",", CurrentProfile.Mappings.Select(m => m.KeyCode))}]");

        if (matches.Count == 0) return false;

        // Execute clicks on background thread
        Task.Run(() =>
        {
            foreach (var m in matches)
            {
                try { MouseSimulator.ClickAt(m.X, m.Y); }
                catch (Exception ex) { DiagnosticLog.Write($"[MainWindow] ClickAt error: {ex.Message}"); }
            }
        });

        // Cooldown
        Task.Delay(200).ContinueWith(_ => _pressedKeys.Remove(vkCode),
            TaskScheduler.Default);

        return false; // don't block the mapped key
    }

    // ── Add mapping flow ──────────────────────────────────────

    private void BtnAddMapping_Click(object sender, RoutedEventArgs e)
    {
        if (_addStep == AddStep.WaitingForKey || _addStep == AddStep.WaitingForPosition)
        {
            if (_addStep == AddStep.WaitingForPosition)
            {
                Dispatcher.Invoke(() => _overlayWindow.ExitPickMode());
                this.WindowState = WindowState.Normal;
                this.Activate();
            }
            CancelAddFlow();
            return;
        }

        if (_addStep != AddStep.Idle) return;

        _addStep = AddStep.WaitingForKey;
        _pendingMapping = null;
        BtnAddMapping.Content = "❌ 取消添加";
        BtnAddMapping.Background = new SolidColorBrush(Color.FromRgb(0xE7, 0x4C, 0x3C));
        TxtAddHint.Text = "⌨ 请按下一个要绑定的键... (或点击「取消添加」/按 ESC)";
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_addStep != AddStep.WaitingForKey) return;

        if (e.Key == Key.Escape)
        {
            CancelAddFlow();
            e.Handled = true;
            return;
        }

        // Ignore modifier-only / Space (reserved for profile switch)
        if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl ||
            e.Key == Key.LeftAlt || e.Key == Key.RightAlt ||
            e.Key == Key.LeftShift || e.Key == Key.RightShift ||
            e.Key == Key.LWin || e.Key == Key.RWin ||
            e.Key == Key.System || e.Key == Key.Space)
            return;

        e.Handled = true;

        int vkCode = KeyInterop.VirtualKeyFromKey(e.Key);
        string keyName = GetKeyDisplayName(e.Key, vkCode);
        DiagnosticLog.Write(
            $"[MainWindow] Binding key: WpfKey={e.Key}, vkCode={vkCode}, keyName={keyName}");

        if (CurrentProfile.Mappings.Any(m => m.KeyCode == vkCode))
        {
            TxtAddHint.Text = $"⚠ 键 [{keyName}] 已绑定过，将创建第二个映射。点击屏幕选取位置...";
        }

        _pendingMapping = new KeyMapping
        {
            KeyCode = vkCode,
            KeyName = keyName,
            X = 0, Y = 0
        };

        _addStep = AddStep.WaitingForPosition;
        TxtAddHint.Text = $"🎯 键 [{keyName}] 已绑定，现在请点击屏幕选择鼠标点击位置...";

        this.WindowState = WindowState.Minimized;
        _overlayWindow.EnterPickMode();
    }

    private void OnPositionPicked(int x, int y)
    {
        Dispatcher.Invoke(() =>
        {
            this.WindowState = WindowState.Normal;
            this.Activate();

            if (_pickTarget != null)
            {
                _pickTarget.X = x;
                _pickTarget.Y = y;
                _pickTarget = null;
                SaveProfiles();
                RefreshUi();
                TxtAddHint.Text = $"✅ 已更新映射位置 → ({x}, {y})";
                _addStep = AddStep.Idle;
                ResetAddButton();
            }
            else if (_pendingMapping != null)
            {
                _pendingMapping.X = x;
                _pendingMapping.Y = y;
                CurrentProfile.Mappings.Add(_pendingMapping);
                _pendingMapping = null;
                SaveProfiles();
                RefreshUi();
                TxtAddHint.Text = $"✅ 新映射已添加！({x}, {y})";
                _addStep = AddStep.Idle;
                ResetAddButton();
            }

            _ = ClearHintAfterDelay(4000);
        });
    }

    private void OnPickCancelled()
    {
        Dispatcher.Invoke(() =>
        {
            this.WindowState = WindowState.Normal;
            this.Activate();
            CancelAddFlow();
        });
    }

    private void CancelAddFlow()
    {
        _addStep = AddStep.Idle;
        _pendingMapping = null;
        _pickTarget = null;
        ResetAddButton();
        TxtAddHint.Text = "";
        _overlayWindow.ExitPickMode();
    }

    private void ResetAddButton()
    {
        BtnAddMapping.Content = "➕ 添加新映射";
        BtnAddMapping.Background = new SolidColorBrush(Color.FromRgb(0x27, 0xAE, 0x60));
    }

    private async Task ClearHintAfterDelay(int ms = 4000)
    {
        await Task.Delay(ms);
        Dispatcher.Invoke(() =>
        {
            if (_addStep == AddStep.Idle)
                TxtAddHint.Text = "";
        });
    }

    // ── Mapping actions ───────────────────────────────────────

    private void BtnPickPosition_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is KeyMapping mapping)
        {
            if (_addStep != AddStep.Idle) return;

            _pickTarget = mapping;
            _addStep = AddStep.WaitingForPosition;
            TxtAddHint.Text = $"🎯 为键 [{mapping.KeyName}] 选取新位置...";

            this.WindowState = WindowState.Minimized;
            _overlayWindow.EnterPickMode();
        }
    }

    private void BtnDeleteMapping_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is KeyMapping mapping)
        {
            CurrentProfile.Mappings.Remove(mapping);
            SaveProfiles();
            RefreshUi();
            UpdateStatus();
        }
    }

    private void MappingEnable_Changed(object sender, RoutedEventArgs e)
    {
        SaveProfiles();
        if (_isOverlayVisible)
            _overlayWindow.RefreshMarkers(CurrentProfile.Mappings);
    }

    private void MappingListView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_addStep == AddStep.WaitingForKey)
            OnWindowPreviewKeyDown(sender, e);
    }

    // ── Window close ──────────────────────────────────────────

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _flashCts?.Cancel();
        _keyboardHook.Uninstall();
        _keyboardHook.Dispose();
        _overlayWindow.ForceClose();
        SaveProfiles();
    }

    // ── Key display name helper ───────────────────────────────

    private static string GetKeyDisplayName(Key key, int vkCode)
    {
        return key switch
        {
            Key.Oem1 => ";",
            Key.Oem2 => "/",
            Key.Oem3 => "`",
            Key.Oem4 => "[",
            Key.Oem5 => "\\",
            Key.Oem6 => "]",
            Key.Oem7 => "'",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            Key.Tab => "Tab",
            Key.Return => "Enter",
            Key.Back => "Backspace",
            Key.Capital => "CapsLock",
            Key.Space => "Space",
            Key.D0 => "0", Key.D1 => "1", Key.D2 => "2", Key.D3 => "3", Key.D4 => "4",
            Key.D5 => "5", Key.D6 => "6", Key.D7 => "7", Key.D8 => "8", Key.D9 => "9",
            Key.NumPad0 => "Num0", Key.NumPad1 => "Num1", Key.NumPad2 => "Num2",
            Key.NumPad3 => "Num3", Key.NumPad4 => "Num4", Key.NumPad5 => "Num5",
            Key.NumPad6 => "Num6", Key.NumPad7 => "Num7", Key.NumPad8 => "Num8",
            Key.NumPad9 => "Num9",
            Key.Multiply => "Num*", Key.Add => "Num+", Key.Subtract => "Num-",
            Key.Decimal => "Num.", Key.Divide => "Num/",
            Key.PageUp => "PgUp", Key.PageDown => "PgDn",
            Key.PrintScreen => "PrtSc", Key.Scroll => "ScrLk", Key.Pause => "Pause",
            _ => key.ToString()
        };
    }
}
