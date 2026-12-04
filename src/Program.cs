using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace LiteDash
{
    public class AppShortcut
    {
        public string Name = "";
        public string Path = "";
    }

    public class AppSettings
    {
        public string UserName = Environment.UserName;
        public string CityLabel = "Gwalior";
        public double Latitude = 26.2183;
        public double Longitude = 78.1828;
        public string NoteText = "";
        public double WindowLeft = -1;
        public double WindowTop = 48;
        public bool NoteOpen = false;
        public bool TimerOpen = false;
        public bool AppsOpen = false;
        public bool CompactMode = false;
        public int GlassOpacity = 85;
        public bool Use24Hour = false;
        public bool Draggable = true;
        public List<AppShortcut> Apps = new List<AppShortcut>();
    }

    internal static class NativeMethods
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        public static void SendMediaKey(byte vk)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 2, UIntPtr.Zero);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [StructLayout(LayoutKind.Sequential)]
        public struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        public static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

        public static void ApplyRoundRegion(IntPtr hwnd, int width, int height, int radius)
        {
            if (width <= 0 || height <= 0) return;
            IntPtr rgn = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
            SetWindowRgn(hwnd, rgn, true);
        }

        [DllImport("user32.dll")]
        public static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        public static void EnableBlur(IntPtr hwnd)
        {
            var accent = new AccentPolicy { AccentState = 3, AccentFlags = 2, GradientColor = 0 };
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = 19,
                    Data = ptr,
                    SizeOfData = size
                };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
    }

    public class LiteDashWindow : Window
    {
        private readonly AppSettings _settings;
        private readonly string _settingsPath;
        private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        private readonly PerformanceCounter _cpuCounter;
        private readonly DispatcherTimer _tickTimer;
        private readonly DispatcherTimer _vitalsTimer;
        private readonly DispatcherTimer _wallpaperTimer;
        private readonly DispatcherTimer _weatherTimer;

        private Border _shell;
        private Border _accentLine;
        private TextBlock _dateText;
        private TextBlock _timeText;
        private TextBlock _ampmText;
        private TextBlock _greetingText;
        private StackPanel _mainRoot;
        private StackPanel _settingsRoot;
        private System.Windows.Controls.TextBox _setNameBox;
        private System.Windows.Controls.TextBox _setLocBox;
        private System.Windows.Shapes.Path _settingsIcon;

        private TextBlock _weatherMainText;
        private TextBlock _weatherSubText;
        private TextBlock _batPctText;
        private WpfRectangle _batFill;
        private System.Windows.Shapes.Path _batBolt;

        private TextBlock _cpuValText, _ramValText, _ssdValText, _ssdLblText;
        private TextBlock _cpuSubText, _ramSubText, _ssdSubText;
        private Border _cpuFill, _ramFill, _ssdFill;
        private ScaleTransform _cpuScale, _ramScale, _ssdScale;
        private StackPanel _compactTimerWrap;
        private Border _compactTimerTrack, _compactTimerFill;
        private TextBlock _compactTimerText;
        private ScaleTransform _compactTimerScale;
        private Border _ssdTile;

        private System.Windows.Shapes.Path _noteChevron, _noteEditIcon;
        private Border _noteContentWrap, _noteEditBtn;
        private ScrollViewer _noteScroll;
        private StackPanel _noteDisplayStack;
        private System.Windows.Controls.TextBox _noteEditor;
        private StackPanel _bodySection;
        private Border _bodyWrap;
        private TranslateTransform _bodySlide;
        private int _compactAnimToken = 0;
        private Border _forecastWrap;
        private Grid _forecastGrid;
        private bool _forecastOpen = false;
        private ToggleSwitch _set24hToggle;
        private ToggleSwitch _setDragToggle;
        private ToggleSwitch _setCompactToggle;
        private ToggleSwitch _setStartupToggle;
        private Border _opTrack;
        private Border _opFill;
        private Border _opThumb;
        private bool _opDragging = false;
        private TextBlock _setOpacityLbl;
        private WpfRectangle _grainRect;

        private class ToggleSwitch
        {
            public Grid Root;
            public Border Track;
            public Border Knob;
            public TranslateTransform KnobTrans;
            public bool IsChecked;
        }

        private System.Windows.Shapes.Path _timerChevron;
        private Border _timerContentWrap;
        private TextBlock _hrDisplay, _minDisplay, _secDisplay;
        private System.Windows.Controls.TextBox _hrEditor, _minEditor, _secEditor;
        private TextBlock _btnStart;
        private TextBlock _boostBtn;
        private bool _isCleaning = false;
        private System.Windows.Shapes.Path _appsChevron;
        private Border _appsContentWrap;
        private System.Windows.Controls.Primitives.UniformGrid _appsGrid;
        private Border _noteCard;
        private TextBlock _btnPlus;
        private TextBlock _btnReset;
        private StackPanel _pickerRoot;
        private StackPanel _pickerList;
        private System.Windows.Controls.TextBox _pickerSearch;
        private List<KeyValuePair<string, string>> _allShortcuts = new List<KeyValuePair<string, string>>();

        private int _timerSeconds = 300;
        private int _timerTotal = 300;
        private bool _timerRunning = false;
        private DateTime _lastWallpaperWrite = DateTime.MinValue;
        private WpfColor _panelBg = WpfColor.FromRgb(18, 22, 28);
        private WpfColor _panelFg = WpfColor.FromRgb(245, 248, 252);
        private WpfColor _panelAcc = WpfColor.FromRgb(120, 190, 255);

        private System.Windows.Forms.NotifyIcon _trayIcon;
        private readonly WpfFontFamily _uiFont;
        private readonly WpfFontFamily _monoFont;

        public LiteDashWindow(AppSettings settings, string settingsPath)
        {
            _settings = settings;
            _settingsPath = settingsPath;
            _uiFont = PickFont("SF Pro Display", "Segoe UI");
            _monoFont = PickFont("Cascadia Mono", "Consolas");

            _http.DefaultRequestHeaders.UserAgent.ParseAdd("LiteDash/1.0");
            try { _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true); _cpuCounter.NextValue(); }
            catch { _cpuCounter = null; }

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            Width = 300;
            SizeToContent = SizeToContent.Height;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            double workW = SystemParameters.WorkArea.Width;
            double left = _settings.WindowLeft >= 0 ? _settings.WindowLeft : Math.Max(16, workW - 322);
            double top = _settings.WindowTop >= 0 ? _settings.WindowTop : 48;
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth - 300;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight - 120;
            Left = Math.Max(vLeft, Math.Min(vRight, left));
            Top = Math.Max(vTop, Math.Min(vBottom, top));

            BuildUI();
            SetupTray();

            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_TOOLWINDOW);
                NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            };

            Focusable = true;
            Deactivated += (s, e) =>
            {
                if (_noteEditor != null && _noteEditor.Visibility == Visibility.Visible) CommitNote();
                CommitAllTimerParts();
            };
            MouseLeftButtonDown += (s, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed && !(e.OriginalSource is System.Windows.Controls.TextBox))
                {
                    Focus();
                    if (!_settings.Draggable) return;
                    try { DragMove(); } catch { }
                    _settings.WindowLeft = Left;
                    _settings.WindowTop = Top;
                    SaveSettings();
                }
            };

            _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _tickTimer.Tick += (s, e) => OnSecondTick();
            _tickTimer.Start();

            _vitalsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _vitalsTimer.Tick += (s, e) => UpdateVitals();
            _vitalsTimer.Start();

            _wallpaperTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _wallpaperTimer.Tick += (s, e) => CheckWallpaperPalette();
            _wallpaperTimer.Start();

            _weatherTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
            _weatherTimer.Tick += async (s, e) => await FetchWeatherAsync();
            _weatherTimer.Start();

            CheckWallpaperPalette(true);
            OnSecondTick();
            UpdateVitals();
            Task.Run(() => FetchWeatherAsync());
        }

        private static WpfFontFamily PickFont(string preferred, string fallback)
        {
            foreach (var f in Fonts.SystemFontFamilies)
                if (string.Equals(f.Source, preferred, StringComparison.OrdinalIgnoreCase))
                    return new WpfFontFamily(preferred);
            return new WpfFontFamily(fallback);
        }

        private void BuildUI()
        {
            _shell = new Border
            {
                CornerRadius = new CornerRadius(20),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(24, 24, 24, 22)
            };

            _mainRoot = new StackPanel();
            var root = _mainRoot;

            // 1. Header Date + Settings Icon + Clock + Greeting
            var topBar = new Grid { VerticalAlignment = VerticalAlignment.Center };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dateRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _accentLine = new Border { Width = 16, Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            _dateText = new TextBlock { FontFamily = _uiFont, FontSize = 10, FontWeight = FontWeights.SemiBold };
            dateRow.Children.Add(_accentLine);
            dateRow.Children.Add(_dateText);
            Grid.SetColumn(dateRow, 0);

            var settingsBtn = new Border { Background = new SolidColorBrush(WpfColor.FromArgb(1, 0, 0, 0)), Padding = new Thickness(4), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Settings" };
            _settingsIcon = new System.Windows.Shapes.Path
            {
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.5,
                Data = Geometry.Parse("M 12,15.5 A 3.5,3.5 0 1 1 12,8.5 A 3.5,3.5 0 1 1 12,15.5 M 19.4,15 A 1.65,1.65 0 0 0 19.7,16.8 L 19.8,16.9 A 2,2 0 1 1 17,19.7 L 16.9,19.6 A 1.65,1.65 0 0 0 15,19.3 A 1.65,1.65 0 0 0 14,20.8 V 21 A 2,2 0 1 1 10,21 V 20.9 A 1.65,1.65 0 0 0 9,19.4 A 1.65,1.65 0 0 0 7.2,19.7 L 7.1,19.8 A 2,2 0 1 1 4.3,17 L 4.4,16.9 A 1.65,1.65 0 0 0 4.7,15 A 1.65,1.65 0 0 0 3.2,14 H 3 A 2,2 0 1 1 3,10 H 3.1 A 1.65,1.65 0 0 0 4.6,9 A 1.65,1.65 0 0 0 4.3,7.2 L 4.2,7.1 A 2,2 0 1 1 7,4.3 L 7.1,4.4 A 1.65,1.65 0 0 0 9,4.7 H 9 A 1.65,1.65 0 0 0 10,3.2 V 3 A 2,2 0 1 1 14,3 V 3.1 A 1.65,1.65 0 0 0 15,4.6 A 1.65,1.65 0 0 0 16.8,4.3 L 16.9,4.2 A 2,2 0 1 1 19.7,7 L 19.6,7.1 A 1.65,1.65 0 0 0 19.3,9 V 9 A 1.65,1.65 0 0 0 20.8,10 H 21 A 2,2 0 1 1 21,14 H 20.9 A 1.65,1.65 0 0 0 19.4,15 Z")
            };
            settingsBtn.Child = _settingsIcon;
            settingsBtn.MouseEnter += (s, e) => { settingsBtn.Opacity = 0.7; };
            settingsBtn.MouseLeave += (s, e) => { settingsBtn.Opacity = 1.0; };
            settingsBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; Keyboard.ClearFocus(); Focus(); OpenSettingsView(); };
            Grid.SetColumn(settingsBtn, 1);

            var hitBrush = new SolidColorBrush(WpfColor.FromArgb(1, 0, 0, 0));
            var topHeaderWrap = new StackPanel { Background = hitBrush };
            topHeaderWrap.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    _settings.CompactMode = !_settings.CompactMode;
                    ApplyCompactMode();
                    SaveSettings();
                }
            };

            topBar.Children.Add(dateRow);
            topBar.Children.Add(settingsBtn);
            topHeaderWrap.Children.Add(topBar);

            var clockRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 2) };
            _timeText = new TextBlock { FontFamily = _uiFont, FontSize = 48, FontWeight = FontWeights.ExtraLight, Margin = new Thickness(-2, 0, 0, 0) };
            _ampmText = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(6, 12, 0, 0) };
            clockRow.Children.Add(_timeText);
            clockRow.Children.Add(_ampmText);
            topHeaderWrap.Children.Add(clockRow);

            _greetingText = new TextBlock { FontFamily = _uiFont, FontSize = 13, FontWeight = FontWeights.Normal, Margin = new Thickness(0, 0, 0, 14) };
            topHeaderWrap.Children.Add(_greetingText);
            root.Children.Add(topHeaderWrap);
            root.Children.Add(MakeDivider());

            // 2. Weather + Battery
            var weatherGrid = new Grid { Margin = new Thickness(0, 14, 0, 10), Background = hitBrush, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Click for 3-day forecast" };
            weatherGrid.MouseEnter += (s, e) => { weatherGrid.Opacity = 0.85; };
            weatherGrid.MouseLeave += (s, e) => { weatherGrid.Opacity = 1.0; };
            weatherGrid.MouseLeftButtonDown += async (s, e) =>
            {
                e.Handled = true;
                Focus();
                _forecastOpen = !_forecastOpen;
                AnimateSection(_forecastWrap, _forecastOpen ? 92 : 0, _forecastOpen);
                await FetchWeatherAsync();
            };
            weatherGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            weatherGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var weatherLeft = new StackPanel();
            _weatherMainText = new TextBlock { FontFamily = _uiFont, FontSize = 14, FontWeight = FontWeights.SemiBold, Text = "Syncing..." };
            _weatherSubText = new TextBlock { FontFamily = _uiFont, FontSize = 10, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 3, 0, 0), Text = _settings.CityLabel + " · Tap for forecast" };
            weatherLeft.Children.Add(_weatherMainText);
            weatherLeft.Children.Add(_weatherSubText);
            Grid.SetColumn(weatherLeft, 0);

            var batPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
            _batBolt = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 5,0 L 0,6 L 4,6 L 2,11 L 8,4 L 4,4 Z"), Margin = new Thickness(0, 1, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            var batBox = new Grid { Width = 22, Height = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
            var batOutline = new Border { Width = 20, Height = 11, CornerRadius = new CornerRadius(2.5), BorderThickness = new Thickness(1.2), HorizontalAlignment = HorizontalAlignment.Left };
            _batFill = new WpfRectangle { Width = 12, Height = 7, RadiusX = 1, RadiusY = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
            var batTip = new Border { Width = 2, Height = 5, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            batOutline.Tag = "fgBorder";
            batTip.Tag = "fgFill";
            batBox.Children.Add(batOutline);
            batBox.Children.Add(_batFill);
            batBox.Children.Add(batTip);
            _batPctText = new TextBlock { FontFamily = _monoFont, FontSize = 10.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            batPanel.Children.Add(_batBolt);
            batPanel.Children.Add(batBox);
            batPanel.Children.Add(_batPctText);
            Grid.SetColumn(batPanel, 1);

            weatherGrid.Children.Add(weatherLeft);
            weatherGrid.Children.Add(batPanel);
            root.Children.Add(weatherGrid);

            _forecastGrid = new Grid();
            _forecastGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _forecastGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _forecastGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _forecastGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _forecastGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var forecastDrawer = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 0, 12),
                Tag = "tile",
                Child = _forecastGrid
            };
            _forecastWrap = new Border { Height = 0, Opacity = 0, ClipToBounds = true, Child = forecastDrawer };
            root.Children.Add(_forecastWrap);

            _bodySection = new StackPanel();
            _bodySection.Children.Add(MakeDivider());

            // 3. System Vitals + minimal borderless Boost action
            var vitalsHdrGrid = new Grid { Margin = new Thickness(0, 12, 0, 9) };
            vitalsHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            vitalsHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var vitalsHdr = new TextBlock { FontFamily = _uiFont, FontSize = 9.5, FontWeight = FontWeights.Bold, Text = "VITALS", VerticalAlignment = VerticalAlignment.Center, Tag = "hdr" };
            _boostBtn = new TextBlock { FontFamily = _uiFont, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Text = "✦ Boost", Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new WpfPoint(0.5, 0.5), ToolTip = "Sweep temporary files to boost free space", Tag = "dim" };
            _boostBtn.MouseEnter += (s, e) => { _boostBtn.Foreground = new SolidColorBrush(_panelAcc); };
            _boostBtn.MouseLeave += (s, e) => { _boostBtn.Foreground = new SolidColorBrush(WpfColor.FromArgb(150, _panelFg.R, _panelFg.G, _panelFg.B)); };
            _boostBtn.MouseLeftButtonDown += async (s, e) => { e.Handled = true; Focus(); await CleanTempAsync(); };
            Grid.SetColumn(vitalsHdr, 0);
            Grid.SetColumn(_boostBtn, 1);
            vitalsHdrGrid.Children.Add(vitalsHdr);
            vitalsHdrGrid.Children.Add(_boostBtn);
            _bodySection.Children.Add(vitalsHdrGrid);

            var vitalsGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            for (int i = 0; i < 3; i++)
            {
                vitalsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                if (i < 2) vitalsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            }

            TextBlock cpuLbl, ramLbl;
            vitalsGrid.Children.Add(MakeVitalColumn("CPU", out _cpuValText, out _cpuSubText, out cpuLbl, out _cpuFill, out _cpuScale, 0));
            vitalsGrid.Children.Add(MakeVitalColumn("MEMORY", out _ramValText, out _ramSubText, out ramLbl, out _ramFill, out _ramScale, 2));
            _ssdTile = MakeVitalColumn("DISK C:", out _ssdValText, out _ssdSubText, out _ssdLblText, out _ssdFill, out _ssdScale, 4);
            _ssdTile.Cursor = System.Windows.Input.Cursors.Hand;
            _ssdTile.ToolTip = "Click to clean temp files";
            _ssdTile.MouseEnter += (s, e) => { _ssdTile.Opacity = 0.75; if (!_isCleaning) _ssdLblText.Text = "CLEAN TEMP"; };
            _ssdTile.MouseLeave += (s, e) => { _ssdTile.Opacity = 1.0; if (!_isCleaning) _ssdLblText.Text = "DISK C:"; };
            _ssdTile.MouseLeftButtonDown += async (s, e) => { e.Handled = true; Focus(); await CleanTempAsync(); };
            vitalsGrid.Children.Add(_ssdTile);
            _bodySection.Children.Add(vitalsGrid);
            _bodySection.Children.Add(MakeDivider());

            // 4. Collapsible Notes
            var noteHdrGrid = new Grid { Margin = new Thickness(0, 12, 0, 0), Background = hitBrush, Cursor = System.Windows.Input.Cursors.Hand };
            noteHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            noteHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            noteHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var noteHdr = new TextBlock { FontFamily = _uiFont, FontSize = 9.5, FontWeight = FontWeights.Bold, Text = "NOTES", VerticalAlignment = VerticalAlignment.Center };
            noteHdr.Tag = "hdr";

            _noteEditBtn = new Border { Background = hitBrush, Padding = new Thickness(6, 2, 8, 2), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Edit notes", VerticalAlignment = VerticalAlignment.Center, Visibility = _settings.NoteOpen ? Visibility.Visible : Visibility.Collapsed };
            _noteEditIcon = new System.Windows.Shapes.Path
            {
                Width = 11,
                Height = 11,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.4,
                Tag = "accStroke",
                Data = Geometry.Parse("M 11,2.5 L 13.5,5 L 5,13.5 L 2,14 L 2.5,11 Z M 9.5,4 L 12,6.5")
            };
            _noteEditBtn.Child = _noteEditIcon;
            _noteEditBtn.MouseEnter += (s, e) => { _noteEditIcon.Stroke = new SolidColorBrush(_panelAcc); };
            _noteEditBtn.MouseLeave += (s, e) =>
            {
                if (_noteEditor != null && _noteEditor.Visibility == Visibility.Visible)
                    _noteEditIcon.Stroke = new SolidColorBrush(_panelAcc);
                else
                    _noteEditIcon.Stroke = new SolidColorBrush(WpfColor.FromArgb(215, _panelFg.R, _panelFg.G, _panelFg.B));
            };
            _noteEditBtn.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (_noteEditor.Visibility == Visibility.Visible)
                    CommitNote();
                else
                    BeginEditNote();
            };

            _noteChevron = MakeChevron(_settings.NoteOpen);
            Grid.SetColumn(noteHdr, 0);
            Grid.SetColumn(_noteEditBtn, 1);
            Grid.SetColumn(_noteChevron, 2);
            noteHdrGrid.Children.Add(noteHdr);
            noteHdrGrid.Children.Add(_noteEditBtn);
            noteHdrGrid.Children.Add(_noteChevron);
            noteHdrGrid.MouseEnter += (s, e) => { noteHdrGrid.Opacity = 0.75; };
            noteHdrGrid.MouseLeave += (s, e) => { noteHdrGrid.Opacity = 1.0; };
            noteHdrGrid.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                CommitNote();
                Keyboard.ClearFocus();
                Focus();
                _settings.NoteOpen = !_settings.NoteOpen;
                SaveSettings();
                if (_noteEditBtn != null) _noteEditBtn.Visibility = _settings.NoteOpen ? Visibility.Visible : Visibility.Collapsed;
                AnimateSection(_noteContentWrap, _settings.NoteOpen ? 92 : 0, _settings.NoteOpen);
                UpdateChevron(_noteChevron, _settings.NoteOpen);
            };
            _bodySection.Children.Add(noteHdrGrid);

            _noteContentWrap = new Border { Height = _settings.NoteOpen ? 92 : 0, ClipToBounds = true, Margin = new Thickness(0, 8, 0, 4) };
            _noteCard = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(12, 9, 12, 9), Height = 82, Cursor = System.Windows.Input.Cursors.IBeam };
            _noteCard.Tag = "tile";
            var noteInner = new Grid();
            _noteDisplayStack = new StackPanel();
            _noteScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly, Content = _noteDisplayStack };
            _noteEditor = new System.Windows.Controls.TextBox
            {
                FontFamily = _uiFont,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                Visibility = Visibility.Collapsed
            };
            _noteCard.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                BeginEditNote();
            };
            _noteEditor.LostFocus += (s, e) => CommitNote();
            _noteEditor.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; CommitNote(); }
                else if (e.Key == Key.Escape)
                {
                    _noteEditor.Visibility = Visibility.Collapsed;
                    _noteScroll.Visibility = Visibility.Visible;
                    _noteDisplayStack.Visibility = Visibility.Visible;
                    _noteCard.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(26, _panelFg.R, _panelFg.G, _panelFg.B));
                    if (_noteEditIcon != null) _noteEditIcon.Stroke = new SolidColorBrush(WpfColor.FromArgb(215, _panelFg.R, _panelFg.G, _panelFg.B));
                }
            };
            noteInner.Children.Add(_noteScroll);
            noteInner.Children.Add(_noteEditor);
            _noteCard.Child = noteInner;
            _noteContentWrap.Child = _noteCard;
            _bodySection.Children.Add(_noteContentWrap);
            _bodySection.Children.Add(MakeDivider());

            // 5. Collapsible Timer
            var timerHdrGrid = new Grid { Margin = new Thickness(0, 12, 0, 0), Background = hitBrush, Cursor = System.Windows.Input.Cursors.Hand };
            timerHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            timerHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var timerHdr = new TextBlock { FontFamily = _uiFont, FontSize = 9.5, FontWeight = FontWeights.Bold, Text = "TIMER", VerticalAlignment = VerticalAlignment.Center };
            timerHdr.Tag = "hdr";
            _timerChevron = MakeChevron(_settings.TimerOpen);
            Grid.SetColumn(timerHdr, 0);
            Grid.SetColumn(_timerChevron, 1);
            timerHdrGrid.Children.Add(timerHdr);
            timerHdrGrid.Children.Add(_timerChevron);
            timerHdrGrid.MouseEnter += (s, e) => { timerHdrGrid.Opacity = 0.75; };
            timerHdrGrid.MouseLeave += (s, e) => { timerHdrGrid.Opacity = 1.0; };
            timerHdrGrid.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                CommitAllTimerParts();
                Keyboard.ClearFocus();
                Focus();
                _settings.TimerOpen = !_settings.TimerOpen;
                SaveSettings();
                AnimateSection(_timerContentWrap, _settings.TimerOpen ? 56 : 0, _settings.TimerOpen);
                UpdateChevron(_timerChevron, _settings.TimerOpen);
            };
            _bodySection.Children.Add(timerHdrGrid);

            _timerContentWrap = new Border { Height = _settings.TimerOpen ? 56 : 0, ClipToBounds = true, Margin = new Thickness(0, 10, 0, 0) };
            var timerStack = new StackPanel();
            var timerRow = new Grid();
            timerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            timerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            timerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var digitsPanel = new StackPanel { Orientation = Orientation.Horizontal };
            digitsPanel.Children.Add(MakeTimerSegment("HR", out _hrDisplay, out _hrEditor, "h"));
            digitsPanel.Children.Add(new TextBlock { Text = ":", FontFamily = _monoFont, FontSize = 20, Margin = new Thickness(2, 0, 2, 10), VerticalAlignment = VerticalAlignment.Top, Tag = "dim" });
            digitsPanel.Children.Add(MakeTimerSegment("MIN", out _minDisplay, out _minEditor, "m"));
            digitsPanel.Children.Add(new TextBlock { Text = ":", FontFamily = _monoFont, FontSize = 20, Margin = new Thickness(2, 0, 2, 10), VerticalAlignment = VerticalAlignment.Top, Tag = "dim" });
            digitsPanel.Children.Add(MakeTimerSegment("SEC", out _secDisplay, out _secEditor, "s"));
            Grid.SetColumn(digitsPanel, 0);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
            _btnStart = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.SemiBold, Text = "Start", Cursor = System.Windows.Input.Cursors.Hand };
            var startPill = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 10, 0), Cursor = System.Windows.Input.Cursors.Hand, Tag = "accPill", Child = _btnStart };
            startPill.MouseEnter += (s, e) => { startPill.Opacity = 0.8; };
            startPill.MouseLeave += (s, e) => { startPill.Opacity = 1.0; };
            startPill.MouseLeftButtonDown += (s, e) => { e.Handled = true; CommitAllTimerParts(); Keyboard.ClearFocus(); Focus(); _timerRunning = !_timerRunning; UpdateTimerUI(); };
            _btnPlus = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.SemiBold, Text = "+1m", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand, Tag = "fgSoft" };
            _btnPlus.MouseLeftButtonDown += (s, e) => { e.Handled = true; if (_timerRunning) return; CommitAllTimerParts(); Keyboard.ClearFocus(); Focus(); _timerSeconds += 60; _timerTotal = _timerSeconds; UpdateTimerUI(); };
            _btnReset = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.SemiBold, Text = "Reset", VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand, Tag = "fgSoft" };
            _btnReset.MouseEnter += (s, e) => { _btnReset.Opacity = 0.75; };
            _btnReset.MouseLeave += (s, e) => { _btnReset.Opacity = 1.0; };
            _btnReset.MouseLeftButtonDown += (s, e) => { e.Handled = true; CommitAllTimerParts(); Keyboard.ClearFocus(); Focus(); _timerRunning = false; _timerSeconds = _timerTotal; UpdateTimerUI(); };
            btnRow.Children.Add(startPill);
            btnRow.Children.Add(_btnPlus);
            btnRow.Children.Add(_btnReset);
            Grid.SetColumn(btnRow, 2);

            timerRow.Children.Add(digitsPanel);
            timerRow.Children.Add(btnRow);
            timerStack.Children.Add(timerRow);

            _timerContentWrap.Child = timerStack;
            _bodySection.Children.Add(_timerContentWrap);
            _bodySection.Children.Add(MakeDivider());

            // 6. Collapsible Minimal App Drawer
            var appsHdrGrid = new Grid { Margin = new Thickness(0, 12, 0, 0), Background = hitBrush, Cursor = System.Windows.Input.Cursors.Hand };
            appsHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appsHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var appsHdr = new TextBlock { FontFamily = _uiFont, FontSize = 9.5, FontWeight = FontWeights.Bold, Text = "APPS", VerticalAlignment = VerticalAlignment.Center, Tag = "hdr" };
            _appsChevron = MakeChevron(_settings.AppsOpen);
            Grid.SetColumn(appsHdr, 0);
            Grid.SetColumn(_appsChevron, 1);
            appsHdrGrid.Children.Add(appsHdr);
            appsHdrGrid.Children.Add(_appsChevron);
            appsHdrGrid.MouseEnter += (s, e) => { appsHdrGrid.Opacity = 0.75; };
            appsHdrGrid.MouseLeave += (s, e) => { appsHdrGrid.Opacity = 1.0; };
            appsHdrGrid.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                Keyboard.ClearFocus();
                Focus();
                _settings.AppsOpen = !_settings.AppsOpen;
                SaveSettings();
                AnimateSection(_appsContentWrap, _settings.AppsOpen ? GetAppsTargetHeight() : 0, _settings.AppsOpen);
                UpdateChevron(_appsChevron, _settings.AppsOpen);
            };
            _bodySection.Children.Add(appsHdrGrid);

            _appsGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            _appsContentWrap = new Border { Height = _settings.AppsOpen ? GetAppsTargetHeight() : 0, ClipToBounds = true, Margin = new Thickness(0, 10, 0, 0), AllowDrop = true, Child = _appsGrid };
            _appsContentWrap.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            _appsContentWrap.Drop += (s, e) =>
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null) return;
                foreach (var f in files) AddAppPath(f);
            };
            RebuildAppsUI();
            _bodySection.Children.Add(_appsContentWrap);
            _bodySlide = new TranslateTransform(0, 0);
            _bodySection.RenderTransform = _bodySlide;
            _bodyWrap = new Border { ClipToBounds = true, Child = _bodySection };
            root.Children.Add(_bodyWrap);
            ApplyCompactMode(false);
            UpdateNoteDisplay();

            _compactTimerWrap = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Click to expand timer" };
            _compactTimerWrap.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                _settings.CompactMode = false;
                _settings.TimerOpen = true;
                ApplyCompactMode();
                AnimateSection(_timerContentWrap, 56, true);
                UpdateChevron(_timerChevron, true);
                SaveSettings();
            };
            var compactTimerHdr = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            compactTimerHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            compactTimerHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var compactTimerLbl = new TextBlock { FontFamily = _uiFont, FontSize = 8, FontWeight = FontWeights.Bold, Text = "TIMER", VerticalAlignment = VerticalAlignment.Center, Tag = "dim" };
            _compactTimerText = new TextBlock { FontFamily = _monoFont, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Text = "00:00", VerticalAlignment = VerticalAlignment.Center, Tag = "accText" };
            Grid.SetColumn(compactTimerLbl, 0);
            Grid.SetColumn(_compactTimerText, 1);
            compactTimerHdr.Children.Add(compactTimerLbl);
            compactTimerHdr.Children.Add(_compactTimerText);

            _compactTimerScale = new ScaleTransform(1, 1);
            _compactTimerFill = new Border
            {
                Height = 2,
                CornerRadius = new CornerRadius(1),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                RenderTransformOrigin = new WpfPoint(0, 0.5),
                RenderTransform = _compactTimerScale
            };
            _compactTimerTrack = new Border
            {
                Height = 2,
                CornerRadius = new CornerRadius(1),
                Tag = "track",
                Child = _compactTimerFill
            };
            _compactTimerWrap.Children.Add(compactTimerHdr);
            _compactTimerWrap.Children.Add(_compactTimerTrack);
            root.Children.Add(_compactTimerWrap);

            BuildSettingsView();
            BuildPickerView();
            var outer = new Grid();
            outer.Children.Add(_mainRoot);
            outer.Children.Add(_settingsRoot);
            outer.Children.Add(_pickerRoot);

            var shellGrid = new Grid();
            _grainRect = new WpfRectangle
            {
                RadiusX = 20,
                RadiusY = 20,
                Fill = CreateGrainBrush(),
                Opacity = 0.04,
                IsHitTestVisible = false,
                Margin = new Thickness(-24, -24, -24, -22)
            };
            shellGrid.Children.Add(_grainRect);
            shellGrid.Children.Add(outer);

            _shell.Child = shellGrid;
            Content = _shell;
            UpdateTimerUI();
        }

        private static ImageBrush CreateGrainBrush()
        {
            const int size = 64;
            byte[] pixels = new byte[size * size * 4];
            var rng = new Random(42);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte v = (byte)rng.Next(0, 256);
                pixels[i] = v;
                pixels[i + 1] = v;
                pixels[i + 2] = v;
                pixels[i + 3] = 255;
            }
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
            return new ImageBrush(bmp) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, size, size), ViewportUnits = BrushMappingMode.Absolute };
        }

        private void BuildPickerView()
        {
            _pickerRoot = new StackPanel { Visibility = Visibility.Collapsed };
            var hdrGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hdr = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.Bold, Text = "ADD APP", VerticalAlignment = VerticalAlignment.Center, Tag = "hdr" };
            var closeBtn = new TextBlock { FontFamily = _uiFont, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Text = "Back", Cursor = System.Windows.Input.Cursors.Hand, Tag = "fgSoft" };
            closeBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; ClosePickerView(); };
            Grid.SetColumn(hdr, 0);
            Grid.SetColumn(closeBtn, 1);
            hdrGrid.Children.Add(hdr);
            hdrGrid.Children.Add(closeBtn);
            _pickerRoot.Children.Add(hdrGrid);
            _pickerRoot.Children.Add(MakeDivider());

            var searchGrid = new Grid();
            var searchHint = new TextBlock { FontFamily = _uiFont, FontSize = 11.5, Text = "Search apps...", VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Tag = "dim" };
            _pickerSearch = MakeSettingsInput();
            _pickerSearch.TextChanged += (s, e) =>
            {
                searchHint.Visibility = string.IsNullOrEmpty(_pickerSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
                RenderPickerList(_pickerSearch.Text);
            };
            searchGrid.Children.Add(searchHint);
            searchGrid.Children.Add(_pickerSearch);
            var searchWrap = WrapSettingsInput(searchGrid);
            searchWrap.Margin = new Thickness(0, 10, 0, 6);
            _pickerRoot.Children.Add(searchWrap);

            _pickerList = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
            var scroll = new ScrollViewer { MaxHeight = 250, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly, Content = _pickerList };
            _pickerRoot.Children.Add(scroll);
            _pickerRoot.Children.Add(MakeDivider());

            var browseBtn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 10, 0, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Left,
                Tag = "accPill",
                Child = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.SemiBold, Text = "Browse .exe or shortcut...", Tag = "accText" }
            };
            browseBtn.MouseEnter += (s, e) => { browseBtn.Opacity = 0.8; };
            browseBtn.MouseLeave += (s, e) => { browseBtn.Opacity = 1.0; };
            browseBtn.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Select App or Shortcut",
                    Filter = "Applications (*.exe;*.lnk)|*.exe;*.lnk|All Files (*.*)|*.*",
                    DereferenceLinks = false
                };
                if (dlg.ShowDialog() == true)
                {
                    AddAppPath(dlg.FileName);
                    ClosePickerView();
                }
            };
            _pickerRoot.Children.Add(browseBtn);
        }

        private void OpenPickerView()
        {
            var shortcuts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dirs = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            foreach (var d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var lnk in Directory.GetFiles(d, "*.lnk", SearchOption.AllDirectories))
                    {
                        string name = System.IO.Path.GetFileNameWithoutExtension(lnk);
                        if (name.IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (!shortcuts.ContainsKey(name)) shortcuts[name] = lnk;
                    }
                }
                catch { }
            }

            _allShortcuts = new List<KeyValuePair<string, string>>(shortcuts);
            _allShortcuts.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));
            _pickerSearch.Text = "";
            RenderPickerList("");

            SwitchView(_mainRoot, _pickerRoot);
            ApplyTheme();
            _pickerSearch.Focus();
        }

        private void RenderPickerList(string filter)
        {
            _pickerList.Children.Clear();
            string q = (filter ?? "").Trim();
            var rowFg = new SolidColorBrush(WpfColor.FromArgb(225, _panelFg.R, _panelFg.G, _panelFg.B));
            var rowHoverBg = new SolidColorBrush(WpfColor.FromArgb(26, _panelFg.R, _panelFg.G, _panelFg.B));
            var rowIdleBg = new SolidColorBrush(WpfColor.FromArgb(1, 0, 0, 0));
            foreach (var kv in _allShortcuts)
            {
                if (!string.IsNullOrEmpty(q) && kv.Key.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string appName = kv.Key;
                string appPath = kv.Value;
                var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 2), Background = rowIdleBg, Cursor = System.Windows.Input.Cursors.Hand };
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                var ico = ExtractAppIcon(appPath);
                if (ico != null) sp.Children.Add(new System.Windows.Controls.Image { Source = ico, Width = 16, Height = 16, Margin = new Thickness(0, 0, 9, 0) });
                sp.Children.Add(new TextBlock { FontFamily = _uiFont, FontSize = 11.5, Text = appName, Foreground = rowFg, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Tag = "fgSoft" });
                row.Child = sp;
                row.MouseEnter += (s, e) => { row.Background = rowHoverBg; };
                row.MouseLeave += (s, e) => { row.Background = rowIdleBg; };
                row.MouseLeftButtonDown += (s, e) => { e.Handled = true; AddAppPath(appPath); ClosePickerView(); };
                _pickerList.Children.Add(row);
            }
            if (_pickerList.Children.Count == 0)
            {
                _pickerList.Children.Add(new TextBlock
                {
                    FontFamily = _uiFont,
                    FontSize = 11,
                    Text = "No matching apps",
                    Foreground = new SolidColorBrush(WpfColor.FromArgb(145, _panelFg.R, _panelFg.G, _panelFg.B)),
                    Margin = new Thickness(6, 10, 6, 10)
                });
            }
        }

        private void ClosePickerView()
        {
            SwitchView(_pickerRoot, _mainRoot);
        }

        private void AddAppPath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;
            string name = System.IO.Path.GetFileNameWithoutExtension(filePath);
            if (name.Length > 24) name = name.Substring(0, 24);
            _settings.Apps.Add(new AppShortcut { Name = name, Path = filePath });
            SaveSettings();
            RebuildAppsUI();
            ApplyTheme();
            if (_settings.AppsOpen) AnimateSection(_appsContentWrap, GetAppsTargetHeight());
        }

        private void BuildSettingsView()
        {
            _settingsRoot = new StackPanel { Visibility = Visibility.Collapsed };

            var hdrGrid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hdr = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.Bold, Text = "SETTINGS", VerticalAlignment = VerticalAlignment.Center, Tag = "hdr" };
            var closeBtn = new TextBlock { FontFamily = _uiFont, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Text = "Done", Cursor = System.Windows.Input.Cursors.Hand, Tag = "fgSoft" };
            closeBtn.MouseLeftButtonDown += async (s, e) => { e.Handled = true; await SaveSettingsViewAsync(); };
            Grid.SetColumn(hdr, 0);
            Grid.SetColumn(closeBtn, 1);
            hdrGrid.Children.Add(hdr);
            hdrGrid.Children.Add(closeBtn);
            _settingsRoot.Children.Add(hdrGrid);
            _settingsRoot.Children.Add(MakeDivider());

            _settingsRoot.Children.Add(new TextBlock { FontFamily = _uiFont, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Text = "NAME", Margin = new Thickness(0, 14, 0, 6), Tag = "hdr" });
            _setNameBox = MakeSettingsInput();
            _setNameBox.KeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; await SaveSettingsViewAsync(); }
                else if (e.Key == Key.Escape) { e.Handled = true; CancelSettingsView(); }
            };
            _settingsRoot.Children.Add(WrapSettingsInput(_setNameBox));

            _settingsRoot.Children.Add(new TextBlock { FontFamily = _uiFont, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Text = "CITY OR POSTAL CODE", Margin = new Thickness(0, 14, 0, 6), Tag = "hdr" });
            _setLocBox = MakeSettingsInput();
            _setLocBox.KeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; await SaveSettingsViewAsync(); }
                else if (e.Key == Key.Escape) { e.Handled = true; CancelSettingsView(); }
            };
            _settingsRoot.Children.Add(WrapSettingsInput(_setLocBox));

            _set24hToggle = MakeToggleRow("24-hour clock", new Thickness(0, 14, 0, 6));
            _setDragToggle = MakeToggleRow("Allow dragging widget", new Thickness(0, 4, 0, 6));
            _setCompactToggle = MakeToggleRow("Compact mode (double-click header)", new Thickness(0, 4, 0, 6));
            _setStartupToggle = MakeToggleRow("Start with Windows", new Thickness(0, 4, 0, 12));
            _settingsRoot.Children.Add(_set24hToggle.Root);
            _settingsRoot.Children.Add(_setDragToggle.Root);
            _settingsRoot.Children.Add(_setCompactToggle.Root);
            _settingsRoot.Children.Add(_setStartupToggle.Root);

            var opRow = new Grid { Margin = new Thickness(0, 4, 0, 8) };
            opRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            opRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var opHdr = new TextBlock { FontFamily = _uiFont, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Text = "GLASS OPACITY", Tag = "hdr" };
            _setOpacityLbl = new TextBlock { FontFamily = _monoFont, FontSize = 9.5, Text = _settings.GlassOpacity + "%", Tag = "fgSoft" };
            Grid.SetColumn(opHdr, 0);
            Grid.SetColumn(_setOpacityLbl, 1);
            opRow.Children.Add(opHdr);
            opRow.Children.Add(_setOpacityLbl);
            _settingsRoot.Children.Add(opRow);

            var sliderHost = new Grid { Height = 20, Margin = new Thickness(0, 0, 0, 12), Background = new SolidColorBrush(WpfColor.FromArgb(1, 0, 0, 0)), Cursor = System.Windows.Input.Cursors.Hand };
            _opTrack = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Tag = "track" };
            _opFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            _opThumb = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Background = System.Windows.Media.Brushes.White };
            sliderHost.Children.Add(_opTrack);
            sliderHost.Children.Add(_opFill);
            sliderHost.Children.Add(_opThumb);
            sliderHost.MouseLeftButtonDown += (s, e) => { e.Handled = true; _opDragging = true; sliderHost.CaptureMouse(); UpdateOpacityFromPoint(e.GetPosition(sliderHost).X, sliderHost.ActualWidth); };
            sliderHost.MouseMove += (s, e) => { if (_opDragging) UpdateOpacityFromPoint(e.GetPosition(sliderHost).X, sliderHost.ActualWidth); };
            sliderHost.MouseLeftButtonUp += (s, e) => { if (_opDragging) { _opDragging = false; sliderHost.ReleaseMouseCapture(); } };
            _settingsRoot.Children.Add(sliderHost);
            _settingsRoot.Children.Add(MakeDivider());

            var actionsRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            actionsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var resetPos = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.Medium, Text = "Reset Position", Cursor = System.Windows.Input.Cursors.Hand, Tag = "fgSoft" };
            resetPos.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                Left = Math.Max(16, SystemParameters.WorkArea.Width - 322);
                Top = 48;
                _settings.WindowLeft = Left;
                _settings.WindowTop = Top;
                SaveSettings();
            };
            var quitApp = new TextBlock { FontFamily = _uiFont, FontSize = 11, FontWeight = FontWeights.SemiBold, Text = "Quit LiteDash", Cursor = System.Windows.Input.Cursors.Hand, Tag = "dim" };
            quitApp.MouseLeftButtonDown += (s, e) => { e.Handled = true; if (_trayIcon != null) _trayIcon.Visible = false; System.Windows.Application.Current.Shutdown(); };
            Grid.SetColumn(resetPos, 0);
            Grid.SetColumn(quitApp, 1);
            actionsRow.Children.Add(resetPos);
            actionsRow.Children.Add(quitApp);
            _settingsRoot.Children.Add(actionsRow);
        }

        private System.Windows.Controls.TextBox MakeSettingsInput()
        {
            return new System.Windows.Controls.TextBox
            {
                FontFamily = _uiFont,
                FontSize = 12.5,
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent
            };
        }

        private static Border WrapSettingsInput(UIElement child)
        {
            return new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 7), Tag = "tile", Child = child };
        }

        private ToggleSwitch MakeToggleRow(string label, Thickness margin)
        {
            var row = new Grid { Margin = margin, Background = new SolidColorBrush(WpfColor.FromArgb(1, 0, 0, 0)), Cursor = System.Windows.Input.Cursors.Hand };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lbl = new TextBlock { FontFamily = _uiFont, FontSize = 12, Text = label, VerticalAlignment = VerticalAlignment.Center, Tag = "fgSoft" };
            var track = new Border { Width = 34, Height = 18, CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center };
            var trans = new TranslateTransform(0, 0);
            var knob = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = System.Windows.Media.Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0), RenderTransform = trans };
            track.Child = knob;
            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(track, 1);
            row.Children.Add(lbl);
            row.Children.Add(track);
            var ts = new ToggleSwitch { Root = row, Track = track, Knob = knob, KnobTrans = trans };
            row.MouseLeftButtonDown += (s, e) => { e.Handled = true; SetToggleState(ts, !ts.IsChecked, true); };
            return ts;
        }

        private void SetToggleState(ToggleSwitch ts, bool val, bool animate)
        {
            if (ts == null) return;
            ts.IsChecked = val;
            double targetX = val ? 16 : 0;
            if (animate)
                ts.KnobTrans.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else
            {
                ts.KnobTrans.BeginAnimation(TranslateTransform.XProperty, null);
                ts.KnobTrans.X = targetX;
            }
            ts.Track.Background = val
                ? new SolidColorBrush(_panelAcc)
                : new SolidColorBrush(WpfColor.FromArgb(40, _panelFg.R, _panelFg.G, _panelFg.B));
        }

        private void UpdateOpacityFromPoint(double x, double width)
        {
            double w = width > 10 ? width : 250;
            double pct = Math.Max(0, Math.Min(100, Math.Round(100.0 * x / w)));
            _settings.GlassOpacity = (int)pct;
            _setOpacityLbl.Text = _settings.GlassOpacity + "%";
            UpdateOpacitySliderUI();
            ApplyTheme();
        }

        private void UpdateOpacitySliderUI()
        {
            if (_opFill == null || _opThumb == null) return;
            double w = 250.0;
            double pct = Math.Max(0, Math.Min(100, _settings.GlassOpacity)) / 100.0;
            _opFill.Width = Math.Max(0, w * pct);
            _opThumb.Margin = new Thickness(Math.Max(0, (w - 14) * pct), 0, 0, 0);
        }

        private void SwitchView(UIElement fromView, UIElement toView)
        {
            double fromH = ActualHeight;
            fromView.Visibility = Visibility.Collapsed;
            toView.Visibility = Visibility.Visible;
            toView.Measure(new System.Windows.Size(252, double.PositiveInfinity));
            double toH = Math.Max(120, toView.DesiredSize.Height + 48);

            if (fromH > 40 && Math.Abs(toH - fromH) > 2)
            {
                SizeToContent = SizeToContent.Manual;
                Height = fromH;
                var hAnim = new DoubleAnimation(fromH, toH, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                hAnim.Completed += (s, e) => { SizeToContent = SizeToContent.Height; };
                BeginAnimation(FrameworkElement.HeightProperty, hAnim);
            }
            AnimateViewIn(toView);
        }

        private static void AnimateViewIn(UIElement view)
        {
            var tt = new TranslateTransform(0, 8);
            view.RenderTransform = tt;
            view.Opacity = 0;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            view.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }

        private void CancelSettingsView()
        {
            SwitchView(_settingsRoot, _mainRoot);
            Keyboard.ClearFocus();
            Focus();
        }

        private void OpenSettingsView()
        {
            _setNameBox.Text = _settings.UserName;
            _setLocBox.Text = _settings.CityLabel;
            SetToggleState(_set24hToggle, _settings.Use24Hour, false);
            SetToggleState(_setDragToggle, _settings.Draggable, false);
            SetToggleState(_setCompactToggle, _settings.CompactMode, false);
            SetToggleState(_setStartupToggle, IsStartupEnabled(), false);
            _setOpacityLbl.Text = _settings.GlassOpacity + "%";
            UpdateOpacitySliderUI();
            SwitchView(_mainRoot, _settingsRoot);
        }

        private async Task SaveSettingsViewAsync()
        {
            string newName = (_setNameBox.Text ?? "").Trim();
            if (!string.IsNullOrEmpty(newName)) _settings.UserName = newName;
            _settings.Use24Hour = _set24hToggle.IsChecked;
            _settings.Draggable = _setDragToggle.IsChecked;
            _settings.CompactMode = _setCompactToggle.IsChecked;
            ApplyCompactMode();
            SetStartup(_setStartupToggle.IsChecked);

            string newLoc = (_setLocBox.Text ?? "").Trim();
            SwitchView(_settingsRoot, _mainRoot);
            Keyboard.ClearFocus();
            Focus();
            SaveSettings();
            OnSecondTick();

            if (!string.IsNullOrEmpty(newLoc) && !string.Equals(newLoc, _settings.CityLabel, StringComparison.OrdinalIgnoreCase))
            {
                await CommitLocationQueryAsync(newLoc);
            }
        }

        private StackPanel MakeTimerSegment(string label, out TextBlock display, out System.Windows.Controls.TextBox editor, string part)
        {
            var stack = new StackPanel { Width = 32, HorizontalAlignment = HorizontalAlignment.Center };
            var box = new Grid { Height = 28, Cursor = System.Windows.Input.Cursors.IBeam };
            var disp = new TextBlock { FontFamily = _monoFont, FontSize = 21, FontWeight = FontWeights.Normal, HorizontalAlignment = HorizontalAlignment.Center, Text = "00" };
            var ed = new System.Windows.Controls.TextBox
            {
                FontFamily = _monoFont,
                FontSize = 21,
                MaxLength = 2,
                TextAlignment = TextAlignment.Center,
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                Visibility = Visibility.Collapsed
            };
            box.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (_timerRunning) return;
                ed.Text = disp.Text;
                disp.Visibility = Visibility.Collapsed;
                ed.Visibility = Visibility.Visible;
                ed.Focus();
                ed.SelectAll();
            };
            ed.PreviewTextInput += (s, e) => { e.Handled = !Regex.IsMatch(e.Text, "^[0-9]+$"); };
            ed.LostFocus += (s, e) => CommitTimerPart(part, disp, ed);
            ed.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; CommitTimerPart(part, disp, ed); Keyboard.ClearFocus(); Focus(); }
                else if (e.Key == Key.Escape) { ed.Visibility = Visibility.Collapsed; disp.Visibility = Visibility.Visible; Keyboard.ClearFocus(); Focus(); }
            };
            box.Children.Add(disp);
            box.Children.Add(ed);
            var lbl = new TextBlock { FontFamily = _uiFont, FontSize = 8, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Text = label, Tag = "hdr" };
            stack.Children.Add(box);
            stack.Children.Add(lbl);
            display = disp;
            editor = ed;
            return stack;
        }

        private void ApplyCompactMode(bool animate = true)
        {
            UpdateCompactTimerBar();
            if (_bodyWrap == null || _bodySection == null) return;
            _compactAnimToken++;
            int token = _compactAnimToken;

            if (!animate)
            {
                _bodyWrap.BeginAnimation(FrameworkElement.HeightProperty, null);
                _bodyWrap.BeginAnimation(UIElement.OpacityProperty, null);
                _bodySlide.BeginAnimation(TranslateTransform.YProperty, null);
                _bodyWrap.Visibility = _settings.CompactMode ? Visibility.Collapsed : Visibility.Visible;
                _bodyWrap.Height = _settings.CompactMode ? 0 : double.NaN;
                _bodyWrap.Opacity = _settings.CompactMode ? 0.0 : 1.0;
                _bodySlide.Y = 0;
                return;
            }

            if (_settings.CompactMode)
            {
                double fromH = _bodyWrap.ActualHeight > 0 ? _bodyWrap.ActualHeight : _bodySection.ActualHeight;
                _bodyWrap.BeginAnimation(FrameworkElement.HeightProperty, null);
                _bodyWrap.Height = fromH;

                var easeOut = new QuinticEase { EasingMode = EasingMode.EaseOut };
                var hAnim = new DoubleAnimation(fromH, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = easeOut };
                hAnim.Completed += (s, e) =>
                {
                    if (token == _compactAnimToken && _settings.CompactMode)
                        _bodyWrap.Visibility = Visibility.Collapsed;
                };
                _bodyWrap.BeginAnimation(FrameworkElement.HeightProperty, hAnim);
                _bodyWrap.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_bodyWrap.Opacity, 0.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeOut });
                _bodySlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_bodySlide.Y, -10, TimeSpan.FromMilliseconds(260)) { EasingFunction = easeOut });
            }
            else
            {
                _bodyWrap.Visibility = Visibility.Visible;
                double w = _bodyWrap.ActualWidth > 0 ? _bodyWrap.ActualWidth : 284;
                _bodySection.Measure(new System.Windows.Size(w, double.PositiveInfinity));
                double targetH = _bodySection.DesiredSize.Height;
                double fromH = _bodyWrap.ActualHeight;

                _bodyWrap.BeginAnimation(FrameworkElement.HeightProperty, null);
                _bodyWrap.Height = fromH;

                var easeOut = new QuinticEase { EasingMode = EasingMode.EaseOut };
                var hAnim = new DoubleAnimation(fromH, targetH, TimeSpan.FromMilliseconds(320)) { EasingFunction = easeOut };
                hAnim.Completed += (s, e) =>
                {
                    if (token == _compactAnimToken && !_settings.CompactMode)
                    {
                        _bodyWrap.BeginAnimation(FrameworkElement.HeightProperty, null);
                        _bodyWrap.Height = double.NaN;
                    }
                };
                _bodyWrap.BeginAnimation(FrameworkElement.HeightProperty, hAnim);
                _bodyWrap.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_bodyWrap.Opacity, 1.0, TimeSpan.FromMilliseconds(280)) { EasingFunction = easeOut });
                _bodySlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-10, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = easeOut });
            }
        }

        private void UpdateNoteDisplay()
        {
            if (_noteDisplayStack == null) return;
            _noteDisplayStack.Children.Clear();
            if (string.IsNullOrWhiteSpace(_settings.NoteText))
            {
                _noteDisplayStack.Children.Add(new TextBlock
                {
                    FontFamily = _uiFont,
                    FontSize = 12,
                    Text = "Click to write a note or '[] task'...",
                    Foreground = new SolidColorBrush(WpfColor.FromArgb(145, _panelFg.R, _panelFg.G, _panelFg.B))
                });
                return;
            }

            string[] lines = _settings.NoteText.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int lineIdx = i;
                string line = lines[i];
                bool isTodo = line.StartsWith("[] ") || line.StartsWith("[ ] ") || line.StartsWith("[x] ") || line.StartsWith("[X] ");
                if (isTodo)
                {
                    bool done = line.StartsWith("[x] ") || line.StartsWith("[X] ");
                    string text = line.StartsWith("[] ") ? line.Substring(3) : line.Substring(4);
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 2), Cursor = System.Windows.Input.Cursors.Hand };
                    var box = new Border
                    {
                        Width = 12,
                        Height = 12,
                        CornerRadius = new CornerRadius(3),
                        BorderThickness = new Thickness(1.2),
                        BorderBrush = new SolidColorBrush(done ? _panelAcc : WpfColor.FromArgb(180, _panelFg.R, _panelFg.G, _panelFg.B)),
                        Background = done ? new SolidColorBrush(_panelAcc) : System.Windows.Media.Brushes.Transparent,
                        Margin = new Thickness(0, 2, 7, 0),
                        VerticalAlignment = VerticalAlignment.Top
                    };
                    var txt = new TextBlock
                    {
                        FontFamily = _uiFont,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Text = text,
                        Foreground = new SolidColorBrush(done ? WpfColor.FromArgb(140, _panelFg.R, _panelFg.G, _panelFg.B) : _panelFg)
                    };
                    if (done) txt.TextDecorations = TextDecorations.Strikethrough;
                    row.Children.Add(box);
                    row.Children.Add(txt);
                    row.MouseLeftButtonDown += (s, e) =>
                    {
                        e.Handled = true;
                        lines[lineIdx] = (done ? "[ ] " : "[x] ") + text;
                        _settings.NoteText = string.Join("\n", lines);
                        SaveSettings();
                        UpdateNoteDisplay();
                    };
                    _noteDisplayStack.Children.Add(row);
                }
                else
                {
                    _noteDisplayStack.Children.Add(new TextBlock
                    {
                        FontFamily = _uiFont,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Text = line,
                        Foreground = new SolidColorBrush(_panelFg),
                        Margin = new Thickness(0, 0, 0, 2)
                    });
                }
            }
        }

        private void BeginEditNote()
        {
            if (!_settings.NoteOpen)
            {
                _settings.NoteOpen = true;
                SaveSettings();
                if (_noteEditBtn != null) _noteEditBtn.Visibility = Visibility.Visible;
                AnimateSection(_noteContentWrap, 92, true);
                UpdateChevron(_noteChevron, true);
            }
            _noteEditor.Text = _settings.NoteText ?? "";
            _noteScroll.Visibility = Visibility.Collapsed;
            _noteDisplayStack.Visibility = Visibility.Collapsed;
            _noteEditor.Visibility = Visibility.Visible;
            _noteCard.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(160, _panelAcc.R, _panelAcc.G, _panelAcc.B));
            if (_noteEditIcon != null) _noteEditIcon.Stroke = new SolidColorBrush(_panelAcc);
            Activate();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _noteEditor.Focus();
                Keyboard.Focus(_noteEditor);
                _noteEditor.CaretIndex = _noteEditor.Text.Length;
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void CommitNote()
        {
            if (_noteEditor.Visibility != Visibility.Visible) return;
            _settings.NoteText = (_noteEditor.Text ?? "").Trim();
            UpdateNoteDisplay();
            _noteEditor.Visibility = Visibility.Collapsed;
            _noteScroll.Visibility = Visibility.Visible;
            _noteDisplayStack.Visibility = Visibility.Visible;
            _noteCard.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(26, _panelFg.R, _panelFg.G, _panelFg.B));
            if (_noteEditIcon != null) _noteEditIcon.Stroke = new SolidColorBrush(WpfColor.FromArgb(215, _panelFg.R, _panelFg.G, _panelFg.B));
            Keyboard.ClearFocus();
            SaveSettings();
        }

        private void CommitAllTimerParts()
        {
            CommitTimerPart("h", _hrDisplay, _hrEditor);
            CommitTimerPart("m", _minDisplay, _minEditor);
            CommitTimerPart("s", _secDisplay, _secEditor);
        }

        private void CommitTimerPart(string part, TextBlock disp, System.Windows.Controls.TextBox ed)
        {
            if (ed.Visibility != Visibility.Visible) return;
            int val;
            if (int.TryParse(ed.Text, out val) && val >= 0)
            {
                int h = _timerSeconds / 3600;
                int m = (_timerSeconds % 3600) / 60;
                int s = _timerSeconds % 60;
                if (part == "h") h = Math.Min(23, val);
                else if (part == "m") m = Math.Min(59, val);
                else if (part == "s") s = Math.Min(59, val);
                int total = h * 3600 + m * 60 + s;
                if (total > 0)
                {
                    _timerRunning = false;
                    _timerSeconds = total;
                    _timerTotal = total;
                }
            }
            ed.Visibility = Visibility.Collapsed;
            disp.Visibility = Visibility.Visible;
            Keyboard.ClearFocus();
            UpdateTimerUI();
        }

        private Border MakeVitalColumn(string title, out TextBlock valText, out TextBlock subText, out TextBlock lblText, out Border fillBar, out ScaleTransform scaleTx, int col)
        {
            var hit = new SolidColorBrush(WpfColor.FromArgb(1, 0, 0, 0));
            var wrap = new Border { Background = hit };
            var stack = new StackPanel();

            lblText = new TextBlock { FontFamily = _uiFont, FontSize = 8.5, FontWeight = FontWeights.Bold, Text = title, Tag = "dim" };
            valText = new TextBlock { FontFamily = _monoFont, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 1), Text = "--%" };
            subText = new TextBlock { FontFamily = _uiFont, FontSize = 8.5, Margin = new Thickness(0, 0, 0, 7), Text = "--", Tag = "dim" };

            var track = new Border { Height = 2.5, CornerRadius = new CornerRadius(1.25), ClipToBounds = true, Tag = "track" };
            scaleTx = new ScaleTransform(0, 1);
            fillBar = new Border
            {
                Height = 2.5,
                CornerRadius = new CornerRadius(1.25),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                RenderTransformOrigin = new WpfPoint(0, 0.5),
                RenderTransform = scaleTx
            };
            track.Child = fillBar;

            stack.Children.Add(lblText);
            stack.Children.Add(valText);
            stack.Children.Add(subText);
            stack.Children.Add(track);
            wrap.Child = stack;
            Grid.SetColumn(wrap, col);
            return wrap;
        }

        private void SetMeterPercent(Border fillBar, ScaleTransform scaleTx, double pct)
        {
            if (fillBar == null || scaleTx == null) return;
            double target = Math.Max(0.03, Math.Min(1.0, pct / 100.0));
            WpfColor activeCol = pct >= 95 ? WpfColor.FromRgb(248, 113, 113) : _panelAcc;
            fillBar.Background = new SolidColorBrush(activeCol);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            scaleTx.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        }

        private static Border MakeDivider()
        {
            return new Border { Height = 1, Tag = "div" };
        }

        private static System.Windows.Shapes.Path MakeChevron(bool open)
        {
            return new System.Windows.Shapes.Path
            {
                StrokeThickness = 1.6,
                VerticalAlignment = VerticalAlignment.Center,
                Data = Geometry.Parse(open ? "M 0,2 L 4,6 L 8,2" : "M 2,0 L 6,4 L 2,8")
            };
        }

        private static void UpdateChevron(System.Windows.Shapes.Path p, bool open)
        {
            p.Data = Geometry.Parse(open ? "M 0,2 L 4,6 L 8,2" : "M 2,0 L 6,4 L 2,8");
        }

        private static void AnimateSection(Border target, double toHeight, bool opening = true)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            target.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(toHeight, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            target.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(opening ? 1.0 : 0.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        }

        private void OnSecondTick()
        {
            DateTime now = DateTime.Now;
            _dateText.Text = now.ToString("dddd, MMM dd").ToUpperInvariant();
            _timeText.Text = now.ToString(_settings.Use24Hour ? "HH':'mm" : "hh':'mm");
            _ampmText.Text = _settings.Use24Hour ? "" : now.ToString("tt");
            string greet = now.Hour < 12 ? "Good morning, " : (now.Hour < 17 ? "Good afternoon, " : "Good evening, ");
            _greetingText.Text = greet + _settings.UserName;

            if (_timerRunning)
            {
                if (_timerSeconds > 0) _timerSeconds--;
                if (_timerSeconds <= 0)
                {
                    _timerRunning = false;
                    try
                    {
                        string wav = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Media\tada.wav");
                        if (File.Exists(wav)) new System.Media.SoundPlayer(wav).Play();
                    }
                    catch { }
                    NotifyTimerDone();
                }
                UpdateTimerUI();
            }
        }

        private async void NotifyTimerDone()
        {
            try
            {
                if (_trayIcon != null) _trayIcon.ShowBalloonTip(4000, "LiteDash Timer", "Time is up!", System.Windows.Forms.ToolTipIcon.Info);
                for (int i = 0; i < 3; i++)
                {
                    _shell.Opacity = 0.72;
                    await Task.Delay(240);
                    _shell.Opacity = 1.0;
                    await Task.Delay(240);
                }
            }
            catch { }
        }

        private void UpdateTimerUI()
        {
            int h = _timerSeconds / 3600;
            int m = (_timerSeconds % 3600) / 60;
            int s = _timerSeconds % 60;
            _hrDisplay.Text = h.ToString("D2");
            _minDisplay.Text = m.ToString("D2");
            _secDisplay.Text = s.ToString("D2");
            _btnStart.Text = _timerRunning ? "Pause" : "Start";
            _btnPlus.Opacity = _timerRunning ? 0.35 : 1.0;
            _btnPlus.Cursor = _timerRunning ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand;
            var segCursor = _timerRunning ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.IBeam;
            if (_hrDisplay.Parent is FrameworkElement) ((FrameworkElement)_hrDisplay.Parent).Cursor = segCursor;
            if (_minDisplay.Parent is FrameworkElement) ((FrameworkElement)_minDisplay.Parent).Cursor = segCursor;
            if (_secDisplay.Parent is FrameworkElement) ((FrameworkElement)_secDisplay.Parent).Cursor = segCursor;
            UpdateCompactTimerBar();
        }

        private void UpdateCompactTimerBar()
        {
            if (_compactTimerWrap == null || _compactTimerFill == null || _compactTimerScale == null) return;
            bool show = _settings.CompactMode && _timerRunning && _timerTotal > 0;
            _compactTimerWrap.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;

            int h = _timerSeconds / 3600;
            int m = (_timerSeconds % 3600) / 60;
            int s = _timerSeconds % 60;
            if (_compactTimerText != null)
            {
                _compactTimerText.Text = h > 0 ? string.Format("{0:D2}:{1:D2}:{2:D2}", h, m, s) : string.Format("{0:D2}:{1:D2}", m, s);
                _compactTimerText.Foreground = new SolidColorBrush(_panelAcc);
            }

            double frac = Math.Max(0.0, Math.Min(1.0, (double)_timerSeconds / _timerTotal));
            _compactTimerFill.Background = new SolidColorBrush(WpfColor.FromArgb(185, _panelAcc.R, _panelAcc.G, _panelAcc.B));
            _compactTimerScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(frac, TimeSpan.FromMilliseconds(900)));
        }

        private void UpdateVitals()
        {
            int cpu = _cpuCounter != null ? (int)Math.Round(_cpuCounter.NextValue()) : 0;
            cpu = Math.Max(0, Math.Min(100, cpu));
            _cpuValText.Text = cpu + "%";
            _cpuSubText.Text = cpu >= 80 ? "High load" : (cpu >= 45 ? "Moderate" : "Nominal");
            SetMeterPercent(_cpuFill, _cpuScale, cpu);

            var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(NativeMethods.MEMORYSTATUSEX)) };
            bool hasMem = NativeMethods.GlobalMemoryStatusEx(ref mem);
            int ram = hasMem ? (int)mem.dwMemoryLoad : 0;
            _ramValText.Text = ram + "%";
            if (hasMem && mem.ullTotalPhys > 0)
            {
                double availGb = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                _ramSubText.Text = string.Format("{0:0.0} GB free", availGb);
            }
            else
            {
                _ramSubText.Text = "--";
            }
            SetMeterPercent(_ramFill, _ramScale, ram);

            try
            {
                string sysRoot = System.IO.Path.GetPathRoot(Environment.SystemDirectory);
                var drive = new DriveInfo(sysRoot);
                int usedPct = (int)Math.Round(100.0 * (drive.TotalSize - drive.TotalFreeSpace) / drive.TotalSize);
                double freeGb = drive.TotalFreeSpace / (1024.0 * 1024.0 * 1024.0);
                double totalGb = drive.TotalSize / (1024.0 * 1024.0 * 1024.0);
                _ssdValText.Text = usedPct + "%";
                _ssdSubText.Text = string.Format("{0:0} GB free", freeGb);
                _ssdTile.ToolTip = string.Format("{0:0.0} GB free of {1:0.0} GB — Click to clean temp", freeGb, totalGb);
                SetMeterPercent(_ssdFill, _ssdScale, usedPct);
            }
            catch { }

            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            int batPct = (int)Math.Round(ps.BatteryLifePercent * 100);
            bool ac = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
            _batPctText.Text = batPct + "%";
            _batFill.Width = Math.Max(1, 16.0 * batPct / 100.0);
            _batFill.Fill = ac ? new SolidColorBrush(WpfColor.FromRgb(72, 215, 125)) : new SolidColorBrush(_panelFg);
            _batBolt.Visibility = ac ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CheckWallpaperPalette(bool force = false)
        {
            string wpPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            if (!File.Exists(wpPath)) { ApplyTheme(); return; }
            DateTime wt = File.GetLastWriteTimeUtc(wpPath);
            if (!force && wt == _lastWallpaperWrite) return;
            _lastWallpaperWrite = wt;

            try
            {
                using (var fs = new FileStream(wpPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var bmp = new Bitmap(fs))
                using (var small = new Bitmap(bmp, new System.Drawing.Size(32, 32)))
                {
                    long rSum = 0, gSum = 0, bSum = 0, count = 0;
                    int bestSatScore = -1;
                    int accR = 120, accG = 190, accB = 255;
                    for (int y = 0; y < 32; y++)
                    {
                        for (int x = 0; x < 32; x++)
                        {
                            var c = small.GetPixel(x, y);
                            rSum += c.R; gSum += c.G; bSum += c.B; count++;
                            int max = Math.Max(c.R, Math.Max(c.G, c.B));
                            int min = Math.Min(c.R, Math.Min(c.G, c.B));
                            int sat = max - min;
                            if (sat > bestSatScore && max > 80)
                            {
                                bestSatScore = sat;
                                accR = c.R; accG = c.G; accB = c.B;
                            }
                        }
                    }

                    double br = (double)rSum / count;
                    double bg = (double)gSum / count;
                    double bb = (double)bSum / count;
                    double bgLum = 0.299 * br + 0.587 * bg + 0.114 * bb;
                    if (bgLum > 55)
                    {
                        double scale = 48.0 / bgLum;
                        br *= scale; bg *= scale; bb *= scale;
                    }

                    double accLum = 0.299 * accR + 0.587 * accG + 0.114 * accB;
                    if (accLum < 150)
                    {
                        double boost = accLum > 10 ? 170.0 / accLum : 2.0;
                        accR = Math.Min(255, (int)(accR * boost + 20));
                        accG = Math.Min(255, (int)(accG * boost + 20));
                        accB = Math.Min(255, (int)(accB * boost + 20));
                    }

                    _panelBg = WpfColor.FromRgb((byte)br, (byte)bg, (byte)bb);
                    _panelFg = WpfColor.FromRgb(245, 248, 252);
                    _panelAcc = WpfColor.FromRgb((byte)accR, (byte)accG, (byte)accB);
                }
            }
            catch { }
            ApplyTheme();
        }

        private void ApplyTheme()
        {
            byte bgAlpha = (byte)Math.Round(255.0 * Math.Max(0, Math.Min(100, _settings.GlassOpacity)) / 100.0);
            _shell.Background = new SolidColorBrush(WpfColor.FromArgb(bgAlpha, _panelBg.R, _panelBg.G, _panelBg.B));
            _shell.BorderBrush = null;
            _accentLine.Background = new SolidColorBrush(_panelAcc);

            var fgBrush = new SolidColorBrush(_panelFg);
            var fgSoft = new SolidColorBrush(WpfColor.FromArgb(215, _panelFg.R, _panelFg.G, _panelFg.B));
            var fgDim = new SolidColorBrush(WpfColor.FromArgb(150, _panelFg.R, _panelFg.G, _panelFg.B));
            var accBrush = new SolidColorBrush(_panelAcc);
            var divBrush = new SolidColorBrush(WpfColor.FromArgb(30, _panelFg.R, _panelFg.G, _panelFg.B));
            var tileBg = new SolidColorBrush(WpfColor.FromArgb(20, _panelFg.R, _panelFg.G, _panelFg.B));
            var tileBorder = new SolidColorBrush(WpfColor.FromArgb(28, _panelFg.R, _panelFg.G, _panelFg.B));
            var trackBg = new SolidColorBrush(WpfColor.FromArgb(42, _panelFg.R, _panelFg.G, _panelFg.B));

            _dateText.Foreground = fgSoft;
            _timeText.Foreground = fgBrush;
            _ampmText.Foreground = accBrush;
            _greetingText.Foreground = fgSoft;
            _settingsIcon.Stroke = fgDim;
            _setNameBox.Foreground = fgBrush;
            _setNameBox.CaretBrush = accBrush;
            _setLocBox.Foreground = fgBrush;
            _setLocBox.CaretBrush = accBrush;
            _pickerSearch.Foreground = fgBrush;
            _pickerSearch.CaretBrush = accBrush;
            _weatherMainText.Foreground = fgBrush;
            _weatherSubText.Foreground = fgSoft;
            _batPctText.Foreground = fgBrush;
            _batBolt.Fill = accBrush;
            _cpuValText.Foreground = fgBrush;
            _ramValText.Foreground = fgBrush;
            _ssdValText.Foreground = fgBrush;
            UpdateNoteDisplay();
            _noteEditor.Foreground = fgBrush;
            _noteEditor.CaretBrush = accBrush;
            _hrDisplay.Foreground = fgBrush;
            _minDisplay.Foreground = fgBrush;
            _secDisplay.Foreground = fgBrush;
            _hrEditor.Foreground = fgBrush;
            _hrEditor.CaretBrush = accBrush;
            _minEditor.Foreground = fgBrush;
            _minEditor.CaretBrush = accBrush;
            _secEditor.Foreground = fgBrush;
            _secEditor.CaretBrush = accBrush;
            _btnStart.Foreground = accBrush;
            _noteChevron.Stroke = fgBrush;
            _timerChevron.Stroke = fgBrush;
            _appsChevron.Stroke = fgBrush;
            if (_opFill != null) _opFill.Background = accBrush;
            if (_compactTimerFill != null) _compactTimerFill.Background = new SolidColorBrush(WpfColor.FromArgb(185, _panelAcc.R, _panelAcc.G, _panelAcc.B));
            SetToggleState(_set24hToggle, _set24hToggle != null && _set24hToggle.IsChecked, false);
            SetToggleState(_setDragToggle, _setDragToggle != null && _setDragToggle.IsChecked, false);
            SetToggleState(_setCompactToggle, _setCompactToggle != null && _setCompactToggle.IsChecked, false);
            SetToggleState(_setStartupToggle, _setStartupToggle != null && _setStartupToggle.IsChecked, false);

            ApplyTaggedBrushes(_shell, fgBrush, fgSoft, fgDim, accBrush, divBrush, tileBg, tileBorder, trackBg);
        }

        private double GetAppsTargetHeight()
        {
            int count = (_settings.Apps != null ? _settings.Apps.Count : 0) + 1;
            int rows = Math.Max(1, (int)Math.Ceiling(count / 4.0));
            return Math.Min(196, rows * 62);
        }

        private static System.Windows.Media.ImageSource ExtractAppIcon(string filePath)
        {
            try
            {
                if (File.Exists(filePath))
                {
                    using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(filePath))
                    {
                        if (ico != null)
                        {
                            return Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(32, 32));
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private void RebuildAppsUI()
        {
            _appsGrid.Children.Clear();
            if (_settings.Apps == null) _settings.Apps = new List<AppShortcut>();

            for (int i = 0; i < _settings.Apps.Count; i++)
            {
                var appItem = _settings.Apps[i];
                int idx = i;
                var tile = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(4, 7, 4, 6),
                    Margin = new Thickness(3),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = appItem.Name + "\n(Right-click to remove)",
                    Tag = "tile"
                };
                var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var src = ExtractAppIcon(appItem.Path);
                if (src != null)
                {
                    stack.Children.Add(new System.Windows.Controls.Image { Source = src, Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
                }
                else
                {
                    stack.Children.Add(new TextBlock { FontFamily = _uiFont, FontSize = 13, FontWeight = FontWeights.Bold, Text = appItem.Name.Length > 0 ? appItem.Name.Substring(0, 1).ToUpperInvariant() : "A", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4), Tag = "fgSoft" });
                }
                stack.Children.Add(new TextBlock { FontFamily = _uiFont, FontSize = 8.5, FontWeight = FontWeights.Medium, Text = appItem.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 54, HorizontalAlignment = HorizontalAlignment.Center, Tag = "fgSoft" });

                var removeBtn = new TextBlock { FontFamily = _uiFont, FontSize = 9, FontWeight = FontWeights.Bold, Text = "×", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, 0, 0), Visibility = Visibility.Collapsed, Cursor = System.Windows.Input.Cursors.Hand, Tag = "dim" };
                removeBtn.MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true;
                    _settings.Apps.RemoveAt(idx);
                    SaveSettings();
                    RebuildAppsUI();
                    ApplyTheme();
                    if (_settings.AppsOpen) AnimateSection(_appsContentWrap, GetAppsTargetHeight());
                };
                var tileGrid = new Grid();
                tileGrid.Children.Add(stack);
                tileGrid.Children.Add(removeBtn);
                tile.Child = tileGrid;
                tile.MouseEnter += (s, e) => { tile.Opacity = 0.85; removeBtn.Visibility = Visibility.Visible; };
                tile.MouseLeave += (s, e) => { tile.Opacity = 1.0; removeBtn.Visibility = Visibility.Collapsed; };
                tile.MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true;
                    try { Process.Start(new ProcessStartInfo(appItem.Path) { UseShellExecute = true }); } catch { }
                };
                _appsGrid.Children.Add(tile);
            }

            var addTile = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 7, 4, 6),
                Margin = new Thickness(3),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Pick from installed apps or drop shortcuts here",
                Tag = "tile"
            };
            var addStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            addStack.Children.Add(new TextBlock { FontFamily = _uiFont, FontSize = 15, FontWeight = FontWeights.Normal, Text = "+", HorizontalAlignment = HorizontalAlignment.Center, Tag = "dim" });
            addStack.Children.Add(new TextBlock { FontFamily = _uiFont, FontSize = 9, FontWeight = FontWeights.Medium, Text = "Add", HorizontalAlignment = HorizontalAlignment.Center, Tag = "dim" });
            addTile.Child = addStack;
            addTile.MouseEnter += (s, e) => { addTile.Opacity = 0.82; };
            addTile.MouseLeave += (s, e) => { addTile.Opacity = 1.0; };
            addTile.MouseLeftButtonDown += (s, e) => { e.Handled = true; OpenPickerView(); };
            _appsGrid.Children.Add(addTile);
        }

        private async Task CleanTempAsync()
        {
            if (_isCleaning) return;
            _isCleaning = true;
            _boostBtn.Foreground = new SolidColorBrush(_panelAcc);
            _ssdTile.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(190, _panelAcc.R, _panelAcc.G, _panelAcc.B));

            var cleanTask = Task.Run(() =>
            {
                long freed = 0;
                var dirs = new[]
                {
                    System.IO.Path.GetTempPath(),
                    System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")
                };
                foreach (var dir in dirs)
                {
                    if (!Directory.Exists(dir)) continue;
                    try
                    {
                        foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                        {
                            try { long len = new FileInfo(file).Length; File.Delete(file); freed += len; } catch { }
                        }
                        foreach (var sub in Directory.GetDirectories(dir))
                        {
                            try { Directory.Delete(sub, true); } catch { }
                        }
                    }
                    catch { }
                }
                return freed;
            });

            var pulse = new DoubleAnimation(1.0, 0.45, TimeSpan.FromMilliseconds(420))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            _boostBtn.Text = "✦ Boosting...";
            _boostBtn.BeginAnimation(UIElement.OpacityProperty, pulse);
            _ssdLblText.Text = "BOOSTING";
            SetMeterPercent(_ssdFill, _ssdScale, 100);

            await Task.Delay(1300);
            long freedBytes = await cleanTask;
            double mb = freedBytes / (1024.0 * 1024.0);

            _boostBtn.BeginAnimation(UIElement.OpacityProperty, null);
            _boostBtn.Opacity = 0;
            _boostBtn.Text = mb >= 1.0 ? string.Format("✦ +{0:0.#} MB", mb) : "✦ Optimized";
            var tt = new TranslateTransform(0, 4);
            _boostBtn.RenderTransform = tt;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _boostBtn.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(4, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            _ssdLblText.Text = mb >= 1.0 ? string.Format("+{0:0.#} MB", mb) : "DISK C:";
            UpdateVitals();

            await Task.Delay(2600);
            _boostBtn.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180)));
            await Task.Delay(180);
            _boostBtn.Text = "✦ Boost";
            _boostBtn.Foreground = new SolidColorBrush(WpfColor.FromArgb(150, _panelFg.R, _panelFg.G, _panelFg.B));
            _boostBtn.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            _ssdLblText.Text = "DISK C:";
            _ssdTile.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(26, _panelFg.R, _panelFg.G, _panelFg.B));
            _isCleaning = false;
        }

        private static void ApplyTaggedBrushes(DependencyObject parent, WpfBrush fg, WpfBrush fgSoft, WpfBrush fgDim, WpfBrush acc, WpfBrush div, WpfBrush tileBg, WpfBrush tileBorder, WpfBrush trackBg)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var fe = child as FrameworkElement;
                string tag = fe != null ? fe.Tag as string : null;
                if (tag != null)
                {
                    if (tag == "hdr" && fe is TextBlock) ((TextBlock)fe).Foreground = fgSoft;
                    else if (tag == "fgSoft" && fe is TextBlock) ((TextBlock)fe).Foreground = fgSoft;
                    else if (tag == "fgCheck" && fe is CheckBox) ((CheckBox)fe).Foreground = fg;
                    else if (tag == "dim" && fe is TextBlock) ((TextBlock)fe).Foreground = fgDim;
                    else if (tag == "div" && fe is Border) ((Border)fe).Background = div;
                    else if (tag == "tile" && fe is Border) { ((Border)fe).Background = tileBg; ((Border)fe).BorderBrush = tileBorder; }
                    else if (tag == "track" && fe is Border) ((Border)fe).Background = trackBg;
                    else if (tag == "fgBorder" && fe is Border) ((Border)fe).BorderBrush = fgSoft;
                    else if (tag == "fgFill" && fe is Border) ((Border)fe).Background = fgSoft;
                    else if (tag == "accStroke" && fe is System.Windows.Shapes.Path) ((System.Windows.Shapes.Path)fe).Stroke = fgSoft;
                    else if (tag == "accPath" && fe is System.Windows.Shapes.Path) ((System.Windows.Shapes.Path)fe).Stroke = acc;
                    else if (tag == "accText" && fe is TextBlock) ((TextBlock)fe).Foreground = acc;
                    else if (tag == "accPill" && fe is Border) ((Border)fe).Background = new SolidColorBrush(WpfColor.FromArgb(40, ((SolidColorBrush)acc).Color.R, ((SolidColorBrush)acc).Color.G, ((SolidColorBrush)acc).Color.B));
                }
                ApplyTaggedBrushes(child, fg, fgSoft, fgDim, acc, div, tileBg, tileBorder, trackBg);
            }
        }

        private async Task CommitLocationQueryAsync(string query)
        {
            if (string.IsNullOrEmpty(query)) return;
            _weatherSubText.Text = "Searching " + query + "...";
            try
            {
                var ser = new JavaScriptSerializer();
                bool isPostal = Regex.IsMatch(query, @"^\d{4,10}$");
                if (isPostal)
                {
                    string url = "https://nominatim.openstreetmap.org/search?postalcode=" + Uri.EscapeDataString(query) + "&format=json&limit=1";
                    string json = await _http.GetStringAsync(url);
                    var arr = ser.Deserialize<object[]>(json);
                    if (arr != null && arr.Length > 0)
                    {
                        var item = arr[0] as Dictionary<string, object>;
                        _settings.Latitude = Convert.ToDouble(item["lat"], System.Globalization.CultureInfo.InvariantCulture);
                        _settings.Longitude = Convert.ToDouble(item["lon"], System.Globalization.CultureInfo.InvariantCulture);
                        string disp = item.ContainsKey("display_name") ? Convert.ToString(item["display_name"]) : query;
                        string[] parts = disp.Split(',');
                        _settings.CityLabel = parts.Length > 1 ? parts[1].Trim() : query;
                        SaveSettings();
                        await FetchWeatherAsync();
                        return;
                    }
                }
                else
                {
                    string url = "https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(query) + "&count=1&format=json";
                    string json = await _http.GetStringAsync(url);
                    var root = ser.Deserialize<Dictionary<string, object>>(json);
                    if (root != null && root.ContainsKey("results"))
                    {
                        var arr = root["results"] as object[];
                        if (arr != null && arr.Length > 0)
                        {
                            var item = arr[0] as Dictionary<string, object>;
                            _settings.Latitude = Convert.ToDouble(item["latitude"], System.Globalization.CultureInfo.InvariantCulture);
                            _settings.Longitude = Convert.ToDouble(item["longitude"], System.Globalization.CultureInfo.InvariantCulture);
                            _settings.CityLabel = Convert.ToString(item["name"]);
                            SaveSettings();
                            await FetchWeatherAsync();
                            return;
                        }
                    }
                }
                _weatherSubText.Text = "Location not found";
            }
            catch
            {
                _weatherSubText.Text = "Lookup failed";
            }
        }

        private async Task FetchWeatherAsync()
        {
            try
            {
                string url = string.Format("https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m&daily=temperature_2m_max,temperature_2m_min,weather_code&timezone=auto&forecast_days=4",
                    _settings.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _settings.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture));
                string json = await _http.GetStringAsync(url);
                var ser = new JavaScriptSerializer();
                var root = ser.Deserialize<Dictionary<string, object>>(json);
                if (root != null && root.ContainsKey("current"))
                {
                    var cur = root["current"] as Dictionary<string, object>;
                    int temp = (int)Math.Round(Convert.ToDouble(cur["temperature_2m"]));
                    int feels = (int)Math.Round(Convert.ToDouble(cur["apparent_temperature"]));
                    int code = Convert.ToInt32(cur["weather_code"]);
                    int wind = (int)Math.Round(Convert.ToDouble(cur["wind_speed_10m"]));
                    string cond = WeatherLabel(code);

                    var daily = root.ContainsKey("daily") ? root["daily"] as Dictionary<string, object> : null;
                    var days = daily != null && daily.ContainsKey("time") ? daily["time"] as System.Collections.IList : null;
                    var highs = daily != null && daily.ContainsKey("temperature_2m_max") ? daily["temperature_2m_max"] as System.Collections.IList : null;
                    var lows = daily != null && daily.ContainsKey("temperature_2m_min") ? daily["temperature_2m_min"] as System.Collections.IList : null;
                    var codes = daily != null && daily.ContainsKey("weather_code") ? daily["weather_code"] as System.Collections.IList : null;

                    Dispatcher.Invoke(() =>
                    {
                        _weatherMainText.Text = string.Format("{0}°C  {1}", temp, cond);
                        _weatherSubText.Text = string.Format("{0} · Feels {1}° · Wind {2} km/h", _settings.CityLabel, feels, wind);

                        if (days != null && highs != null && lows != null && codes != null && days.Count >= 4)
                        {
                            _forecastGrid.Children.Clear();

                            for (int d = 1; d <= 3; d++)
                            {
                                DateTime dt;
                                string dayName = DateTime.TryParse(Convert.ToString(days[d]), out dt) ? dt.ToString("ddd") : ("Day " + d);
                                int hi = (int)Math.Round(Convert.ToDouble(highs[d]));
                                int lo = (int)Math.Round(Convert.ToDouble(lows[d]));
                                int wCode = Convert.ToInt32(codes[d]);

                                var row = new Grid { Height = 23 };
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });

                                var dayTb = new TextBlock
                                {
                                    FontFamily = _uiFont,
                                    FontSize = 10.5,
                                    FontWeight = FontWeights.SemiBold,
                                    VerticalAlignment = VerticalAlignment.Center,
                                    Text = dayName,
                                    Tag = "fgSoft"
                                };

                                var iconPath = new System.Windows.Shapes.Path
                                {
                                    Width = 13,
                                    Height = 12,
                                    Stretch = Stretch.Uniform,
                                    StrokeThickness = 1.35,
                                    HorizontalAlignment = HorizontalAlignment.Left,
                                    VerticalAlignment = VerticalAlignment.Center,
                                    Tag = "accStroke",
                                    Data = Geometry.Parse(WeatherIconPath(wCode))
                                };

                                var condTb = new TextBlock
                                {
                                    FontFamily = _uiFont,
                                    FontSize = 10,
                                    VerticalAlignment = VerticalAlignment.Center,
                                    Text = WeatherConditionShort(wCode),
                                    Tag = "dim"
                                };

                                var hiTb = new TextBlock
                                {
                                    FontFamily = _monoFont,
                                    FontSize = 11,
                                    FontWeight = FontWeights.SemiBold,
                                    HorizontalAlignment = HorizontalAlignment.Right,
                                    VerticalAlignment = VerticalAlignment.Center,
                                    Text = hi + "°",
                                    Tag = "fgSoft"
                                };

                                var loTb = new TextBlock
                                {
                                    FontFamily = _monoFont,
                                    FontSize = 10,
                                    HorizontalAlignment = HorizontalAlignment.Right,
                                    VerticalAlignment = VerticalAlignment.Center,
                                    Text = lo + "°",
                                    Tag = "dim"
                                };

                                Grid.SetColumn(dayTb, 0);
                                Grid.SetColumn(iconPath, 1);
                                Grid.SetColumn(condTb, 2);
                                Grid.SetColumn(hiTb, 3);
                                Grid.SetColumn(loTb, 4);
                                row.Children.Add(dayTb);
                                row.Children.Add(iconPath);
                                row.Children.Add(condTb);
                                row.Children.Add(hiTb);
                                row.Children.Add(loTb);

                                Grid.SetRow(row, (d - 1) * 2);
                                _forecastGrid.Children.Add(row);

                                if (d < 3)
                                {
                                    var hDiv = new Border { Height = 1, Tag = "div" };
                                    Grid.SetRow(hDiv, (d - 1) * 2 + 1);
                                    _forecastGrid.Children.Add(hDiv);
                                }
                            }
                            ApplyTheme();
                        }
                    });
                }
            }
            catch { }
        }

        private static string WeatherConditionShort(int code)
        {
            if (code == 0) return "Clear";
            if (code == 1) return "Mostly Clear";
            if (code <= 3) return "Cloudy";
            if (code <= 48) return "Foggy";
            if (code <= 57) return "Drizzle";
            if (code <= 67) return "Rain";
            if (code <= 77) return "Snow";
            if (code <= 82) return "Showers";
            if (code >= 95) return "Storm";
            return "Cloudy";
        }

        private static WpfBrush WeatherIconBrush(int code)
        {
            if (code <= 1) return new SolidColorBrush(WpfColor.FromRgb(251, 191, 36));
            if (code >= 95) return new SolidColorBrush(WpfColor.FromRgb(250, 204, 21));
            if ((code >= 51 && code <= 67) || (code >= 80 && code <= 82)) return new SolidColorBrush(WpfColor.FromRgb(96, 165, 250));
            return new SolidColorBrush(WpfColor.FromRgb(203, 213, 225));
        }

        private static string WeatherIconPath(int code)
        {
            if (code <= 1)
                return "M 8,5.5 A 2.5,2.5 0 1 0 8,10.5 A 2.5,2.5 0 1 0 8,5.5 M 8,1.5 L 8,3 M 8,13 L 8,14.5 M 1.5,8 L 3,8 M 13,8 L 14.5,8 M 3.4,3.4 L 4.5,4.5 M 11.5,11.5 L 12.6,12.6 M 12.6,3.4 L 11.5,4.5 M 4.5,11.5 L 3.4,12.6";
            if (code >= 95)
                return "M 4.5,9.5 H 12.5 A 2.3,2.3 0 0 0 12.8,5.0 A 3.5,3.5 0 0 0 5.8,4.0 A 2.6,2.6 0 0 0 4.5,9.5 Z M 8.5,10 L 6.5,12.5 H 9 L 7.5,15";
            if ((code >= 51 && code <= 67) || (code >= 80 && code <= 82))
                return "M 4.5,9.5 H 12.5 A 2.3,2.3 0 0 0 12.8,5.0 A 3.5,3.5 0 0 0 5.8,4.0 A 2.6,2.6 0 0 0 4.5,9.5 Z M 6,11.5 L 5,14 M 10,11.5 L 9,14";
            return "M 4.5,11.5 H 12.5 A 2.5,2.5 0 0 0 12.8,6.6 A 3.8,3.8 0 0 0 5.6,5.5 A 2.8,2.8 0 0 0 4.5,11.5 Z";
        }

        private static string WeatherLabel(int code)
        {
            switch (code)
            {
                case 0: return "Clear Sky";
                case 1: return "Mostly Clear";
                case 2: return "Partly Cloudy";
                case 3: return "Overcast";
                case 45: case 48: return "Foggy";
                case 51: case 53: case 55: return "Drizzle";
                case 61: case 63: case 65: return "Rain";
                case 80: case 81: case 82: return "Showers";
                case 95: case 96: case 99: return "Thunderstorm";
                default: return "Clear";
            }
        }

        private void SetupTray()
        {
            Icon appIcon = SystemIcons.Application;
            try { appIcon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location) ?? SystemIcons.Application; } catch { }
            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = appIcon,
                Visible = true,
                Text = "LiteDash"
            };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Show / Hide", null, (s, e) => { if (IsVisible) Hide(); else Show(); });
            menu.Items.Add("Start with Windows", null, (s, e) => ToggleStartup());
            menu.Items.Add("Reset Position", null, (s, e) =>
            {
                Left = Math.Max(16, SystemParameters.WorkArea.Width - 322);
                Top = 48;
                _settings.WindowLeft = Left;
                _settings.WindowTop = Top;
                SaveSettings();
            });
            menu.Items.Add("Exit", null, (s, e) => { _trayIcon.Visible = false; System.Windows.Application.Current.Shutdown(); });
            Closed += (s, e) => { if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); } };
            _trayIcon.ContextMenuStrip = menu;
        }

        private static bool IsStartupEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false))
                return key != null && key.GetValue("LiteDash") != null;
        }

        private static void SetStartup(bool enable)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (key == null) return;
                if (enable) key.SetValue("LiteDash", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
                else key.DeleteValue("LiteDash", false);
            }
        }

        private static void ToggleStartup()
        {
            SetStartup(!IsStartupEnabled());
        }

        private void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_settingsPath));
                var ser = new JavaScriptSerializer();
                File.WriteAllText(_settingsPath, ser.Serialize(_settings));
            }
            catch { }
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            bool createdNew;
            using (var mutex = new System.Threading.Mutex(true, "LiteDash_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew) return;
                System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072 | (System.Net.SecurityProtocolType)768;
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteDash");
                string path = System.IO.Path.Combine(dir, "settings.json");
                AppSettings settings = new AppSettings();
                try
                {
                    if (File.Exists(path))
                        settings = new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
                }
                catch { }

                var app = new System.Windows.Application();
                app.Run(new LiteDashWindow(settings, path));
            }
        }
    }
}
