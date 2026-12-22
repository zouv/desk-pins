using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskPins.Core;

namespace DeskPins.App
{
    public sealed class NoteWindow : Window
    {
        public readonly Note Note;
        public readonly AppHost Host;
        public TextEditor TextEditor { get; private set; }
        public ImageEditor ImageEditor { get; private set; }
        public bool Alarming { get { return alarming; } }
        public const double TitleBarHeight = 22;
        private const string NoteTabDragFormat = "DeskPins.NoteTab";
        private readonly Border frame, title, tabBar, titleDropIndicator;
        private readonly Border soloBadge;
        private readonly TextBlock caption, indicator;
        private readonly Button closeButton;
        private readonly Grid content, titleStrip;
        private readonly StackPanel skinButtons, tabStrip;
        private string tabSignature = "";
        private readonly List<TabState> tabStates = new List<TabState>();
        private sealed class TabState { public Note Note; public Border Tab; public TextBlock Label; public bool Active, Hovered; }
        private bool draggingTitle;
        private int dragCursorX, dragCursorY;
        private double dragStartLeft, dragStartTop;
        private int contentVersion;
        private bool contentLoaded;
        private string activeSkin = "";
        private readonly DispatcherTimer saveTimer, fontSizeTipTimer;
        private readonly Border fontSizeTip;
        private readonly TextBlock fontSizeTipText;
        private DispatcherTimer alarmTimer;
        private DispatcherTimer ghostTimer;
        private bool? ghostTransparent;
        private bool internalChange, closing, movingGroup, alarming, dirty, resizing, directionChord, directionCtrlHeld, directionShiftHeld, indicatorHover;
        private double oldLeft, oldTop;
        private string lastFind = "";
        private int alarmStep;
        public NoteWindow(AppHost host, Note note)
        {
            Host = host; Note = note; Title = "DeskPins · " + note.DisplayTitle; ShowInTaskbar = false; WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize; MinWidth = 100; MinHeight = 24;
            Resources[typeof(ScrollBar)] = UiTheme.ThinScrollBarStyle(); Loaded += (s, e) => UiTheme.ApplyThinScrollBars(this);
            UseLayoutRounding = true; SnapsToDevicePixels = true; Background = Ui.Brush(note.Color);
            var root = new Grid(); root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TitleBarHeight) }); root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            frame = new Border { BorderThickness = new Thickness(1), BorderBrush = Brushes.DimGray, Child = root }; Content = frame;
            titleStrip = new Grid(); titleStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) }); titleStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); titleStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); titleStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); titleStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            indicator = new TextBlock { Cursor = Cursors.Hand };
            indicator.MouseEnter += (s, e) => { indicatorHover = true; UpdatePinIndicator(); };
            indicator.MouseLeave += (s, e) => { indicatorHover = false; UpdatePinIndicator(); };
            indicator.MouseLeftButtonDown += (s, e) => { e.Handled = true; if (e.ClickCount > 1) return; Toggle("top"); };
            titleStrip.Children.Add(indicator); caption = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 120, Margin = new Thickness(4, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.White }; Grid.SetColumn(caption, 1); titleStrip.Children.Add(caption);
            soloBadge = new Border
            {
                Child = new TextBlock { Text = "SOLO", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White },
                Background = Ui.Brush(UiTheme.SoloColor), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 6, 0),
                ToolTip = Ui.Text("Solo 模式：仅显示此便签"), Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };
            Grid.SetColumn(soloBadge, 2); titleStrip.Children.Add(soloBadge);
            var close = new Button { Content = "×", FontSize = 15, Padding = new Thickness(0), Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0), ToolTip = Ui.Text("关闭便签（可恢复）") }; closeButton = close;
            var closeTemplate = new ControlTemplate(typeof(Button));
            var closeOuter = new FrameworkElementFactory(typeof(Border));
            closeOuter.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var closeBorder = new FrameworkElementFactory(typeof(Border));
            closeBorder.SetValue(Border.MarginProperty, new Thickness(2));
            closeBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            closeBorder.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            var closeContent = new FrameworkElementFactory(typeof(ContentPresenter));
            closeContent.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            closeContent.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            closeBorder.AppendChild(closeContent);
            closeOuter.AppendChild(closeBorder);
            closeTemplate.VisualTree = closeOuter;
            var closeHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            closeHover.Setters.Add(new Setter(UIElement.OpacityProperty, .75));
            closeTemplate.Triggers.Add(closeHover);
            closeButton.Template = closeTemplate; skinButtons = new StackPanel { Orientation = Orientation.Horizontal }; Grid.SetColumn(skinButtons, 3); titleStrip.Children.Add(skinButtons); Grid.SetColumn(close, 4); titleStrip.Children.Add(close); close.Click += (s, e) => { Flush(); Host.CloseNotes(Note); };
            title = new Border { Child = titleStrip }; root.Children.Add(title);
            title.MouseLeftButtonDown += DragTitle;
            title.MouseMove += (s, e) => { if (!draggingTitle && !indicatorHover && e.LeftButton == MouseButtonState.Pressed && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { Flush(); var copy = Host.Library.Copy(Note); Host.Focus(copy); try { Host.Windows[copy.Id].DragMove(); } catch (InvalidOperationException) { } } }; title.MouseMove += TitleMouseMove; title.MouseLeftButtonUp += FinishTitleDrag; title.LostMouseCapture += (s, e) => { if (draggingTitle) { draggingTitle = false; Host.HideTitleDragIndicators(); } };
            title.MouseRightButtonUp += (s, e) => { if (alarming) { StopAlarm(true); e.Handled = true; return; } var menu = Menu(); menu.PlacementTarget = title; menu.IsOpen = true; e.Handled = true; };
            content = new Grid(); Grid.SetRow(content, 1); root.Children.Add(content);
            tabStrip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            var tabScroll = new ScrollViewer { Content = tabStrip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, CanContentScroll = false };
            tabScroll.PreviewMouseWheel += (s, e) => { if (tabScroll.ScrollableWidth <= 0) return; tabScroll.ScrollToHorizontalOffset(tabScroll.HorizontalOffset - e.Delta); e.Handled = true; };
            tabBar = new Border { Height = 20, Background = Brushes.Transparent, Child = tabScroll, Visibility = Visibility.Collapsed, AllowDrop = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
            tabBar.DragOver += (s, e) => { if (e.Data.GetDataPresent(NoteTabDragFormat)) { e.Effects = DragDropEffects.Move; e.Handled = true; ShowDropIndicator(DropBoundary(tabStates.Count)); } };
            tabBar.DragLeave += (s, e) => { if (e.Data.GetDataPresent(NoteTabDragFormat)) HideDropIndicator(); };
            tabBar.Drop += (s, e) => { HideDropIndicator(); var noteId = e.Data.GetData(NoteTabDragFormat) as string; if (string.IsNullOrEmpty(noteId)) return; e.Effects = DragDropEffects.Move; e.Handled = true; Host.MoveTabToGroupEnd(noteId, Note.Id); };
            Grid.SetColumn(tabBar, 1); titleStrip.Children.Add(tabBar);
            titleDropIndicator = new Border { Width = 2, Height = 16, Background = SystemParameters.HighContrast ? SystemColors.HighlightBrush : UiTheme.Accent, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, IsHitTestVisible = false, Margin = new Thickness(0, 0, 0, 0) };
            Grid.SetColumnSpan(titleDropIndicator, 5); Panel.SetZIndex(titleDropIndicator, 30); titleStrip.Children.Add(titleDropIndicator);
            fontSizeTipText = new TextBlock { Foreground = Brushes.White, FontSize = 11, Tag = "FontSizeTipText" };
            fontSizeTip = new Border { Child = fontSizeTipText, Background = Ui.Brush("#E6474747"), CornerRadius = new CornerRadius(3), Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(0, 6, 6, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, IsHitTestVisible = false, Tag = "FontSizeTip" };
            Grid.SetRow(fontSizeTip, 1); Panel.SetZIndex(fontSizeTip, 10); root.Children.Add(fontSizeTip);
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) }; saveTimer.Tick += (s, e) => Flush();
            fontSizeTipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) }; fontSizeTipTimer.Tick += (s, e) => { fontSizeTipTimer.Stop(); fontSizeTip.Visibility = Visibility.Collapsed; };
            CreateEditor();
            SourceInitialized += (s, e) =>
            {
                Native.ToolWindow(this);
                var src = PresentationSource.FromVisual(this) as HwndSource;
                if (src != null) src.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) => { if (msg == 0x0011 || (msg == 0x0016 && w.ToInt64() != 0)) Host.BeginSessionEnding(); else if (msg == 0x0016) Host.CancelSessionEnding(); return IntPtr.Zero; });
                ApplyGhostState();
            };
            Activated += (s, e) => { ApplyAppearance(); Host.NoteActivated(this); Host.BringStacksForward(); }; Deactivated += (s, e) => { ResetDirectionChord(); Flush(); ApplyAppearance(); };
            LocationChanged += Location; SizeChanged += (s, e) => { if (internalChange || Note.Rolled) return; Note.Width = Width; Note.Height = Height; Note.ExpandedHeight = Height; QueueSave(); };
            PreviewKeyDown += HandleKeyDown; PreviewKeyUp += HandleKeyUp;
            PreviewMouseLeftButtonDown += (s, e) => { if (alarming) StopAlarm(false); };
            PreviewMouseWheel += (s, e) => { if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return; Zoom(e.Delta); e.Handled = true; };
            MouseLeave += (s, e) => { if (Note.Ghost) UpdateGhostHitTest(); };
            PreviewMouseMove += (s, e) => { if (Note.Ghost) UpdateGhostHitTest(); };
            Closing += ClosingWindow; Closed += (s, e) => { saveTimer.Stop(); fontSizeTipTimer.Stop(); if (alarmTimer != null) alarmTimer.Stop(); if (ghostTimer != null) ghostTimer.Stop(); };
            AllowDrop = true; DragOver += (s, e) => { if (e.Data.GetDataPresent(NoteTabDragFormat)) { e.Effects = DragDropEffects.Move; e.Handled = true; ShowDropIndicatorFromWindowX(e.GetPosition(this).X); } }; DragLeave += (s, e) => { if (e.Data.GetDataPresent(NoteTabDragFormat)) HideDropIndicator(); }; Drop += DropFiles; ApplyModel();
            WindowResize.Attach(this, 100, 40, () => !Note.Rolled,
                () => { resizing = true; if (alarming) StopAlarm(false); Flush(); },
                () => { resizing = false; oldLeft = Left; oldTop = Top; Note.Left = Left; Note.Top = Top; Note.Width = Width; if (!Note.Rolled) Note.Height = Note.ExpandedHeight = Height; QueueSave(); Flush(); },
                () => !(Host.Library.Catalog.Settings.LockPreventsMove && Note.Locked), OverPinIndicator);
        }
        // 左侧 6px Pin 色块与 WindowResize 的左边框热区重叠，必须让色块优先接收点击与悬停。
        private bool OverPinIndicator(Point point)
        {
            if (indicator.ActualWidth <= 0 || indicator.ActualHeight <= 0) return false;
            var origin = indicator.TranslatePoint(new Point(0, 0), this);
            return point.X >= origin.X && point.X <= origin.X + indicator.ActualWidth && point.Y >= origin.Y && point.Y <= origin.Y + indicator.ActualHeight;
        }
        private void ApplyTextEditorSettings()
        {
            var settings = Host.Library.Catalog.Settings;
            TextEditor.LinksClickable = settings.LinksClickable; TextEditor.CustomLinkSchemes = settings.CustomLinkSchemes; TextEditor.CheckboxTrailingSpace = settings.CheckboxTrailingSpace; TextEditor.MarkdownAutoFormat = settings.MarkdownAutoFormat;
            TextEditor.Background = Ui.Brush(Note.Color); TextEditor.VerticalScrollBarVisibility = Note.Scrollbar ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        }
        private void LoadTextContent()
        {
            if (closing || TextEditor == null || !Host.Library.Notes.ContainsKey(Note.Id)) return;
            bool previous = internalChange; internalChange = true;
            try
            {
                Host.Library.Load(Note);
                TextEditor.Read(Note);
                TextEditor.IsReadOnly = Note.Locked;
                ApplyTextEditorSettings();
                contentLoaded = true;
            }
            finally { internalChange = previous; }
            if (IsLoaded) Dispatcher.BeginInvoke(new Action(AutoSize), DispatcherPriority.Background);
        }
        private void CreateEditor()
        {
            internalChange = true; content.Children.Clear();
            int version = ++contentVersion; contentLoaded = false;
            if (Note.Kind == NoteKind.Text)
            {
                TextEditor = new TextEditor(); ImageEditor = null;
                ApplyTextEditorSettings();
                TextEditor.TextChanged += (s, e) => { if (!internalChange) { QueueSave(); Dispatcher.BeginInvoke(new Action(AutoSize), DispatcherPriority.Background); } };
                TextEditor.LinkEdited += (s, e) => { if (!internalChange) { QueueSave(); Dispatcher.BeginInvoke(new Action(AutoSize), DispatcherPriority.Background); } };
                TextEditor.PreviewMouseRightButtonDown += (s, e) => { if (TextEditor.Selection.IsEmpty) return; var position = TextEditor.GetPositionFromPoint(e.GetPosition(TextEditor), true); if (position != null && TextEditor.Selection.Start.CompareTo(position) <= 0 && TextEditor.Selection.End.CompareTo(position) >= 0) e.Handled = true; };
                TextEditor.PreviewMouseRightButtonUp += (s, e) => { if (alarming) { StopAlarm(true); e.Handled = true; return; } var menu = TextMenu(); menu.PlacementTarget = TextEditor; menu.IsOpen = true; e.Handled = true; }; TextEditor.PreviewMouseLeftButtonDown += (s, e) => { Host.Select(null, false); };
                content.Children.Add(TextEditor);
                if (Host.IsTestMode) LoadTextContent();
                else Dispatcher.BeginInvoke(new Action(() => { if (version != contentVersion) return; try { LoadTextContent(); } catch (Exception ex) { Host.Log(ex.Message); } }), DispatcherPriority.Background);
            }
            else
            {
                TextEditor = null; ImageEditor = new ImageEditor { Locked = Note.Locked, BackgroundColor = ((SolidColorBrush)Ui.Brush(Note.Color)).Color, MaxUndo = Host.Library.Catalog.Settings.ImageUndoLevels, SaveFormat = Host.Library.Catalog.Settings.ImageSaveType }; ImageEditor.Changed += () => QueueSave(); ImageEditor.PreviewMouseRightButtonUp += (s, e) => { var menu = ImageMenu(); menu.PlacementTarget = ImageEditor; menu.IsOpen = true; e.Handled = true; }; var scroll = new ScrollViewer { Content = ImageEditor, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; content.Children.Add(scroll);
                if (Host.IsTestMode) { Host.Library.Load(Note); ImageEditor.Read(Note.Body); contentLoaded = true; }
                else Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != contentVersion || closing || ImageEditor == null || !Host.Library.Notes.ContainsKey(Note.Id)) return;
                    try { Host.Library.Load(Note); ImageEditor.Read(Note.Body); contentLoaded = true; }
                    catch (Exception ex) { Host.Log(ex.Message); }
                }), DispatcherPriority.Background);
            }
            internalChange = false;
            UiTheme.QueueThinScrollBars(this);
        }
        public void Zoom(int delta)
        {
            var settings = Host.Library.Catalog.Settings;
            if (TextEditor != null)
            {
                var sizes = TextEditor.Scale(delta, settings.ZoomMinFontSize, settings.ZoomMaxFontSize);
                ShowFontSizeTip(sizes.Item1, sizes.Item2);
            }
            else
            {
                ImageEditor.Scale = Math.Max(.1, Math.Min(4, ImageEditor.Scale * (delta > 0 ? 1.1 : .9)));
                ImageEditor.InvalidateMeasure();
            }
            QueueSave();
        }
        private void ShowFontSizeTip(double minimum, double maximum)
        {
            string size = minimum.ToString("0");
            if (minimum != maximum) size += "–" + maximum.ToString("0");
            fontSizeTipText.Text = Ui.Text("字号：") + size + " px";
            fontSizeTip.Visibility = Visibility.Visible; fontSizeTipTimer.Stop(); fontSizeTipTimer.Start();
        }
        public void ReloadContent() { CreateEditor(); ApplyModel(); }
        public void ApplyModel()
        {
            internalChange = true; var requested = new Rect(Note.Left, Note.Top, Note.Width, Note.Rolled ? 24 : Math.Max(40, Note.Height)); var bounds = Host.Library.Catalog.Settings.KeepOnScreen ? Native.Clamp(requested) : new Rect(requested.Left, requested.Top, Math.Max(100, requested.Width), Math.Max(24, requested.Height)); Left = bounds.Left; Top = bounds.Top; Width = bounds.Width; Height = Note.Rolled ? 24 : bounds.Height; oldLeft = Left; oldTop = Top; content.Visibility = Note.Rolled ? Visibility.Collapsed : Visibility.Visible; Topmost = Note.Topmost; ApplyAppearance(); internalChange = false;
        }
        public void RefreshAppearance() { ApplyAppearance(); }
        private void ApplyAppearance()
        {
            Title = "DeskPins · " + Note.DisplayTitle; Topmost = Note.Topmost;
            Background = content.Background = Ui.Brush(Note.Color); title.Background = IsActive ? Ui.Brush(UiTheme.TitleActiveColor) : Ui.Brush(UiTheme.TitleInactiveColor);
            bool soloActive = Host.SoloId == Note.Id;
            soloBadge.Visibility = soloActive ? Visibility.Visible : Visibility.Collapsed;
            soloBadge.Background = SystemParameters.HighContrast ? SystemColors.HighlightBrush : Ui.Brush(UiTheme.SoloColor);
            ((TextBlock)soloBadge.Child).Foreground = SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : Brushes.White;
            var stack = Note.StackId == "" ? null : Host.Library.Catalog.Stacks.FirstOrDefault(s => s.Id == Note.StackId);
            caption.Foreground = closeButton.Foreground = Brushes.White;
            closeButton.Background = stack != null ? Ui.Brush(stack.Color) : Brushes.Transparent;
            if (stack != null) closeButton.Foreground = Ui.TextOn(stack.Color);
            frame.Effect = Ui.NoteShadow(Host.Library.Catalog.Settings.ShowShadow);
            caption.Text = (Note.Attachment != null ? "📎 " : "") + (Note.AlarmUtc.HasValue ? "◷ " : "") + Note.DisplayTitle; caption.ToolTip = Note.DisplayTitle + "\n" + Ui.Text("创建：") + Note.CreatedUtc.ToLocalTime() + "\n" + Ui.Text("修改：") + Note.ModifiedUtc.ToLocalTime() + (Note.AlarmUtc.HasValue ? "\n" + Ui.Text("闹钟：") + Note.AlarmUtc.Value.ToLocalTime() : "");
            closeButton.ToolTip = Ui.Text("关闭便签（可恢复）");
            if (TextEditor != null) { TextEditor.IsReadOnly = Note.Locked; TextEditor.Background = Ui.Brush(Note.Color); TextEditor.VerticalScrollBarVisibility = Note.Scrollbar ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden; TextEditor.LinksClickable = Host.Library.Catalog.Settings.LinksClickable; TextEditor.CustomLinkSchemes = Host.Library.Catalog.Settings.CustomLinkSchemes; TextEditor.CheckboxTrailingSpace = Host.Library.Catalog.Settings.CheckboxTrailingSpace; TextEditor.MarkdownAutoFormat = Host.Library.Catalog.Settings.MarkdownAutoFormat; }
            if (ImageEditor != null) { ImageEditor.Locked = Note.Locked; ImageEditor.BackgroundColor = ((SolidColorBrush)Ui.Brush(Note.Color)).Color; ImageEditor.MaxUndo = Host.Library.Catalog.Settings.ImageUndoLevels; ImageEditor.SaveFormat = Host.Library.Catalog.Settings.ImageSaveType; }
            ApplyOpacity();
            content.Opacity = Note.Secret && !IsActive ? 0 : 1; frame.BorderBrush = Host.Selected.Contains(Note.Id) ? Brushes.DodgerBlue : Brushes.DimGray; frame.BorderThickness = new Thickness(1);
            var path = string.IsNullOrWhiteSpace(Note.SkinPath) ? Host.Library.Catalog.Settings.SkinPath : Note.SkinPath; var skin = Host.GetSkin(path); if (activeSkin != path) { activeSkin = path; skinButtons.Children.Clear(); if (skin?.Buttons != null) foreach (var item in skin.Buttons) { var action = item.Action; var button = new Button { Content = item.Text, FontSize = 10, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, Padding = new Thickness(4, 0, 4, 0), ToolTip = action }; button.Click += (s, e) => Run(action); skinButtons.Children.Add(button); } }
            if (skin != null) { title.Background = Ui.Brush(skin.TitleColor); caption.Foreground = Ui.Brush(skin.TitleTextColor); frame.BorderBrush = Ui.Brush(skin.BorderColor); }
            if (soloActive) { frame.BorderThickness = new Thickness(2); frame.BorderBrush = SystemParameters.HighContrast ? SystemColors.HighlightBrush : Ui.Brush(UiTheme.SoloColor); }
            ApplyGhostState();
            UpdateTabBar();
            UpdatePinIndicator();
        }
        private void ApplyGhostState()
        {
            if (!Note.Ghost)
            {
                if (ghostTimer != null) ghostTimer.Stop();
                ghostTransparent = false;
                Native.SetGhost(this, false);
                return;
            }
            if (ghostTimer == null)
            {
                ghostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                ghostTimer.Tick += (s, e) => UpdateGhostHitTest();
            }
            if (!ghostTimer.IsEnabled) ghostTimer.Start();
            UpdateGhostHitTest();
        }
        private void UpdateGhostHitTest() { SetGhostStyle(Native.IsCursorOverTitleBar(this, TitleBarHeight)); }
        private void SetGhostStyle(bool overTitleBar)
        {
            if (new WindowInteropHelper(this).Handle == IntPtr.Zero) return;
            if (!Note.Ghost)
            {
                ghostTransparent = false;
                Native.SetGhost(this, false);
                return;
            }
            bool transparent = !overTitleBar;
            if (ghostTransparent == transparent) return;
            ghostTransparent = transparent;
            Native.SetGhost(this, transparent);
        }
        private void UpdatePinIndicator()
        {
            indicator.Background = Note.Topmost ? Ui.Brush(UiTheme.PinColor) : indicatorHover ? Ui.Brush(UiTheme.PinHoverColor) : title.Background;
            indicator.ToolTip = Ui.Text("切换置顶");
        }
        private void ApplyOpacity()
        {
            Opacity = Math.Max(.1, Math.Min(1, Note.Opacity));
        }
        public void QueueSave() { if (internalChange || closing) return; dirty = true; saveTimer.Stop(); saveTimer.Start(); }
        public void Flush()
        {
            saveTimer.Stop(); if (internalChange || closing || !dirty || !Host.Library.Notes.ContainsKey(Note.Id)) return;
            if (!contentLoaded)
            {
                // 懒加载尚未完成时编辑器仍为空，绝不能把空 RTF/图片写回；这里只保存窗口几何（Note.Body 为 null 时仓库只更新 metadata）。
                if (!alarming) { Note.Left = Left; Note.Top = Top; Note.Width = Width; if (!Note.Rolled) Note.Height = Note.ExpandedHeight = Height; }
                Host.Library.Save(Note); dirty = false; return;
            }
            if (TextEditor != null) TextEditor.Write(Note); else if (ImageEditor != null) Note.Body = ImageEditor.Bytes();
            if (!alarming) Note.Left = Left; Note.Top = Top; Note.Width = Width; if (!Note.Rolled) Note.Height = Note.ExpandedHeight = Height;
            Host.Library.Save(Note); dirty = false;
        }
        public void CloseInternal(bool save = true) { if (save) Flush(); closing = true; Close(); }
        public void ToggleRoll()
        {
            Flush(); var settings = Host.Library.Catalog.Settings;
            if (!Note.Rolled)
            {
                if (settings.RolledDifferentPosition)
                {
                    Note.ExpandedLeft = Note.Left; Note.ExpandedTop = Note.Top;
                    if (Note.RolledLeft.HasValue && Note.RolledTop.HasValue) { Note.Left = Note.RolledLeft.Value; Note.Top = Note.RolledTop.Value; }
                }
                Note.Rolled = true;
            }
            else
            {
                if (settings.RolledDifferentPosition)
                {
                    Note.RolledLeft = Note.Left; Note.RolledTop = Note.Top;
                    if (Note.ExpandedLeft.HasValue && Note.ExpandedTop.HasValue) { Note.Left = Note.ExpandedLeft.Value; Note.Top = Note.ExpandedTop.Value; }
                }
                Note.Rolled = false; Note.Height = Note.ExpandedHeight;
            }
            Host.Library.Save(Note); ApplyModel();
        }
        public void Toggle(string property)
        {
            switch (property) { case "top": Note.Topmost = !Note.Topmost; break; case "lock": Note.Locked = !Note.Locked; break; case "ghost": Note.Ghost = !Note.Ghost; break; case "secret": Note.Secret = !Note.Secret; break; case "scroll": Note.Scrollbar = !Note.Scrollbar; break; case "stand": Note.Stand = !Note.Stand; break; }
            Host.Library.Save(Note); ApplyAppearance();
        }
        public void StartAlarm()
        {
            if (Note.Rolled) { Note.Rolled = false; ApplyModel(); }
            Show(); Activate(); alarming = true; alarmStep = 0; Host.PlayAlarm(); if (alarmTimer == null) { alarmTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) }; alarmTimer.Tick += (s, e) => { alarmStep++; if (Host.Library.Catalog.Settings.AlarmFlash) frame.BorderBrush = alarmStep % 2 == 0 ? Brushes.Red : Brushes.Yellow; if (Host.Library.Catalog.Settings.AlarmJiggle) { internalChange = true; Left = Note.Left + (alarmStep % 2 == 0 ? 3 : -3); internalChange = false; } }; }
            alarmTimer.Start();
        }
        private void StopAlarm(bool snooze) { alarming = false; if (alarmTimer != null) alarmTimer.Stop(); internalChange = true; Left = Note.Left; oldLeft = Left; internalChange = false; Host.StopSound(); ApplyAppearance(); if (snooze) { Note.AlarmUtc = DateTime.UtcNow.AddMinutes(Host.Library.Catalog.Settings.SnoozeMinutes); Host.Library.Save(Note); } }
        private void DragTitle(object sender, MouseButtonEventArgs e)
        {
            if (alarming) { StopAlarm(false); return; }
            if (e.ClickCount == 2)
            {
                var action = Host.Library.Catalog.Settings.DoubleClickAction;
                if (string.IsNullOrWhiteSpace(action)) action = Host.Library.Catalog.Settings.DoubleClickRoll ? "roll" : "none";
                if (action == "roll") ToggleRoll(); else if (action == "manage") Host.Manage();
                e.Handled = true; return;
            }
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (ctrl) { if (Host.Selected.Contains(Note.Id)) Host.Selected.Remove(Note.Id); else Host.Selected.Add(Note.Id); foreach (var w in Host.Windows.Values) w.RefreshAppearance(); Host.BringStacksForward(); return; }
            if (Host.Library.Catalog.Settings.LockPreventsMove && Note.Locked) return;
            Host.Select(Note, shift);
            dragStartLeft = Left; dragStartTop = Top;
            if (!Native.TryGetCursorPoint(out dragCursorX, out dragCursorY)) return;
            draggingTitle = true; title.CaptureMouse(); e.Handled = true;
        }
        private void TitleMouseMove(object sender, MouseEventArgs e)
        {
            if (!draggingTitle || e.LeftButton != MouseButtonState.Pressed) return;
            int cx, cy;
            if (!Native.TryGetCursorPoint(out cx, out cy)) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1, sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
            double left = dragStartLeft + (cx - dragCursorX) / sx, top = dragStartTop + (cy - dragCursorY) / sy;
            if (Math.Abs(left - Left) > .01) Left = left;
            if (Math.Abs(top - Top) > .01) Top = top;
            Host.UpdateTitleDragIndicator(this, cx, cy);
            e.Handled = true;
        }
        private void FinishTitleDrag(object sender, MouseButtonEventArgs e)
        {
            if (!draggingTitle) return;
            draggingTitle = false;
            if (title.IsMouseCaptured) title.ReleaseMouseCapture();
            Host.HideTitleDragIndicators();
            if (Host.TryMergeDraggedWindow(this)) { e.Handled = true; return; }
            if (Math.Abs(Left - dragStartLeft) > .1 || Math.Abs(Top - dragStartTop) > .1) Host.SnapAfterDrag(this, (Keyboard.Modifiers & ModifierKeys.Alt) != 0);
            Flush(); Host.SaveSelected();
            e.Handled = true;
        }
        private void Location(object sender, EventArgs e)
        {
            if (internalChange || movingGroup) return;
            if (resizing) { oldLeft = Left; oldTop = Top; Note.Left = Left; Note.Top = Top; return; }
            double dx = Left - oldLeft, dy = Top - oldTop; oldLeft = Left; oldTop = Top;
            Host.MoveSelected(this, dx, dy); Note.Left = Left; Note.Top = Top; QueueSave();
        }
        public void MoveBy(double dx, double dy) { movingGroup = true; Left += dx; Top += dy; oldLeft = Left; oldTop = Top; Note.Left = Left; Note.Top = Top; movingGroup = false; QueueSave(); }
        private void AutoSize()
        {
            if (Note.Scrollbar || Note.Rolled || TextEditor == null || !IsLoaded) return; var rect = TextEditor.Document.ContentEnd.GetCharacterRect(LogicalDirection.Backward); if (rect.IsEmpty) return; double height = Math.Max(60, Math.Min(SystemParameters.WorkArea.Height - 40, rect.Bottom + 34)); if (Math.Abs(height - Height) < 2) return; double bottom = Top + Height; internalChange = true; Height = height; if (Note.Stand) Top = bottom - height; internalChange = false; Note.Height = Note.ExpandedHeight = height; QueueSave();
        }
        private void ClosingWindow(object sender, CancelEventArgs e) { if (closing || Host.Exiting || Host.SessionEnding) { Flush(); return; } try { Host.Log("便签窗口收到关闭请求：number=" + Note.Number); } catch { } e.Cancel = true; Flush(); Host.CloseNotes(Note); }
        private void DropFiles(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(NoteTabDragFormat))
            {
                HideDropIndicator();
                var noteId = e.Data.GetData(NoteTabDragFormat) as string;
                if (!string.IsNullOrEmpty(noteId) && noteId != Note.Id) Host.MoveTabRelativeTo(noteId, Note.Id, true);
                e.Effects = DragDropEffects.Move; e.Handled = true; return;
            }
            if (Note.Locked) return; if (e.Data.GetDataPresent(DataFormats.FileDrop)) { var files = (string[])e.Data.GetData(DataFormats.FileDrop); if (files.Length == 1 && Host.IsImage(files[0]) && (Note.Kind == NoteKind.Image || string.IsNullOrWhiteSpace(TextEditor.PlainText))) { Host.LoadImage(Note, files[0]); ReloadContent(); } else if (TextEditor != null) foreach (var file in files) { TextEditor.InsertText(((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? file : new Uri(file).AbsoluteUri) + "\n"); } e.Handled = true; }
        }
        private static Color LightenColor(Color c, double amount)
        {
            return Color.FromArgb(c.A, (byte)Math.Min(255, c.R + (255 - c.R) * amount), (byte)Math.Min(255, c.G + (255 - c.G) * amount), (byte)Math.Min(255, c.B + (255 - c.B) * amount));
        }
        private static Color DarkenColor(Color c, double amount)
        {
            return Color.FromArgb(c.A, (byte)Math.Max(0, c.R * (1 - amount)), (byte)Math.Max(0, c.G * (1 - amount)), (byte)Math.Max(0, c.B * (1 - amount)));
        }
        private static string HexColor(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }
        private void ApplyTabState(TabState state)
        {
            var baseBrush = title.Background as SolidColorBrush;
            Color baseColor = baseBrush != null ? baseBrush.Color : Color.FromRgb(0x4A, 0x4A, 0x4A);
            bool high = SystemParameters.HighContrast;
            Brush rest, hover, foreground;
            if (high)
            {
                rest = state.Active ? SystemColors.HighlightBrush : Brushes.Transparent;
                hover = state.Active ? SystemColors.HighlightBrush : SystemColors.WindowBrush;
                foreground = state.Active ? SystemColors.HighlightTextBrush : caption.Foreground;
                state.Tab.BorderThickness = new Thickness(0); state.Tab.BorderBrush = Brushes.Transparent;
            }
            else
            {
                string selectedHex = HexColor(LightenColor(baseColor, 0.24));
                string unselectedHex = HexColor(DarkenColor(baseColor, 0.24));
                rest = state.Active ? Ui.Brush(selectedHex) : Ui.Brush(unselectedHex);
                hover = Ui.Brush(HexColor(LightenColor(baseColor, state.Active ? 0.32 : 0.08)));
                foreground = state.Active ? Ui.TextOn(selectedHex) : caption.Foreground;
                state.Tab.BorderThickness = state.Active ? new Thickness(0) : new Thickness(1);
                state.Tab.BorderBrush = state.Active ? Brushes.Transparent : Ui.Brush(HexColor(LightenColor(baseColor, 0.18)));
            }
            state.Tab.Background = state.Hovered ? hover : rest;
            state.Label.Foreground = foreground;
            state.Label.FontWeight = state.Active ? FontWeights.SemiBold : FontWeights.Normal;
            state.Tab.ToolTip = state.Note.DisplayTitle + (state.Note.Attachment != null ? " · " + Ui.Text("附着窗口") : "") + (state.Active ? " · " + Ui.Text("当前页签") : "");
        }
        private double DropBoundary(int slot)
        {
            if (tabStates.Count == 0) return 0;
            if (slot <= 0) return tabStates[0].Tab.TranslatePoint(new Point(0, 0), titleStrip).X;
            if (slot >= tabStates.Count) { var last = tabStates[tabStates.Count - 1].Tab; return last.TranslatePoint(new Point(last.ActualWidth, 0), titleStrip).X; }
            return tabStates[slot].Tab.TranslatePoint(new Point(0, 0), titleStrip).X;
        }
        private int DropSlot(double stripX)
        {
            if (tabBar.Visibility != Visibility.Visible || tabStates.Count == 0) return 1;
            int slot = 0;
            foreach (var state in tabStates)
            {
                var origin = state.Tab.TranslatePoint(new Point(0, 0), titleStrip);
                if (stripX >= origin.X + state.Tab.ActualWidth / 2) slot++;
                else break;
            }
            return slot;
        }
        public int DropSlotFromWindowX(double windowX) { return DropSlot(windowX - 1); }
        public void ShowDropIndicatorFromWindowX(double windowX) { ShowDropIndicator(windowX - 1); }
        private void ShowDropIndicator(double stripX)
        {
            double x = tabBar.Visibility == Visibility.Visible && tabStates.Count > 0 ? DropBoundary(DropSlot(stripX)) : stripX;
            double max = Math.Max(0, titleStrip.ActualWidth - 2);
            titleDropIndicator.Margin = new Thickness(Math.Max(0, Math.Min(max, x - 1)), 0, 0, 0);
            titleDropIndicator.Visibility = Visibility.Visible;
        }
        public void HideDropIndicator() { titleDropIndicator.Visibility = Visibility.Collapsed; }
        private void UpdateTabBar()
        {
            bool grouped = !string.IsNullOrEmpty(Note.TabGroupId);
            var members = grouped ? Host.TabGroupMembers(Note.TabGroupId) : new List<Note>();
            if (!grouped || members.Count < 2)
            {
                caption.Visibility = Visibility.Visible;
                tabBar.Visibility = Visibility.Collapsed;
                if (tabStates.Count > 0) { tabStrip.Children.Clear(); tabStates.Clear(); }
                tabSignature = ""; return;
            }
            caption.Visibility = Visibility.Collapsed;
            tabBar.Visibility = Visibility.Visible;
            string signature = Note.TabGroupId + "|" + string.Join(";", members.Select(m => m.Id + ":" + m.DisplayTitle + ":" + m.Color + ":" + (m.AlarmUtc.HasValue ? "1" : "0") + ":" + (m.Attachment != null ? "1" : "0")));
            if (signature != tabSignature)
            {
                tabSignature = signature;
                tabStrip.Children.Clear(); tabStates.Clear();
                foreach (var member in members)
                {
                    var target = member;
                    var label = new TextBlock { Text = target.DisplayTitle, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 7, 0), MaxWidth = 84, TextTrimming = TextTrimming.CharacterEllipsis };
                    var body = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    body.Children.Add(label);
                    var state = new TabState { Note = target, Label = label };
                    var tab = new Border { Height = 18, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(3), Cursor = Cursors.Hand, Child = body, AllowDrop = true };
                    state.Tab = tab;
                    tab.MouseEnter += (s, e) => { state.Hovered = true; ApplyTabState(state); };
                    tab.MouseLeave += (s, e) => { state.Hovered = false; ApplyTabState(state); };
                    Point downPoint = new Point(); bool pressed = false, dragging = false;
                    tab.MouseLeftButtonDown += (s, e) =>
                    {
                        if (e.ChangedButton != MouseButton.Left) return;
                        pressed = true; dragging = false; downPoint = e.GetPosition(this); tab.CaptureMouse(); e.Handled = true;
                    };
                    tab.MouseMove += (s, e) =>
                    {
                        if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
                        var point = e.GetPosition(this);
                        if (Math.Abs(point.X - downPoint.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - downPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                        pressed = false; dragging = true; tab.ReleaseMouseCapture();
                        var effect = DragDrop.DoDragDrop(tab, new DataObject(NoteTabDragFormat, target.Id), DragDropEffects.Move);
                        if (effect == DragDropEffects.None && Host.Library.Notes.ContainsKey(target.Id) && Host.Library.Notes[target.Id].TabGroupId == Note.TabGroupId)
                            Host.DetachGroupTab(target.Id, new Point(Left + 24, Top + 44));
                    };
                    tab.MouseLeftButtonUp += (s, e) =>
                    {
                        if (!pressed) return;
                        pressed = false; tab.ReleaseMouseCapture();
                        if (!dragging) Host.ActivateGroupTab(Note, target.Id);
                    };
                    tab.LostMouseCapture += (s, e) => { if (pressed && !dragging) pressed = false; };
                    tab.DragOver += (s, e) =>
                    {
                        if (!e.Data.GetDataPresent(NoteTabDragFormat)) return;
                        e.Effects = DragDropEffects.Move; e.Handled = true;
                        bool after = e.GetPosition(tab).X > tab.ActualWidth / 2;
                        ShowDropIndicator(tab.TranslatePoint(new Point(after ? tab.ActualWidth : 0, 0), titleStrip).X);
                    };
                    tab.Drop += (s, e) =>
                    {
                        HideDropIndicator();
                        var sourceId = e.Data.GetData(NoteTabDragFormat) as string;
                        if (string.IsNullOrEmpty(sourceId)) return;
                        e.Effects = DragDropEffects.Move; e.Handled = true;
                        if (sourceId == target.Id) return;
                        bool after = e.GetPosition(tab).X > tab.ActualWidth / 2;
                        Host.MoveTabRelativeTo(sourceId, target.Id, after);
                    };
                    var tabMenu = new ContextMenu();
                    tabMenu.Items.Add(Ui.Item("移出分组", () => Host.DetachGroupTab(target.Id, null)));
                    tab.ContextMenu = tabMenu;
                    tabStrip.Children.Add(tab);
                    tabStates.Add(state);
                }
            }
            string activeId = Host.ActiveGroupTabId(Note.TabGroupId);
            foreach (var state in tabStates)
            {
                state.Active = state.Note.Id == activeId;
                ApplyTabState(state);
            }
        }
        private void HandleKeyDown(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key; var mods = Keyboard.Modifiers;
            if (Host.Library.Catalog.Settings.ShiftCtrlDirection && TextEditor != null)
            {
                if (key == Key.LeftShift || key == Key.RightShift) directionShiftHeld = true;
                else if (key == Key.LeftCtrl || key == Key.RightCtrl) directionCtrlHeld = true;
                else directionChord = false;
                if (directionShiftHeld && directionCtrlHeld) directionChord = true;
            }
            else { directionChord = directionCtrlHeld = directionShiftHeld = false; }
            if (mods == ModifierKeys.Alt && key == Key.F4) { Run("close"); e.Handled = true; return; }
            if (key == Key.Escape) { ImageEditor?.CancelEdit(); Host.Select(null, false); if (alarming) StopAlarm(false); e.Handled = true; return; }
            if (mods == ModifierKeys.Control && key == Key.F4) { Run("close"); e.Handled = true; return; }
            if (key == Key.Apps) { var menu = mods == ModifierKeys.Shift ? (TextEditor != null ? TextMenu() : ImageMenu()) : Menu(); menu.PlacementTarget = this; menu.IsOpen = true; e.Handled = true; return; }
            if (TextEditor != null && mods == ModifierKeys.Shift && key == Key.Delete) { TextEditor.DeleteLine(); e.Handled = true; return; }
            if (mods == ModifierKeys.Control && (key == Key.OemOpenBrackets || key == Key.OemCloseBrackets || key == Key.OemMinus || key == Key.OemPlus)) { bool larger = key == Key.OemCloseBrackets || key == Key.OemPlus; Zoom(larger ? 120 : -120); e.Handled = true; return; }
            string action = Host.ActionFor(key, mods);
            if (action != null) { Run(action); e.Handled = true; return; }
            if (mods == ModifierKeys.Alt && key >= Key.D0 && key <= Key.D9) { ApplyStyle((int)key - (int)Key.D0); e.Handled = true; return; }
            if ((mods & ModifierKeys.Alt) != 0 && (key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down)) { double dx = key == Key.Left ? -5 : key == Key.Right ? 5 : 0, dy = key == Key.Up ? -5 : key == Key.Down ? 5 : 0; if ((mods & ModifierKeys.Control) != 0) { if (dx != 0) Width = Math.Max(100, Width + dx); if (dy != 0 && !Note.Rolled) Height = Math.Max(40, Height + dy); } else MoveBy(dx, dy); QueueSave(); e.Handled = true; return; }
            if (ImageEditor != null && mods == ModifierKeys.Shift && key == Key.E) { if (Clipboard.ContainsImage()) ImageEditor.PasteInto(Clipboard.GetImage()); e.Handled = true; return; }
            if (ImageEditor != null && mods == ModifierKeys.Shift && key == Key.S) { Run("image-size"); e.Handled = true; return; }
            if (ImageEditor != null && mods == ModifierKeys.Shift && key == Key.Delete) { ImageEditor.FillSelection(true); e.Handled = true; return; }
            if (ImageEditor != null && mods == ModifierKeys.None) { var tools = new[] { Key.S, Key.P, Key.T, Key.N, Key.E, Key.L, Key.A, Key.R, Key.F, Key.C, Key.D }; int index = Array.IndexOf(tools, key); if (index >= 0) { ImageEditor.Tool = (ImageTool)index; e.Handled = true; } else if (key == Key.Enter) { ImageEditor.Crop(); e.Handled = true; } else if (key == Key.Delete) { ImageEditor.FillSelection(false); e.Handled = true; } else if (key == Key.B) { ImageEditor.AddBorder(); e.Handled = true; } else if (key == Key.G || key == Key.Z || key == Key.J || key == Key.M || key == Key.U) { ImageEditor.Transform(key == Key.G ? "gray" : key == Key.Z ? "blur" : key == Key.J ? "jitter" : key == Key.M ? "mirror" : "flip"); e.Handled = true; } else if (key == Key.Left || key == Key.Right) { ImageEditor.Transform(key == Key.Left ? "left" : "right"); e.Handled = true; } }
        }
        private void HandleKeyUp(object sender, KeyEventArgs e)
        {
            if (!Host.Library.Catalog.Settings.ShiftCtrlDirection || TextEditor == null) { directionChord = directionCtrlHeld = directionShiftHeld = false; return; }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.LeftShift || key == Key.RightShift) directionShiftHeld = false;
            else if (key == Key.LeftCtrl || key == Key.RightCtrl) directionCtrlHeld = false;
            else return;
            // 两个修饰键都松开后才切换一次，避免重复 KeyUp / 长按重复触发两次开关。
            if (directionChord && !directionShiftHeld && !directionCtrlHeld)
            {
                directionChord = false; TextEditor.ToggleDirection(); e.Handled = true;
            }
        }
        private void ResetDirectionChord() { directionChord = directionCtrlHeld = directionShiftHeld = false; }
        public void Run(string action)
        {
            try
            {
                switch (action)
                {
                    case "new": Host.New(); break;
                    case "new-color": var created = Host.New(); created.Color = Note.Color; Host.Library.Save(created); break;
                    case "close": Flush(); Host.CloseNotes(Note); break;
                    case "delete": Flush(); Host.DeleteNotes(Note); break;
                    case "top": Toggle("top"); break;
                    case "lock": Toggle("lock"); break;
                    case "roll": ToggleRoll(); break;
                    case "solo": Host.Solo(Note); break;
                    case "title": var name = Ui.Ask("设置标题", "便签标题", Note.Title); if (name != null) { Note.Title = name; Host.Library.Save(Note); ApplyAppearance(); } break;
                    case "manage": Host.Manage(); break;
                    case "settings": Host.Settings(); break;
                    case "send-many": Flush(); Host.SendCustom(Note); break;
                    case "reply": Host.Reply(Note, false); break;
                    case "reply-secret": Host.Reply(Note, true); break;
                    case "source": Host.EditSource(Note); break;
                    case "log": Host.OpenLog(); break;
                    case "transfer": Flush(); Host.TransferFile(Note, true); break;
                    case "quote": if (TextEditor != null) TextEditor.Quote(); break;
                    case "format-copy": if (TextEditor != null) TextEditor.CopyFormat(); break;
                    case "format-paste": if (TextEditor != null) TextEditor.PasteFormat(); break;
                    case "skin-reset": Note.SkinPath = ""; Host.Library.Save(Note); ApplyAppearance(); break;
                    case "width-left": double edge = Left + Width; Run("width"); Left = edge - Width; QueueSave(); break;
                    case "alarm": Flush(); new ScheduleWindow(Host, Note, false, false).ShowDialog(); break;
                    case "sleep": Flush(); new ScheduleWindow(Host, Note, true, false).ShowDialog(); break;
                    case "repeat": Flush(); new ScheduleWindow(Host, Note, true, true).ShowDialog(); break;
                    case "tomorrow": Flush(); Host.Library.Sleep(Note, DateTime.Today.AddDays(1).AddHours(Host.Library.Catalog.Settings.TomorrowHour).AddMinutes(Host.Library.Catalog.Settings.TomorrowMinute).AddSeconds(1).ToUniversalTime()); break;
                    case "find": var find = Ui.Ask("查找", "查找文本", lastFind); if (find != null) { lastFind = find; if (TextEditor != null && !TextEditor.Find(lastFind)) MessageBox.Show(Ui.Text("未找到。"), "DeskPins"); } break;
                    case "find-next": if (TextEditor != null) TextEditor.Find(lastFind); break;
                    case "save": Flush(); Host.Export(Note); break;
                    case "save-all": Host.FlushAll(); break;
                    case "print": Host.Print(this); break;
                    case "paste": Host.Paste(this); break;
                    case "copy": if (TextEditor != null) TextEditor.Copy(); else ImageEditor.CopySelection(); break;
                    case "cut": if (TextEditor != null) TextEditor.Cut(); else { ImageEditor.CopySelection(); ImageEditor.FillSelection(false); } break;
                    case "paste-plain": if (TextEditor != null && Clipboard.ContainsText()) TextEditor.InsertText(Clipboard.GetText()); break;
                    case "copy-plain": if (TextEditor != null) { var plain = TextEditor.SelectedPlainText; if (!string.IsNullOrEmpty(plain)) Clipboard.SetText(plain); } break;
                    case "convert-image": if (contentLoaded && !Note.Locked && TextEditor != null && string.IsNullOrWhiteSpace(new TextRange(TextEditor.Document.ContentStart, TextEditor.Document.ContentEnd).Text)) { Note.Kind = NoteKind.Image; Note.Body = new byte[0]; CreateEditor(); QueueSave(); ApplyAppearance(); } break;
                    case "cycle": Host.Cycle(Note, 1); break;
                    case "cycle-back": Host.Cycle(Note, -1); break;
                    case "undo": if (ImageEditor != null) ImageEditor.Undo(); else TextEditor.Undo(); break;
                    case "redo": if (ImageEditor != null) ImageEditor.Undo(true); else TextEditor.Redo(); break;
                    case "size": var size = Ui.Ask("便签尺寸", "宽,高", ((int)Width) + "," + ((int)Height)); if (size != null) { var parts = size.Split(','); if (parts.Length == 2) { Width = Math.Max(100, Ui.Number(parts[0], Width)); Height = Math.Max(40, Ui.Number(parts[1], Height)); Note.Scrollbar = true; QueueSave(); ApplyAppearance(); } } break;
                    case "width": Width = Math.Max(100, Math.Min(800, (TextEditor?.PlainText ?? Note.PlainText ?? "").Split('\n').Select(l => l.Length).DefaultIfEmpty(1).Max() * Note.FontSize * .6 + 24)); QueueSave(); break;
                    case "image-size": if (ImageEditor != null && !Note.Locked) { var dimensions = Ui.Ask("图片尺寸", "宽,高", ImageEditor.Image.PixelWidth + "," + ImageEditor.Image.PixelHeight); if (dimensions != null) { var parts = dimensions.Split(','); int width, height; if (parts.Length != 2 || !int.TryParse(parts[0], out width) || !int.TryParse(parts[1], out height)) throw new ArgumentException("请输入两个整数，例如 320,240。"); ImageEditor.ResizeImage(width, height); } } break;
                    case "skin": var file = Ui.OpenFile("便签皮肤|*.json"); if (file != null) { Host.ValidateSkin(file); Note.SkinPath = file; Host.Library.Save(Note); ApplyAppearance(); } break;
                    default: if (TextEditor != null) TextEditor.Format(action); break;
                }
            }
            catch (Exception ex) { Ui.Error(ex); }
        }
        public void ApplyStyle(int index)
        {
            var style = Host.Library.Catalog.Settings.Styles[index]; if (TextEditor != null && !TextEditor.Selection.IsEmpty) { if (Note.Locked) return; TextEditor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(style.FontName)); TextEditor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, Math.Max(1, Math.Round(style.FontSize, MidpointRounding.AwayFromZero))); TextEditor.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, Ui.Brush(style.Foreground)); QueueSave(); }
            else { style.Apply(Note); if (TextEditor != null && !Note.Locked) { TextEditor.SelectAll(); TextEditor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(style.FontName)); TextEditor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, Math.Max(1, Math.Round(style.FontSize, MidpointRounding.AwayFromZero))); TextEditor.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, Ui.Brush(style.Foreground)); TextEditor.Selection.Select(TextEditor.Document.ContentEnd, TextEditor.Document.ContentEnd); } QueueSave(); Flush(); ApplyAppearance(); }
        }
        private ContextMenu Menu()
        {
            var m = new ContextMenu();
            m.Items.Add(Ui.Item("设置标题…", () => Run("title"), Host.ShortcutFor("title")));
            m.Items.Add(Ui.Item("设置颜色…", () => Host.SetColor(Note)));
            m.Items.Add(Ui.Item("属性…", () => NotePropertiesWindow.Show(Host, Note, this)));
            var styles = Ui.Sub("设为样式");
            for (int i = 0; i < 10; i++) { int ix = i; styles.Items.Add(Ui.Item(Host.Library.Catalog.Settings.Styles[i].Name, () => ApplyStyle(ix), "Alt+" + i)); }
            m.Items.Add(styles);
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Item("置顶", () => Toggle("top"), Host.ShortcutFor("top"), Note.Topmost));
            m.Items.Add(Ui.Item("卷起", () => ToggleRoll(), Host.ShortcutFor("roll"), Note.Rolled));
            m.Items.Add(Ui.Item("锁定内容", () => Toggle("lock"), Host.ShortcutFor("lock"), Note.Locked));
            m.Items.Add(Ui.Item("Solo", () => Host.Solo(Note), Host.ShortcutFor("solo"), Host.SoloId == Note.Id));
            var opacity = Ui.Sub("不透明度");
            foreach (var percent in new[] { 100, 90, 80, 70, 60, 50, 40, 30, 20 }) { var value = percent; opacity.Items.Add(Ui.Item(value + "%", () => { Note.Opacity = value / 100d; Host.Library.Save(Note); ApplyAppearance(); }, "", Math.Abs(Note.Opacity - value / 100d) < .01)); }
            m.Items.Add(opacity);
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Item("闹钟…", () => Run("alarm"), Host.ShortcutFor("alarm")));
            var sleep = Ui.Sub("休眠");
            foreach (var minutes in new[] { 5, 15, 30, 60, 180, 1440 }) { int value = minutes; sleep.Items.Add(Ui.Item(value >= 60 ? value / 60 + " " + Ui.Text("小时") : value + " " + Ui.Text("分钟"), () => { Flush(); Host.Library.Sleep(Note, DateTime.UtcNow.AddMinutes(value)); })); }
            sleep.Items.Add(Ui.Item("明天", () => Run("tomorrow"), Host.ShortcutFor("tomorrow")));
            sleep.Items.Add(Ui.Item("自定义…", () => Run("sleep"), Host.ShortcutFor("sleep")));
            sleep.Items.Add(Ui.Item("重复…", () => Run("repeat"), Host.ShortcutFor("repeat")));
            m.Items.Add(sleep);
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Item(Note.Attachment == null ? "附着到窗口…" : "修改附着…", () => new AttachWindow(Host, Note).ShowDialog()));
            if (Note.Attachment != null)
                m.Items.Add(Ui.Item("Detach", () => { Flush(); Host.Library.Atomic(() => { Note.Attachment = null; Host.Library.Save(Note); }); Host.UpdateAttachments(); }));
            m.Items.Add(Ui.Item("标签…", () => Host.Tags(Note)));
            var organize = Ui.Sub("整理到");
            var stored = Ui.Sub("存入文件夹");
            stored.Items.Add(Ui.Item("根目录", () => { Flush(); Host.Library.Move(Note, NoteState.Stored); }));
            foreach (var folder in Host.Library.Catalog.Folders) { var f = folder; stored.Items.Add(Ui.Item(Host.FolderPath(f), () => { Flush(); Host.EnsureUnlocked(f); Host.Library.Move(Note, NoteState.Stored, f.Id); })); }
            organize.Items.Add(stored);
            var stacks = Ui.Sub("放入堆叠");
            stacks.Items.Add(Ui.Item("移出堆叠", () => Host.SetNoteStack(Note, ""), enabled: !string.IsNullOrEmpty(Note.StackId)));
            stacks.Items.Add(Ui.Item("新建堆叠…", () => Host.NewStack(Note)));
            foreach (var stack in Host.Library.Catalog.Stacks) { var st = stack; stacks.Items.Add(Ui.Item(st.Name, () => Host.SetNoteStack(Note, st.Id), check: Note.StackId == st.Id)); }
            organize.Items.Add(stacks);
            m.Items.Add(organize);
            var tabGroup = Ui.Sub("标签组");
            if (Host.Selected.Count > 1) tabGroup.Items.Add(Ui.Item("合并所选为标签组", () => Host.CreateTabGroup(Host.Selected.Select(id => { Note selected; return Host.Library.Notes.TryGetValue(id, out selected) ? selected : null; }).Where(x => x != null))));
            foreach (var other in Host.Library.Notes.Values.Where(x => x.Id != Note.Id && x.State == NoteState.Desktop).OrderBy(x => x.Number).Take(20))
            {
                var targetNote = other;
                tabGroup.Items.Add(Ui.Item(Ui.Text("合并到") + " " + targetNote.DisplayTitle, () => Host.AddNoteToGroup(Note, targetNote)));
            }
            if (!string.IsNullOrEmpty(Note.TabGroupId)) tabGroup.Items.Add(Ui.Item("移出标签组", () => Host.DetachGroupTab(Note.Id, null)));
            if (tabGroup.Items.Count > 0) m.Items.Add(tabGroup);
            m.Items.Add(Ui.Item("发送到…", () => { Flush(); Host.SendCustom(Note); }, Host.ShortcutFor("send-many")));
            m.Items.Add(new Separator());
            var behavior = Ui.Sub("显示与行为");
            behavior.Items.Add(Ui.Item("点击穿透", () => Toggle("ghost"), "", Note.Ghost));
            behavior.Items.Add(Ui.Item("秘密便签", () => Toggle("secret"), "", Note.Secret));
            behavior.Items.Add(Ui.Item("滚动模式", () => Toggle("scroll"), "", Note.Scrollbar));
            behavior.Items.Add(Ui.Item("自动调整高度时固定底边", () => Toggle("stand"), "", Note.Stand));
            behavior.Items.Add(new Separator());
            behavior.Items.Add(Ui.Item("设置皮肤…", () => Run("skin"), Host.ShortcutFor("skin")));
            behavior.Items.Add(Ui.Item("恢复默认皮肤", () => { Note.SkinPath = ""; Host.Library.Save(Note); ApplyAppearance(); }));
            m.Items.Add(behavior);
            var transfer = Ui.Sub("导出与传输");
            transfer.Items.Add(Ui.Item("保存为…", () => Run("save"), Host.ShortcutFor("save")));
            transfer.Items.Add(Ui.Item("打印…", () => Run("print"), Host.ShortcutFor("print")));
            transfer.Items.Add(new Separator());
            transfer.Items.Add(Ui.Item("复制到传输文件…", () => { Flush(); Host.TransferFile(Note, false); }));
            transfer.Items.Add(Ui.Item("发送到传输文件并关闭…", () => { Flush(); Host.TransferFile(Note, true); }));
            m.Items.Add(transfer);
            Host.AddExtensionMenus(m, Note);
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Item("复制便签", () => { Flush(); Host.Focus(Host.Library.Copy(Note)); }));
            m.Items.Add(Ui.Item("新建便签", () => Host.New(), Host.ShortcutFor("new")));
            m.Items.Add(Ui.Item("管理便签…", () => Run("manage"), Host.ShortcutFor("manage")));
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Item("关闭（可恢复）", () => Run("close"), Host.ShortcutFor("close")));
            m.Items.Add(Ui.Item("永久删除…", () => Run("delete"), Host.ShortcutFor("delete")));
            return m;
        }
        private ContextMenu TextMenu()
        {
            return TextContextMenu.Build(TextEditor, Host, Run, () => Host.Paste(this));
        }
        private ContextMenu ImageMenu()
        {
            var m = new ContextMenu(); var tools = new[] { "选择", "画笔", "文字", "编号", "橡皮擦", "直线", "箭头", "矩形", "填充", "椭圆", "取色" }; foreach (ImageTool tool in Enum.GetValues(typeof(ImageTool))) { var t = tool; m.Items.Add(Ui.Item(tools[(int)tool], () => ImageEditor.Tool = t, check: ImageEditor.Tool == t, enabled: !Note.Locked || t == ImageTool.Select)); }
            m.Items.Add(new Separator()); m.Items.Add(Ui.Item("画笔颜色…", () => { var c = Ui.Color("#FF0000"); if (c != null) ImageEditor.PenColor = ((SolidColorBrush)Ui.Brush(c)).Color; })); m.Items.Add(Ui.Item("画笔宽度…", () => { var v = Ui.Ask("画笔宽度", "像素", ImageEditor.PenWidth.ToString()); if (v != null) ImageEditor.PenWidth = Math.Max(1, Math.Min(80, Ui.Number(v, 3))); })); m.Items.Add(Ui.Item("载入图片…", () => { var p = Ui.OpenFile("图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif"); if (p != null) { Host.LoadImage(Note, p); ReloadContent(); } })); m.Items.Add(Ui.Item("粘贴图片", () => Host.Paste(this))); m.Items.Add(Ui.Item("复制选区", () => ImageEditor.CopySelection())); m.Items.Add(Ui.Item("粘贴到图片内", () => { if (Clipboard.ContainsImage()) ImageEditor.PasteInto(Clipboard.GetImage()); }, "Shift+E")); m.Items.Add(Ui.Item("增加边框", () => ImageEditor.AddBorder())); m.Items.Add(Ui.Item("裁剪到选区", () => ImageEditor.Crop(), enabled: !Note.Locked && !ImageEditor.Selection.IsEmpty && ImageEditor.Selection.Width >= 1 && ImageEditor.Selection.Height >= 1)); m.Items.Add(Ui.Item("调整图片大小…", () => Run("image-size"), "Shift+S")); foreach (var pair in new[] { new[] { "向左旋转", "left" }, new[] { "向右旋转", "right" }, new[] { "水平镜像", "mirror" }, new[] { "垂直翻转", "flip" }, new[] { "灰度", "gray" }, new[] { "模糊", "blur" }, new[] { "抖动", "jitter" } }) { var action = pair[1]; m.Items.Add(Ui.Item(pair[0], () => ImageEditor.Transform(action))); }
            m.Items.Add(Ui.Item("撤销", () => ImageEditor.Undo(), Host.ShortcutFor("undo"), enabled: ImageEditor.CanUndo)); m.Items.Add(Ui.Item("重做", () => ImageEditor.Undo(true), Host.ShortcutFor("redo"), enabled: ImageEditor.CanRedo)); return m;
        }
    }
}
