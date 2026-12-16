using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DeskPins.Core;

namespace DeskPins.App
{
    public static class Ui
    {
        private static Dictionary<string, string> language = new Dictionary<string, string>();
        public static string CurrentLanguage { get; private set; } = Localization.Chinese;
        public static void LoadLanguage(string file)
        {
            if (string.IsNullOrWhiteSpace(file) || file == Localization.Chinese) { language = new Dictionary<string, string>(); CurrentLanguage = Localization.Chinese; }
            else if (file == Localization.English) { language = Localization.Dictionary(Localization.English); CurrentLanguage = Localization.English; }
            else { language = LoadLanguageDictionary(file); CurrentLanguage = file; }
        }
        private static Dictionary<string, string> LoadLanguageDictionary(string file) { using (var stream = System.IO.File.OpenRead(file)) return (Dictionary<string, string>)new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Dictionary<string, string>), new System.Runtime.Serialization.Json.DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }).ReadObject(stream); }
        public static string Text(string text) { if (string.IsNullOrEmpty(text)) return text; string translated; return language.TryGetValue(text, out translated) ? translated : text; }
        public static string StateText(NoteState state)
        {
            switch (state)
            {
                case NoteState.Desktop: return Text("桌面");
                case NoteState.Stored: return Text("已收藏");
                case NoteState.Closed: return Text("已关闭");
                case NoteState.Sleeping: return Text("休眠中");
                case NoteState.Recurring: return Text("重复提醒");
                default: return Text("未知状态");
            }
        }
        private static readonly Dictionary<string, Brush> brushCache = new Dictionary<string, Brush>();
        private static readonly DropShadowEffect noteShadow = CreateNoteShadow();
        private static DropShadowEffect CreateNoteShadow() { var effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Direction = 270, Opacity = .32, Color = Colors.Black }; effect.Freeze(); return effect; }
        public static Effect NoteShadow(bool enabled) { return enabled ? noteShadow : null; }
        public static Brush Brush(string color) { Brush cached; if (color != null && brushCache.TryGetValue(color, out cached)) return cached; try { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); b.Freeze(); brushCache[color] = b; return b; } catch { return Brushes.LightYellow; } }
        public static Brush TextOn(string color)
        {
            try
            {
                var luminance = RelativeLuminance((Color)ColorConverter.ConvertFromString(color));
                var blackContrast = (luminance + .05) / .05;
                var whiteContrast = 1.05 / (luminance + .05);
                return blackContrast >= whiteContrast ? Brushes.Black : Brushes.White;
            }
            catch { return Brushes.Black; }
        }
        private static double RelativeLuminance(Color color) { return .2126 * LinearChannel(color.R) + .7152 * LinearChannel(color.G) + .0722 * LinearChannel(color.B); }
        private static double LinearChannel(byte value) { var channel = value / 255d; return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4); }
        public static Button Button(string text, Action click, double width = double.NaN) { return CreateButton(text, click, width, false, false); }
        public static Button PrimaryButton(string text, Action click, double width = double.NaN) { return CreateButton(text, click, width, true, false); }
        public static Button DangerButton(string text, Action click, double width = double.NaN) { return CreateButton(text, click, width, false, true); }
        private static Button CreateButton(string text, Action click, double width, bool primary, bool danger)
        {
            var b = new Button { Content = Text(text), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(4), MinHeight = 30, Width = width, Style = UiTheme.ButtonStyle(primary, danger) };
            b.Click += (s, e) => { try { click(); } catch (Exception ex) { Error(ex, Window.GetWindow(b)); } }; return b;
        }
        public static void FitDialog(Window window, double minWidth = 360, double minHeight = 240)
        {
            var area = SystemParameters.WorkArea; window.MaxWidth = area.Width; window.MaxHeight = area.Height; window.MinWidth = Math.Min(minWidth, area.Width); window.MinHeight = Math.Min(minHeight, area.Height); window.UseLayoutRounding = true; window.SnapsToDevicePixels = true;
            if (!window.ShowInTaskbar && window.Owner == null) window.Owner = ActiveWindow(window);
            if (window.Owner != null) window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        public static Window ActiveWindow(Window exclude = null)
        {
            if (Application.Current == null) return null;
            foreach (Window candidate in Application.Current.Windows) if (candidate != exclude && candidate.IsActive && candidate.IsVisible) return candidate;
            return null;
        }
        public static void DialogContent(Window window, UIElement body, params UIElement[] buttons)
        {
            UiTheme.Apply(window);
            var root = new DockPanel();
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 8, 12, 8) };
            foreach (var button in buttons) bar.Children.Add(button);
            var footer = new Border { Background = UiTheme.Background, BorderBrush = UiTheme.Border, BorderThickness = new Thickness(0, 1, 0, 0), Child = bar };
            DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(16) });
            window.Content = root;
        }
        public static MenuItem Item(string text, Action click, string shortcut = "", bool? check = null, bool enabled = true)
        {
            var m = new MenuItem { Header = Text(text), InputGestureText = shortcut, IsCheckable = check.HasValue, IsChecked = check ?? false, IsEnabled = enabled };
            m.Click += (s, e) => { e.Handled = true; try { click(); } catch (Exception ex) { Error(ex, Window.GetWindow(m)); } }; return m;
        }
        public static MenuItem Sub(string text, params object[] items)
        {
            var m = new MenuItem { Header = Text(text) };
            foreach (var i in items) m.Items.Add(i);
            // 默认 WPF 子菜单 Popup 使用 HorizontalOffset=-2 让右侧展开时轻微压住父菜单；翻转到左侧时同方向偏移会留下缝隙，
            // 鼠标穿过缝隙容易触发菜单关闭。子菜单打开时把水平偏移归零，左右两侧都贴紧父菜单。
            m.SubmenuOpened += (s, e) =>
            {
                var popup = m.Template == null ? null : m.Template.FindName("PART_Popup", m) as System.Windows.Controls.Primitives.Popup;
                if (popup != null) popup.HorizontalOffset = 0;
            };
            return m;
        }
        public static void Error(Exception ex, Window owner = null) { owner = owner ?? ActiveWindow(); if (owner != null && owner.IsVisible) MessageBox.Show(owner, Text(ex.Message), "DeskPins", MessageBoxButton.OK, MessageBoxImage.Warning); else MessageBox.Show(Text(ex.Message), "DeskPins", MessageBoxButton.OK, MessageBoxImage.Warning); }
        public static string Ask(string title, string label, string initial = "", bool password = false, Window owner = null)
        {
            var window = new Window { Title = Text(title), Width = 420, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Owner = owner };
            FitDialog(window, 360, 0);
            var panel = new StackPanel(); panel.Children.Add(new TextBlock { Text = Text(label), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            TextBox text = null; PasswordBox secret = null; if (password) { secret = new PasswordBox { Margin = new Thickness(0, 0, 0, 12) }; System.Windows.Automation.AutomationProperties.SetName(secret, Text(label)); panel.Children.Add(secret); } else { text = new TextBox { Text = initial, Margin = new Thickness(0, 0, 0, 12) }; System.Windows.Automation.AutomationProperties.SetName(text, Text(label)); panel.Children.Add(text); }
            string result = null;
            var ok = PrimaryButton("确定", () => { result = password ? secret.Password : text.Text; window.DialogResult = true; }); ok.IsDefault = true;
            var cancel = Button("取消", () => window.Close()); cancel.IsCancel = true; DialogContent(window, panel, ok, cancel);
            window.Loaded += (s, e) => window.Dispatcher.BeginInvoke(new Action(() => { if (password) { secret.Focus(); secret.SelectAll(); } else { text.Focus(); text.SelectAll(); } }), System.Windows.Threading.DispatcherPriority.Input); window.ShowDialog(); return result;
        }
        public static bool Confirm(string message, Window owner = null) { owner = owner ?? ActiveWindow(); return (owner != null && owner.IsVisible ? MessageBox.Show(owner, Text(message), "DeskPins", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) : MessageBox.Show(Text(message), "DeskPins", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)) == MessageBoxResult.Yes; }
        private static string TranslateFilter(string filter) { if (string.IsNullOrEmpty(filter)) return filter; var parts = filter.Split('|'); for (int i = 0; i < parts.Length; i += 2) parts[i] = Text(parts[i]); return string.Join("|", parts); }
        public static string OpenFile(string filter, Window owner = null) { var d = new Microsoft.Win32.OpenFileDialog { Filter = TranslateFilter(filter) }; owner = owner ?? ActiveWindow(); return (owner == null ? d.ShowDialog() : d.ShowDialog(owner)) == true ? d.FileName : null; }
        public static string SaveFile(string filter, string name = "", Window owner = null) { var d = new Microsoft.Win32.SaveFileDialog { Filter = TranslateFilter(filter), FileName = name }; owner = owner ?? ActiveWindow(); return (owner == null ? d.ShowDialog() : d.ShowDialog(owner)) == true ? d.FileName : null; }
        public static string Color(string initial)
        {
            using (var d = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.ColorTranslator.FromHtml(initial) }) return d.ShowDialog() == System.Windows.Forms.DialogResult.OK ? "#" + d.Color.R.ToString("X2") + d.Color.G.ToString("X2") + d.Color.B.ToString("X2") : null;
        }
        public static void Field(Panel panel, string label, FrameworkElement control) { panel.Children.Add(new TextBlock { Text = Text(label), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 2, 4) }); System.Windows.Automation.AutomationProperties.SetName(control, Text(label)); control.Margin = new Thickness(2); if (control is TextBox) ((TextBox)control).Padding = new Thickness(5); panel.Children.Add(control); }
        public static void ValidateLanguage(string file) { if (string.IsNullOrWhiteSpace(file) || file == Localization.Chinese || file == Localization.English) return; LoadLanguageDictionary(file); }
        public static bool TryParseGesture(string text, out Key key, out ModifierKeys modifiers)
        {
            key = Key.None; modifiers = ModifierKeys.None; if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Trim().Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i].Trim();
                if (string.Equals(part, "Ctrl", StringComparison.OrdinalIgnoreCase) || string.Equals(part, "Control", StringComparison.OrdinalIgnoreCase)) { modifiers |= ModifierKeys.Control; continue; }
                if (string.Equals(part, "Alt", StringComparison.OrdinalIgnoreCase)) { modifiers |= ModifierKeys.Alt; continue; }
                if (string.Equals(part, "Shift", StringComparison.OrdinalIgnoreCase)) { modifiers |= ModifierKeys.Shift; continue; }
                if (string.Equals(part, "Win", StringComparison.OrdinalIgnoreCase) || string.Equals(part, "Windows", StringComparison.OrdinalIgnoreCase)) { modifiers |= ModifierKeys.Windows; continue; }
                if (i != parts.Length - 1) return false;
                if (part.Length == 1 && part[0] >= '0' && part[0] <= '9') key = Key.D0 + (part[0] - '0');
                else if (string.Equals(part, "Enter", StringComparison.OrdinalIgnoreCase)) key = Key.Return;
                else if (string.Equals(part, "Esc", StringComparison.OrdinalIgnoreCase)) key = Key.Escape;
                else if (string.Equals(part, "Backspace", StringComparison.OrdinalIgnoreCase)) key = Key.Back;
                else
                {
                    try { key = (Key)new KeyConverter().ConvertFromString(part); }
                    catch { return false; }
                }
            }
            return key != Key.None;
        }
        public static string FormatGesture(Key key, ModifierKeys modifiers)
        {
            var parts = new List<string>();
            if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
            if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
            if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
            if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
            string name = key == Key.Return ? "Enter" : key == Key.Escape ? "Escape" : key == Key.Back ? "Backspace" : key >= Key.D0 && key <= Key.D9 ? ((char)('0' + (key - Key.D0))).ToString() : new KeyConverter().ConvertToString(key);
            if (string.IsNullOrWhiteSpace(name)) return null;
            parts.Add(name);
            return string.Join("+", parts);
        }
        public static double Number(string s, double fallback) { double n; return double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out n) && !double.IsNaN(n) && !double.IsInfinity(n) ? n : fallback; }
    }
}
