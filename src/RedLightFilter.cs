using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Threading;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace RedLightGlasses
{
    // --- Native Methods ---
    public class NativeMethods
    {
        [DllImport("Magnification.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern bool MagInitialize();

        [DllImport("Magnification.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern bool MagUninitialize();

        [DllImport("Magnification.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern bool MagSetFullscreenColorEffect(float[] pEffect);
    }

    // --- Enums & Settings ---
    public enum FilterMode
    {
        RedShift = 0,
        Grayscale = 1,
        Amber = 2,
        Inverted = 3
    }

    public class AppSettings
    {
        public FilterMode Mode { get; set; }
        public int Intensity { get; set; }
        public bool ScheduleEnabled { get; set; }
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
        
        // Timer Logic
        public bool TimerActive { get; set; }
        public DateTime TimerEnd { get; set; }

        public static string SettingsFolder { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RedLightGlasses"); } }
        public static string SettingsPath { get { return System.IO.Path.Combine(SettingsFolder, "settings.ini"); } }

        public AppSettings()
        {
            Mode = FilterMode.RedShift;
            Intensity = 30;
            ScheduleEnabled = false;
            StartTime = new TimeSpan(19, 0, 0); // 7 PM
            EndTime = new TimeSpan(7, 0, 0);    // 7 AM
            TimerActive = false;
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(SettingsFolder))
                {
                    Directory.CreateDirectory(SettingsFolder);
                }
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(string.Format("Mode={0}", (int)Mode));
                sb.AppendLine(string.Format("Intensity={0}", Intensity));
                sb.AppendLine(string.Format("ScheduleEnabled={0}", ScheduleEnabled));
                sb.AppendLine(string.Format("StartTime={0}", StartTime.ToString())); // c# 5 format
                sb.AppendLine(string.Format("EndTime={0}", EndTime.ToString()));
                File.WriteAllText(SettingsPath, sb.ToString());
            }
            catch { }
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            if (!File.Exists(SettingsPath)) return s;
            try
            {
                string[] lines = File.ReadAllLines(SettingsPath);
                foreach (string line in lines)
                {
                    string[] parts = line.Split('=');
                    if (parts.Length != 2) continue;
                    string val = parts[1].Trim();
                    string key = parts[0].Trim();
                    
                    try {
                        if (key == "Mode") s.Mode = (FilterMode)int.Parse(val);
                        else if (key == "Intensity") s.Intensity = int.Parse(val);
                        else if (key == "ScheduleEnabled") s.ScheduleEnabled = bool.Parse(val);
                        else if (key == "StartTime") s.StartTime = TimeSpan.Parse(val);
                        else if (key == "EndTime") s.EndTime = TimeSpan.Parse(val);
                    } catch {}
                }
            }
            catch { }
            return s;
        }
    }

    // --- Custom Controls / Styles ---
    public static class Styles
    {
        // Apple-like Dark Mode Schema
        public static Color BackgroundColor = (Color)ColorConverter.ConvertFromString("#000000"); // OLED Black
        public static Color SurfaceColor = (Color)ColorConverter.ConvertFromString("#1C1C1E");    // Dark Gray (Secondary System Background)
        public static Color PrimaryColor = (Color)ColorConverter.ConvertFromString("#FF3B30");    // System Red
        public static Color AccentColor = (Color)ColorConverter.ConvertFromString("#0A84FF");     // System Blue
        public static Color TextColor = (Color)ColorConverter.ConvertFromString("#FFFFFF");       // White
        public static Color SubTextColor = (Color)ColorConverter.ConvertFromString("#8E8E93");    // System Gray
        public static Color SeparatorColor = (Color)ColorConverter.ConvertFromString("#38383A");  // Separator

        public static FontFamily MainFont = new FontFamily("Segoe UI"); // Closest standard to San Francisco
        
        // Helper to create an "Apple-style" rounded button
        public static UIElement CreateAppleButton(string text, Action onClick, bool isPrimary = false)
        {
            Border b = new Border
            {
                Background = new SolidColorBrush(isPrimary ? AccentColor : SurfaceColor),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(0, 10, 0, 10),
                Margin = new Thickness(0, 5, 0, 5),
                Cursor = System.Windows.Input.Cursors.Hand,
                SnapsToDevicePixels = true
            };

            TextBlock tb = new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(isPrimary ? Colors.White : AccentColor),
                FontSize = 16,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontFamily = MainFont
            };
            
            b.Child = tb;
            b.MouseLeftButtonUp += (s, e) => onClick();
            b.MouseEnter += (s, e) => b.Opacity = 0.8;
            b.MouseLeave += (s, e) => b.Opacity = 1.0;

            return b;
        }

        public static TextBlock CreateHeader(string text)
        {
            return new TextBlock {
                Text = text.ToUpper(),
                Foreground = new SolidColorBrush(SubTextColor),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(15, 0, 0, 8),
                FontFamily = MainFont
            };
        }

        public static TextBlock CreateLabel(string text)
        {
            return new TextBlock {
                Text = text,
                Foreground = new SolidColorBrush(TextColor),
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center,
                FontFamily = MainFont
            };
        }
    }

    // --- Main Window ---
    public class MainWindow : Window
    {
        private WinForms.NotifyIcon _notifyIcon;
        private AppSettings _settings;
        private DispatcherTimer _timer;
        
        // UI Controls
        private Slider _sliderIntensity;
        private TextBlock _textIntensity;
        private ComboBox _comboMode;
        
        // Schedule UI
        private CheckBox _checkSchedule;
        private ComboBox _comboStartHour, _comboStartMin, _comboStartAmPm;
        private ComboBox _comboEndHour, _comboEndMin, _comboEndAmPm;
        
        // Timer UI
        private TextBox _boxTimerMinutes;

        private TextBlock _textTimerStatus;

        private TextBlock _statusLabel;
        
        public MainWindow()
        {
            _settings = AppSettings.Load();
            
            this.Title = "Red Light Glasses";
            this.Width = 360; // iPhone-ish width
            this.SizeToContent = SizeToContent.Height; // Auto height for compactness
            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            this.ResizeMode = ResizeMode.NoResize; // Compact, fixed
            this.Background = new SolidColorBrush(Styles.BackgroundColor);
            
            try 
            {
                this.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "src", "app.ico")));
            }
            catch { /* Fallback to default if missing */ }
            
            // Remove standard window style for custom look? 
            // Keeping standard chrome for now but minimal.


            InitUI();
            InitTrayIcon();
            
            if (!NativeMethods.MagInitialize())
            {
                MessageBox.Show("Could not initialize Magnification API.");
            }

            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1); // Update every second for timer countdown
            _timer.Tick += Timer_Tick;
            _timer.Start();

            RefreshLogic();
        }

        private void InitUI()
        {
            ScrollViewer scroll = new ScrollViewer { 
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, 
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled 
            };
            StackPanel mainStack = new StackPanel { Margin = new Thickness(20) };
            scroll.Content = mainStack;

            // Title
            TextBlock appTitle = new TextBlock
            {
                Text = "Red Light Glasses",
                Foreground = new SolidColorBrush(Styles.TextColor),
                FontSize = 28,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(10, 10, 0, 20),
                FontFamily = Styles.MainFont
            };
            mainStack.Children.Add(appTitle);

            // --- Filter Settings ---
            mainStack.Children.Add(Styles.CreateHeader("DISPLAY"));
            Border controlCard = CreateIOSCard();
            StackPanel controlStack = new StackPanel();

            // Mode Row
            DockPanel modeRow = new DockPanel { Margin = new Thickness(0,0,0,10) };
            modeRow.Children.Add(Styles.CreateLabel("Filter Mode"));
            _comboMode = new ComboBox { 
                Width = 120, 
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            foreach (var val in Enum.GetValues(typeof(FilterMode))) _comboMode.Items.Add(val);
            _comboMode.SelectedItem = _settings.Mode;
            _comboMode.SelectionChanged += (s, e) => {
                _settings.Mode = (FilterMode)_comboMode.SelectedItem;
                RefreshLogic();
                _settings.Save();
            };
            DockPanel.SetDock(_comboMode, Dock.Right);
            modeRow.Children.Add(_comboMode);
            controlStack.Children.Add(modeRow);

            controlStack.Children.Add(new Border { Height=1, Background=new SolidColorBrush(Styles.SeparatorColor), Margin=new Thickness(0,5,0,15) });

            // Intensity Row
            StackPanel intStack = new StackPanel();
            DockPanel intHeader = new DockPanel();
            intHeader.Children.Add(Styles.CreateLabel("Intensity"));
            _textIntensity = new TextBlock { 
                Text = _settings.Intensity + "%", 
                Foreground = new SolidColorBrush(Styles.SubTextColor), 
                HorizontalAlignment = HorizontalAlignment.Right 
            };
            DockPanel.SetDock(_textIntensity, Dock.Right);
            intHeader.Children.Add(_textIntensity);
            
            intStack.Children.Add(intHeader);

            _sliderIntensity = new Slider
            {
                Minimum = 0, Maximum = 100, Value = _settings.Intensity,
                Margin = new Thickness(0, 10, 0, 0),
                IsSnapToTickEnabled = false,
                TickFrequency = 1
            };
            _sliderIntensity.ValueChanged += (s, e) => {
                _settings.Intensity = (int)((Slider)s).Value;
                _textIntensity.Text = _settings.Intensity + "%";
                RefreshLogic();
                _settings.Save();
            };
            intStack.Children.Add(_sliderIntensity);
            controlStack.Children.Add(intStack);

            controlCard.Child = controlStack;
            mainStack.Children.Add(controlCard);

            // --- Timer Card ---
            mainStack.Children.Add(Styles.CreateHeader("SLEEP TIMER"));
            Border timerCard = CreateIOSCard();
            StackPanel timerStack = new StackPanel();
            
            StackPanel timerInput = new StackPanel { Orientation = Orientation.Horizontal, Margin=new Thickness(0,0,0,15) };
            timerInput.Children.Add(new TextBlock { 
                Text = "Turn off in", Foreground = new SolidColorBrush(Styles.TextColor), 
                VerticalAlignment = VerticalAlignment.Center, FontSize=16
            });
            _boxTimerMinutes = new TextBox { 
                Width = 50, Margin = new Thickness(10, 0, 10, 0), Text = "30", 
                Padding = new Thickness(5), TextAlignment=TextAlignment.Center, FontSize=16,
                Background=new SolidColorBrush(Styles.BackgroundColor), Foreground=new SolidColorBrush(Styles.TextColor),
                BorderThickness=new Thickness(0)
            };
            timerInput.Children.Add(_boxTimerMinutes);
            timerInput.Children.Add(new TextBlock { 
                Text = "minutes", Foreground = new SolidColorBrush(Styles.TextColor), 
                VerticalAlignment = VerticalAlignment.Center, FontSize=16
            });
            
            timerStack.Children.Add(timerInput);
            
            var timerBtnContainer = new Border(); // Placeholder
            timerStack.Children.Add(SetupTimerButton());

            _textTimerStatus = new TextBlock { 
                Text = "", Foreground = new SolidColorBrush(Styles.AccentColor), 
                Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, FontSize=14 
            };
            timerStack.Children.Add(_textTimerStatus);

            timerCard.Child = timerStack;
            mainStack.Children.Add(timerCard);


            // --- Schedule Card ---
            mainStack.Children.Add(Styles.CreateHeader("SCHEDULE"));
            Border schedCard = CreateIOSCard();
            StackPanel schedStack = new StackPanel();
            
            DockPanel schedToggle = new DockPanel();
            schedToggle.Children.Add(Styles.CreateLabel("Daily Schedule"));
            
            // Toggle Switch Simulation (CheckBox)
            _checkSchedule = new CheckBox { 
                IsChecked = _settings.ScheduleEnabled, 
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                LayoutTransform = new ScaleTransform(1.5, 1.5) // Make it bigger
            };
            _checkSchedule.Checked += (s, e) => { _settings.ScheduleEnabled = true; RefreshLogic(); _settings.Save(); };
            _checkSchedule.Unchecked += (s, e) => { _settings.ScheduleEnabled = false; RefreshLogic(); _settings.Save(); };
            DockPanel.SetDock(_checkSchedule, Dock.Right);
            schedToggle.Children.Add(_checkSchedule);
            schedStack.Children.Add(schedToggle);

            schedStack.Children.Add(new Rectangle { Height=1, Fill=new SolidColorBrush(Styles.SeparatorColor), Margin=new Thickness(0,10,0,10) });

            // Times
            StackPanel timeRows = new StackPanel();
            // Start
            DockPanel startRow = new DockPanel { Margin=new Thickness(0,5,0,5) };
            startRow.Children.Add(Styles.CreateLabel("Start"));
            var startPick = CreateTimePicker(ref _comboStartHour, ref _comboStartMin, ref _comboStartAmPm, _settings.StartTime);
            startPick.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(startPick, Dock.Right);
            startRow.Children.Add(startPick);
            timeRows.Children.Add(startRow);

            // End
            DockPanel endRow = new DockPanel { Margin=new Thickness(0,5,0,5) };
            endRow.Children.Add(Styles.CreateLabel("End"));
            var endPick = CreateTimePicker(ref _comboEndHour, ref _comboEndMin, ref _comboEndAmPm, _settings.EndTime);
            endPick.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(endPick, Dock.Right);
            endRow.Children.Add(endPick);
            timeRows.Children.Add(endRow);

            schedStack.Children.Add(timeRows);

            // Update Button
            var updateSchBtn = Styles.CreateAppleButton("Save Schedule", () => {
                _settings.StartTime = ParseTime(_comboStartHour, _comboStartMin, _comboStartAmPm);
                _settings.EndTime = ParseTime(_comboEndHour, _comboEndMin, _comboEndAmPm);
                _settings.Save();
                RefreshLogic();
                // Minimal feedback
                _statusLabel.Text = "Schedule Saved";
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                t.Tick += (ss, ee) => { _statusLabel.Text = ""; t.Stop(); };
                t.Start();
            }, false);
            schedStack.Children.Add(new Border { Height = 10 });
            schedStack.Children.Add(updateSchBtn);

            schedCard.Child = schedStack;
            mainStack.Children.Add(schedCard);
            
            // Footer Status
            _statusLabel = new TextBlock
            {
                Text = "Ready",
                Foreground = new SolidColorBrush(Styles.SubTextColor),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 10),
                FontSize = 12
            };
            mainStack.Children.Add(_statusLabel);

            this.Content = scroll;
        }

        // Helper to handle the "Button" state update which is tricky with the Helper
        private UIElement SetupTimerButton()
        {
             // Custom inline creation to keep reference
            Border b = new Border
            {
                Background = new SolidColorBrush(Styles.AccentColor),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(0, 10, 0, 10),
                Margin = new Thickness(0, 5, 0, 5),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            TextBlock tb = new TextBlock
            {
                Text = _settings.TimerActive ? "Stop Timer" : "Start Timer",
                Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            b.Child = tb;
            b.MouseLeftButtonUp += (s, e) => {
                 if (_settings.TimerActive) {
                     _settings.TimerActive = false;
                     tb.Text = "Start Timer";
                     b.Background = new SolidColorBrush(Styles.AccentColor);
                     _textTimerStatus.Text = "";
                 } else {
                     int mins;
                     if (int.TryParse(_boxTimerMinutes.Text, out mins)) {
                         _settings.TimerActive = true;
                         _settings.TimerEnd = DateTime.Now.AddMinutes(mins);
                         tb.Text = "Stop Timer";
                         b.Background = new SolidColorBrush(Styles.PrimaryColor); // Red for stop
                     }
                 }
                 RefreshLogic();
            };
            return b;
        }

        private Border CreateIOSCard()
        {
            return new Border {
                Background = new SolidColorBrush(Styles.SurfaceColor),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(15),
                Margin = new Thickness(0, 0, 0, 20)
            };
        }

        private StackPanel CreateTimePicker(ref ComboBox hour, ref ComboBox min, ref ComboBox ampm, TimeSpan initial)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            
            // Convert 24h to 12h for display
            int h = initial.Hours;
            string ap = "AM";
            if (h >= 12) { ap = "PM"; if (h > 12) h -= 12; }
            if (h == 0) h = 12;

            hour = new ComboBox { Width = 60, Margin = new Thickness(0,0,5,0) };
            for(int i=1; i<=12; i++) hour.Items.Add(i);
            hour.SelectedItem = h;
            
            min = new ComboBox { Width = 60, Margin = new Thickness(0,0,5,0) };
            for(int i=0; i<60; i+=5) min.Items.Add(i.ToString("D2"));
            min.SelectedItem = initial.Minutes.ToString("D2");

            ampm = new ComboBox { Width = 60 };
            ampm.Items.Add("AM"); ampm.Items.Add("PM");
            ampm.SelectedItem = ap;

            sp.Children.Add(hour);
            sp.Children.Add(new TextBlock { Text = ":", Foreground = Brushes.White, Margin = new Thickness(5,5,5,0) });
            sp.Children.Add(min);
            sp.Children.Add(ampm);
            return sp;
        }

        private TimeSpan ParseTime(ComboBox h, ComboBox m, ComboBox ap)
        {
            int hour = (int)h.SelectedItem;
            int min = int.Parse((string)m.SelectedItem); // string because "00"
            string tt = (string)ap.SelectedItem;
            
            if (tt == "PM" && hour < 12) hour += 12;
            if (tt == "AM" && hour == 12) hour = 0;
            return new TimeSpan(hour, min, 0);
        }

        private void InitTrayIcon()
        {
            _notifyIcon = new WinForms.NotifyIcon();
            try { _notifyIcon.Icon = new Drawing.Icon(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "src", "app.ico")); } 
            catch { _notifyIcon.Icon = Drawing.SystemIcons.Application; }
            
            _notifyIcon.Visible = true;
            _notifyIcon.Text = "Red Light Glasses";
            _notifyIcon.DoubleClick += (s, e) => { this.Show(); this.WindowState = WindowState.Normal; };

            var contextMenu = new WinForms.ContextMenu();
            contextMenu.MenuItems.Add("Show Settings", (s, e) => { this.Show(); this.WindowState = WindowState.Normal; });
            contextMenu.MenuItems.Add("Exit", (s, e) => { NativeMethods.MagUninitialize(); _notifyIcon.Visible = false; Environment.Exit(0); });
            _notifyIcon.ContextMenu = contextMenu;
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            RefreshLogic();
        }

        private void RefreshLogic()
        {
            // Priority 1: Timer
            if (_settings.TimerActive)
            {
                TimeSpan remaining = _settings.TimerEnd - DateTime.Now;
                if (remaining.TotalSeconds <= 0)
                {
                    _settings.TimerActive = false;
                    // Exit application as requested
                    try { NativeMethods.MagUninitialize(); } catch {}
                    if (_notifyIcon != null) _notifyIcon.Visible = false;
                    Environment.Exit(0);
                }
                else
                {
                    _textTimerStatus.Text = string.Format("Closing in {0:D2}:{1:D2}", (int)remaining.TotalMinutes, remaining.Seconds);
                    _statusLabel.Text = "Status: Timer Active";
                    _statusLabel.Foreground = new SolidColorBrush(Styles.AccentColor);
                    ApplyFilter(true);
                    return;
                }
            }

            // Priority 2: Schedule
            if (_settings.ScheduleEnabled)
            {
                TimeSpan now = DateTime.Now.TimeOfDay;
                bool active = false;
                
                if (_settings.StartTime < _settings.EndTime)
                {
                    active = now >= _settings.StartTime && now < _settings.EndTime;
                }
                else
                {
                    // Crossing midnight
                    active = now >= _settings.StartTime || now < _settings.EndTime;
                }

                if (active)
                {
                    _statusLabel.Text = "Status: Scheduled On";
                    _statusLabel.Foreground = new SolidColorBrush(Styles.PrimaryColor); // Green or Red
                    ApplyFilter(true);
                    return;
                }
                else
                {
                    _statusLabel.Text = "Status: Scheduled Off (Daytime)";
                    _statusLabel.Foreground = Brushes.Gray;
                    ApplyFilter(false); 
                    return;
                }
            }

            // Priority 3: Manual (Always Apply what is set if no schedule/timer)
            // But if schedule is DISABLED and Timer is OFF, do we behave as "Always On" or "Always Off"?
            // Usually "Always On" based on slider.
            
            _statusLabel.Text = "Status: Manual Mode";
            _statusLabel.Foreground = Brushes.White;
            ApplyFilter(true);
        }

        private void ApplyFilter(bool enable)
        {
            if (!enable)
            {
                // Identity
                ApplyMatrix(0, _settings.Mode);
            }
            else
            {
                ApplyMatrix(_settings.Intensity / 100.0f, _settings.Mode);
            }
        }

        private void ApplyMatrix(float intensity, FilterMode mode)
        {
            if (intensity <= 0.01f)
            {
                NativeMethods.MagSetFullscreenColorEffect(new float[] {
                    1,0,0,0,0,
                    0,1,0,0,0,
                    0,0,1,0,0,
                    0,0,0,1,0,
                    0,0,0,0,1
                });
                return;
            }

            float[] effect = null;

            switch (mode)
            {
                case FilterMode.RedShift:
                {
                    float gb = 1.0f - intensity;
                    effect = new float[] {
                        1,  0,  0,  0,  0,
                        0, gb,  0,  0,  0,
                        0,  0, gb,  0,  0,
                        0,  0,  0,  1,  0,
                        0,  0,  0,  0,  1
                    };
                    break;
                }
                case FilterMode.Grayscale:
                {
                    float inv = 1.0f - intensity;
                    // R=0.3, G=0.59, B=0.11
                    effect = new float[] {
                        inv + 0.3f*intensity,  0.3f*intensity,      0.3f*intensity,      0, 0,
                        0.59f*intensity,       inv + 0.59f*intensity, 0.59f*intensity,     0, 0,
                        0.11f*intensity,       0.11f*intensity,       inv + 0.11f*intensity, 0, 0,
                        0, 0, 0, 1, 0,
                        0, 0, 0, 0, 1
                    };
                    break;
                }
                case FilterMode.Amber:
                {
                    float bScale = 1.0f - intensity;
                    float gScale = 1.0f - (intensity * 0.5f);
                    effect = new float[] {
                        1,      0,      0,      0, 0,
                        0,      gScale, 0,      0, 0,
                        0,      0,      bScale, 0, 0,
                        0,      0,      0,      1, 0,
                        0,      0,      0,      0, 1
                    };
                    break;
                }
                case FilterMode.Inverted:
                {
                    // partial inversion not really a thing, it's flip or not. 
                    // But we can blend? Let's just do full if > 50% or linear interpolate?
                    // Linear interpolate identity -> invert
                    // Identity: 1, 0, 0...
                    // Invert: -1, 0, 0... + 1 offset
                    
                    // Actually, let's keep inversion binary or simple shift for now to avoid complexity
                    effect = new float[] {
                        -1, 0,  0,  0,  0,
                        0, -1,  0,  0,  0,
                        0,  0, -1,  0,  0,
                        0,  0,  0,  1,  0,
                        1,  1,  1,  0,  1 
                    };
                    break;
                }
            }

            if (effect != null)
                NativeMethods.MagSetFullscreenColorEffect(effect);
        }

        protected override void OnStateChanged(EventArgs e)
        {
            if (this.WindowState == WindowState.Minimized) this.Hide();
            base.OnStateChanged(e);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = true;
            this.Hide();
        }
    }

    public class Program
    {
        static Mutex mutex = new Mutex(true, "{8F6F0AC4-B9A1-45fd-A8CF-72F04E6BDE8F}");

        [STAThread]
        public static void Main()
        {
            if (mutex.WaitOne(TimeSpan.Zero, true))
            {
                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                app.Run(new MainWindow());
                mutex.ReleaseMutex();
            }
            else
            {
                MessageBox.Show("Red Light Glasses is already running. Please check your system tray.", "Application Running", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
