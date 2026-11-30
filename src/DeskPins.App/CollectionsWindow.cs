using System;
using System.Linq;
using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskPins.Core;

namespace DeskPins.App
{
    public sealed class CollectionsWindow : Window
    {
        public CollectionsWindow(AppHost host, string type)
        {
            Title = Ui.Text(type == "friends" ? "联系人" : type == "folders" ? "收藏文件夹" : "标签");
            Width = 680; Height = 520; WindowStartupLocation = WindowStartupLocation.CenterScreen; ShowInTaskbar = false;
            UiTheme.Apply(this); Ui.FitDialog(this, 460, 320);
            var panel = new DockPanel();
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) }; DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
            header.Children.Add(new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeights.SemiBold });
            header.Children.Add(new TextBlock { Text = Ui.Text("选择项目后编辑；删除项目不会删除便签内容。"), Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) }; DockPanel.SetDock(tools, Dock.Top); panel.Children.Add(tools);
            var dangerTools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(dangerTools, Dock.Bottom); panel.Children.Add(dangerTools);
            var list = new ListBox { ItemTemplate = CollectionEditor.NameTemplate(), MinHeight = 180, Height = 280 };
            System.Windows.Automation.AutomationProperties.SetName(list, Title);
            panel.Children.Add(list);
            Action<object> refresh = selected =>
            {
                list.ItemsSource = null;
                list.ItemsSource = type == "friends" ? (System.Collections.IEnumerable)host.Library.Catalog.Friends : type == "folders" ? host.Library.Catalog.Folders : (System.Collections.IEnumerable)host.Library.Catalog.Tags;
                list.SelectedItem = selected; if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            };
            Action<object> edit = item =>
            {
                object edited;
                try
                {
                    if (type == "friends")
                    {
                        var draft = EditFriend(item as Friend); if (draft == null) return;
                        edited = item ?? draft;
                        host.Library.Atomic(() =>
                        {
                            if (item == null) host.Library.Catalog.Friends.Add(draft);
                            else { var friend = (Friend)item; friend.Name = draft.Name; friend.Address = draft.Address; friend.Email = draft.Email; friend.Group = draft.Group; friend.Favorite = draft.Favorite; }
                            host.Library.SaveCatalog();
                        });
                    }
                    else
                    {
                        edited = item == null ? (type == "folders" ? (object)new Folder() : new Tag()) : item is Folder folder ? (object)Json.Read<Folder>(Json.Bytes(folder)) : Json.Read<Tag>(Json.Bytes((Tag)item));
                        if (!CollectionEditor.Edit(this, host, edited, type)) return;
                        var draft = edited;
                        host.Library.Atomic(() =>
                        {
                            if (type == "folders")
                            {
                                var f = (Folder)draft;
                                if (item == null) host.Library.Catalog.Folders.Add(f);
                                else { var original = (Folder)item; original.Name = f.Name; original.ParentId = f.ParentId; }
                            }
                            else
                            {
                                var t = (Tag)draft;
                                if (item == null) host.Library.Catalog.Tags.Add(t);
                                else { var original = (Tag)item; original.Name = t.Name; original.Color = t.Color; }
                            }
                            host.Library.SaveCatalog();
                        });
                        if (item != null) edited = item;
                    }
                    refresh(edited); list.Focus();
                }
                catch (Exception ex) { refresh(null); Ui.Error(ex, this); }
            };
            var create = Ui.PrimaryButton("新建…", () => edit(null)); tools.Children.Add(create);
            var editButton = Ui.Button("编辑…", () => { if (list.SelectedItem != null) edit(list.SelectedItem); }); tools.Children.Add(editButton);
            var delete = Ui.DangerButton("删除", () =>
            {
                var selected = list.SelectedItem; if (selected == null || !Ui.Confirm("删除选中项？便签内容会保留。", this)) return;
                int index = list.SelectedIndex;
                try
                {
                    host.Library.Atomic(() =>
                    {
                        if (type == "friends") host.Library.Catalog.Friends.Remove((Friend)selected);
                        else if (type == "folders")
                        {
                            var f = (Folder)selected;
                            foreach (var n in host.Library.Notes.Values.Where(n => n.FolderId == f.Id).ToArray()) host.Library.Move(n, NoteState.Stored);
                            foreach (var child in host.Library.Catalog.Folders.Where(x => x.ParentId == f.Id)) child.ParentId = f.ParentId;
                            host.Library.Catalog.Folders.Remove(f);
                        }
                        else
                        {
                            var t = (Tag)selected;
                            foreach (var n in host.Library.Notes.Values.Where(n => n.Tags.Contains(t.Id))) { n.Tags.Remove(t.Id); host.Library.Save(n); }
                            host.Library.Catalog.Tags.Remove(t);
                        }
                        host.Library.SaveCatalog();
                    });
                    refresh(null); if (list.Items.Count > 0) list.SelectedIndex = Math.Min(index, list.Items.Count - 1); list.Focus();
                }
                catch (Exception ex) { refresh(null); Ui.Error(ex, this); }
            }); dangerTools.Children.Add(delete);
            Button encryption = null, up = null;
            if (type == "folders")
            {
                encryption = Ui.Button("切换加密", () =>
                {
                    var f = list.SelectedItem as Folder; if (f == null) return;
                    try { host.EnsureUnlocked(new Folder { Encrypted = true }); host.Library.SetFolderEncrypted(f, !f.Encrypted); refresh(f); list.Focus(); }
                    catch (Exception ex) { refresh(null); Ui.Error(ex, this); }
                }); tools.Children.Add(encryption);
            }
            if (type == "friends")
            {
                tools.Children.Add(Ui.Button("新建分隔线", () => { var f = new Friend { Name = "────────", Separator = true }; host.Library.Atomic(() => { host.Library.Catalog.Friends.Add(f); host.Library.SaveCatalog(); }); refresh(f); list.Focus(); }));
                tools.Children.Add(Ui.Button("同步联系人", () => { host.SyncFriends(); refresh(list.SelectedItem); }));
                up = Ui.Button("上移", () =>
                {
                    var f = list.SelectedItem as Friend; if (f == null) return; int i = host.Library.Catalog.Friends.IndexOf(f); if (i <= 0) return;
                    host.Library.Atomic(() => { host.Library.Catalog.Friends.RemoveAt(i); host.Library.Catalog.Friends.Insert(i - 1, f); host.Library.SaveCatalog(); }); refresh(f); list.Focus();
                }); tools.Children.Add(up);
            }
            Action update = () =>
            {
                editButton.IsEnabled = delete.IsEnabled = list.SelectedItem != null;
                if (encryption != null) encryption.IsEnabled = list.SelectedItem != null;
                if (up != null) up.IsEnabled = list.SelectedIndex > 0;
            };
            list.SelectionChanged += (s, e) => update();
            list.MouseDoubleClick += (s, e) => { if (list.SelectedItem != null) edit(list.SelectedItem); };
            list.KeyDown += (s, e) => { if ((e.Key == Key.Enter || e.Key == Key.F2) && list.SelectedItem != null) { e.Handled = true; edit(list.SelectedItem); } };
            var close = Ui.Button("关闭", Close); close.IsCancel = true;
            Ui.DialogContent(this, panel, close); refresh(null); update();
            Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(() => list.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        private Friend EditFriend(Friend original)
        {
            var draft = original == null ? new Friend() : Json.Read<Friend>(Json.Bytes(original));
            var dialog = new Window { Owner = this, Title = Ui.Text(original == null ? "新建联系人" : "编辑联系人"), Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            UiTheme.Apply(dialog); Ui.FitDialog(dialog, 400, 0);
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = dialog.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 2, 6) });
            panel.Children.Add(new TextBlock { Text = Ui.Text(draft.Separator ? "此项目是联系人菜单分隔线。" : "填写主机地址或邮件地址；同时填写时优先使用主机地址。"), Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 6) });
            var name = new TextBox { Text = draft.Name }; var address = new TextBox { Text = draft.Address }; var email = new TextBox { Text = draft.Email }; var group = new TextBox { Text = draft.Group }; var favorite = new TextBox { Text = draft.Favorite.ToString(CultureInfo.CurrentCulture) };
            Ui.Field(panel, "名称", name);
            if (!draft.Separator)
            {
                Ui.Field(panel, "主机地址（可含 :端口；留空使用邮件）", address);
                Ui.Field(panel, "邮件地址", email); Ui.Field(panel, "组路径（例如 团队/开发）", group); Ui.Field(panel, "快捷发送序号 1–10（0=无）", favorite);
            }
            var save = Ui.PrimaryButton("保存", () =>
            {
                var n = (name.Text ?? "").Trim(); var a = (address.Text ?? "").Trim(); var mail = (email.Text ?? "").Trim(); int order = draft.Favorite;
                if (n.Length == 0) { CollectionEditor.ValidationError(dialog, name, "名称不能为空。"); return; }
                if (!draft.Separator)
                {
                    if (a.Length == 0 && mail.Length == 0) { CollectionEditor.ValidationError(dialog, address, "请填写主机地址或邮件地址。"); return; }
                    if (a.Length > 0 && !ValidAddress(a)) { CollectionEditor.ValidationError(dialog, address, "请输入有效主机地址；端口需为 1–65535 的整数。"); return; }
                    if (mail.Length > 0)
                    {
                        try { var parsed = new MailAddress(mail); if (!string.Equals(parsed.Address, mail, StringComparison.OrdinalIgnoreCase) || !mail.Contains("@")) throw new FormatException(); }
                        catch (FormatException) { CollectionEditor.ValidationError(dialog, email, "请输入有效邮件地址。"); return; }
                    }
                    if (!int.TryParse(favorite.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out order) || order < 0 || order > 10) { CollectionEditor.ValidationError(dialog, favorite, "快捷发送序号需为 0–10 的整数。"); return; }
                }
                draft.Name = n; draft.Address = a; draft.Email = mail; draft.Group = (group.Text ?? "").Trim(); draft.Favorite = order; dialog.DialogResult = true;
            }); save.IsDefault = true;
            var cancel = Ui.Button("取消", dialog.Close); cancel.IsCancel = true;
            Ui.DialogContent(dialog, panel, save, cancel);
            dialog.Loaded += (s, e) => dialog.Dispatcher.BeginInvoke(new Action(() => { name.Focus(); name.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
            return dialog.ShowDialog() == true ? draft : null;
        }

        private static bool ValidAddress(string address)
        {
            if (address.Any(char.IsWhiteSpace) || address.IndexOfAny(new[] { '/', '\\', '@', ';', '[', ']' }) >= 0) return false;
            IPAddress ip; if (IPAddress.TryParse(address, out ip)) return true;
            string host = address; int colon = address.LastIndexOf(':');
            if (colon >= 0)
            {
                if (colon == 0 || colon != address.IndexOf(':')) return false;
                int port; if (!int.TryParse(address.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535) return false;
                host = address.Substring(0, colon);
            }
            return Uri.CheckHostName(host) != UriHostNameType.Unknown;
        }
    }
    public sealed class StackDockWindow : Window
    {
        private const double BarHeight = 30, TabHeight = 30, PinWidth = 6, GripWidth = 14, BarCornerRadius = 6;
        private const string StackDragFormat = "DeskPins.StackDock";
        private readonly AppHost host;
        private readonly StackPanel tabs;
        private readonly ScrollViewer tabScroll;
        private readonly Border pinIndicator;
        private readonly Border root;
        private readonly MenuItem topmostItem, minimalItem;
        private bool pinHover, positioned, moving;
        public StackDockWindow(AppHost host)
        {
            this.host = host; var catalog = host.Library.Catalog;
            Title = Ui.Text("DeskPins 堆叠"); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; AllowsTransparency = true; Background = System.Windows.Media.Brushes.Transparent;
            MinWidth = 40; MinHeight = 24;
            // 左侧 6px 色块与便签 Pin 同语义：只表示面板置顶，悬停预览、单击切换。
            pinIndicator = new Border { Width = PinWidth, Cursor = Cursors.Hand, ToolTip = Ui.Text("切换置顶") };
            pinIndicator.MouseEnter += (s, e) => { pinHover = true; UpdatePinIndicator(); };
            pinIndicator.MouseLeave += (s, e) => { pinHover = false; UpdatePinIndicator(); };
            pinIndicator.MouseLeftButtonDown += (s, e) => { e.Handled = true; if (e.ClickCount > 1) return; ToggleTopmost(); };
            // 页签横向排列；内容超出窗口时用滚轮横向滚动，不显示滚动条。
            tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = System.Windows.Media.Brushes.Transparent, AllowDrop = true };
            tabs.DragOver += (s, e) => { if (e.Data.GetDataPresent(StackDragFormat)) { e.Effects = DragDropEffects.Move; e.Handled = true; } };
            tabs.Drop += (s, e) => { var stack = DraggedStack(e); if (stack == null) return; MoveStack(stack, null); e.Handled = true; };
            tabScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, CanContentScroll = false, Focusable = false, Content = tabs };
            tabScroll.PreviewMouseWheel += (s, e) => { if (tabScroll.ScrollableWidth <= 0) return; tabScroll.ScrollToHorizontalOffset(tabScroll.HorizontalOffset - e.Delta); e.Handled = true; };
            var gripDots = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 3; i++) gripDots.Children.Add(new Border { Width = 2, Height = 2, CornerRadius = new CornerRadius(1), Background = Ui.Brush(UiTheme.DarkMuted), Margin = new Thickness(0, 1, 0, 1) });
            var grip = new Border { Width = GripWidth, Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.SizeAll, ToolTip = Ui.Text("拖动移动堆叠面板"), Child = gripDots };
            grip.MouseLeftButtonDown += (s, e) => { e.Handled = true; MoveBar(); };
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PinWidth) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(GripWidth) });
            layout.Children.Add(pinIndicator);
            Grid.SetColumn(tabScroll, 1); layout.Children.Add(tabScroll);
            Grid.SetColumn(grip, 2); layout.Children.Add(grip);
            // 圆角只裁内容，保留 root 阴影；左右描边保留，上下不再画线，页签直接贴边。
            layout.SizeChanged += (s, e) => layout.Clip = new RectangleGeometry(new Rect(0, 0, layout.ActualWidth, layout.ActualHeight), BarCornerRadius, BarCornerRadius);
            root = new Border { Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : Ui.Brush(UiTheme.DarkBarBackground), BorderBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ui.Brush(UiTheme.DarkBarBorder), BorderThickness = new Thickness(1, 0, 1, 0), CornerRadius = new CornerRadius(BarCornerRadius), ClipToBounds = true, Child = layout };
            Content = root;
            // 右键菜单作用于整条面板；页签自己的右键菜单在 BuildTab 中单独提供。
            var menu = new ContextMenu();
            menu.Items.Add(Ui.Item("全部展开", () => { foreach (var stack in host.Library.Catalog.Stacks) stack.Expanded = true; host.Library.SaveCatalog(); Refresh(); }));
            menu.Items.Add(Ui.Item("全部收拢", () => { foreach (var stack in host.Library.Catalog.Stacks) stack.Expanded = false; host.Library.SaveCatalog(); Refresh(); }));
            minimalItem = Ui.Item("极简模式（隐藏名称）", () => { var c = host.Library.Catalog; c.StackDockMinimal = !c.StackDockMinimal; host.Library.SaveCatalog(); Refresh(); }, check: true);
            menu.Items.Add(minimalItem);
            menu.Items.Add(new Separator());
            topmostItem = Ui.Item("置顶堆叠面板", ToggleTopmost, check: true);
            menu.Items.Add(topmostItem); ContextMenu = menu;
            ApplyDarkMenu(menu);
            SourceInitialized += (s, e) => Native.ToolWindow(this);
            Refresh();
        }
        public void Refresh()
        {
            var catalog = host.Library.Catalog;
            tabs.Children.Clear();
            double tabsWidth = 0;
            foreach (var stack in catalog.Stacks)
            {
                var tab = BuildTab(stack);
                tabs.Children.Add(tab);
                tab.Measure(new Size(double.PositiveInfinity, BarHeight));
                tabsWidth += tab.DesiredSize.Width;
            }
            Topmost = catalog.StackDockTopmost;
            topmostItem.IsChecked = catalog.StackDockTopmost;
            minimalItem.IsChecked = catalog.StackDockMinimal;
            root.Effect = Ui.NoteShadow(catalog.Settings.ShowShadow);
            UpdatePinIndicator();
            FitBar(tabsWidth);
        }
        public void BringForward() { if (!IsVisible) Show(); Topmost = host.Library.Catalog.StackDockTopmost; Native.RaiseNoActivate(this); }
        private void UpdatePinIndicator()
        {
            pinIndicator.Background = host.Library.Catalog.StackDockTopmost ? Ui.Brush(UiTheme.PinColor)
                : pinHover ? Ui.Brush(UiTheme.PinHoverColor) : System.Windows.Media.Brushes.Transparent;
        }
        // 横条按内容自动定宽；首次按保存位置，之后沿用当前左上角并夹回工作区；超出屏幕时横向滚动。
        private void FitBar(double tabsWidth)
        {
            if (moving) return;
            double desired = Math.Max(40, PinWidth + tabsWidth + GripWidth + 2);
            Height = BarHeight;
            var catalog = host.Library.Catalog;
            // 首次用保存的位置；之后沿用当前 Left/Top，避免笔记自动保存触发 Refresh 时把面板拉回旧位置。
            double left = positioned ? Left : catalog.StackDockLeft, top = positioned ? Top : catalog.StackDockTop;
            // Native.Clamp 的宽度下限是 100；用 100 计算屏幕位置后仍按实际内容收窄，极简模式才能保持短条。
            var position = Native.Clamp(new Rect(left, top, Math.Max(100, desired), Height));
            Left = position.Left; Top = position.Top;
            Width = Math.Min(desired, Math.Max(40, position.Width)); Height = position.Height;
            positioned = true;
        }
        private void MoveBar()
        {
            moving = true;
            try { DragMove(); } catch (InvalidOperationException) { }
            finally { moving = false; }
            var c = host.Library.Catalog; c.StackDockLeft = Left; c.StackDockTop = Top; host.Library.SaveCatalog();
        }
        private void ToggleTopmost()
        {
            var c = host.Library.Catalog; c.StackDockTopmost = !c.StackDockTopmost;
            Topmost = c.StackDockTopmost; topmostItem.IsChecked = c.StackDockTopmost;
            UpdatePinIndicator(); host.Library.SaveCatalog();
        }
        private void Toggle(NoteStack stack) { stack.Expanded = !stack.Expanded; host.Library.SaveCatalog(); Refresh(); }
        // 拖动页签落到另一个页签上时按左右半区插入；落到底板空白处则移到末尾。
        private NoteStack DraggedStack(DragEventArgs e)
        {
            var id = e.Data.GetData(StackDragFormat) as string;
            return id == null ? null : host.Library.Catalog.Stacks.FirstOrDefault(s => s.Id == id);
        }
        private void MoveStack(NoteStack source, NoteStack target, bool after = false)
        {
            var list = host.Library.Catalog.Stacks;
            if (source == null || target == source || !list.Contains(source)) return;
            list.Remove(source);
            int index = target == null || !list.Contains(target) ? list.Count : list.IndexOf(target);
            if (after && target != null && list.Contains(target)) index++;
            list.Insert(Math.Max(0, Math.Min(index, list.Count)), source);
            host.Library.SaveCatalog(); Refresh();
        }
        // 展开页签用组色掺暗底 + 半粗名称表达状态；颜色非法时退回面板底色，避免面板崩溃。
        private static string TintHex(string color, double amount)
        {
            try
            {
                var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color);
                var back = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(UiTheme.DarkBarBackground);
                Func<byte, byte, byte> mix = (v, b) => (byte)Math.Round(v * amount + b * (1 - amount));
                return "#" + mix(c.R, back.R).ToString("X2") + mix(c.G, back.G).ToString("X2") + mix(c.B, back.B).ToString("X2");
            }
            catch (Exception) { return UiTheme.DarkBarBackground; }
        }
        private static readonly Style DarkMenuItemStyle = CreateDarkMenuItemStyle();
        private static readonly Style DarkSeparatorStyle = CreateDarkSeparatorStyle();
        private static readonly Style DarkContextMenuStyle = CreateDarkContextMenuStyle();
        private static Style CreateDarkMenuItemStyle()
        {
            var style = new Style(typeof(MenuItem));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Ui.Brush(UiTheme.DarkMenuBackground)));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Ui.Brush(UiTheme.DarkText)));
            var highlighted = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            highlighted.Setters.Add(new Setter(Control.BackgroundProperty, Ui.Brush(UiTheme.DarkMenuHighlight)));
            style.Triggers.Add(highlighted);
            return style;
        }
        private static Style CreateDarkSeparatorStyle()
        {
            var style = new Style(typeof(Separator));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Ui.Brush(UiTheme.DarkMenuBorder)));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 1d));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6, 3, 6, 3)));
            return style;
        }
        private static Style CreateDarkContextMenuStyle()
        {
            var style = new Style(typeof(ContextMenu));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Ui.Brush(UiTheme.DarkMenuBackground)));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Ui.Brush(UiTheme.DarkText)));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Ui.Brush(UiTheme.DarkMenuBorder)));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            style.Setters.Add(new Setter(ItemsControl.ItemsPanelProperty, new ItemsPanelTemplate(panel)));
            var template = new ControlTemplate(typeof(ContextMenu));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            border.SetValue(Border.PaddingProperty, new Thickness(4));
            border.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            template.VisualTree = border;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }
        // 系统菜单模板无法整体换肤，这里至少把菜单底、文字和高亮改成暗色；高对比度保持系统默认。
        private static void ApplyDarkMenu(ContextMenu menu)
        {
            if (SystemParameters.HighContrast) return;
            menu.Background = Ui.Brush(UiTheme.DarkMenuBackground);
            menu.Foreground = Ui.Brush(UiTheme.DarkText);
            menu.BorderBrush = Ui.Brush(UiTheme.DarkMenuBorder);
            menu.BorderThickness = new Thickness(1);
            menu.ItemContainerStyle = DarkMenuItemStyle;
            menu.Style = DarkContextMenuStyle;
            // 直接加入的 MenuItem 是自带容器，ItemContainerStyle 不一定生效，逐项套用同一暗色样式。
            foreach (var item in menu.Items.OfType<MenuItem>()) item.Style = DarkMenuItemStyle;
            foreach (var separator in menu.Items.OfType<Separator>()) separator.Style = DarkSeparatorStyle;
        }
        private static Brush TabForeground()
        {
            return SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ui.Brush(UiTheme.DarkText);
        }
        private static Brush TabMutedForeground()
        {
            return SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ui.Brush(UiTheme.DarkMuted);
        }
        private Border BuildTab(NoteStack stack)
        {
            var minimal = host.Library.Catalog.StackDockMinimal;
            var count = host.Library.Notes.Values.Count(n => n.StackId == stack.Id);
            var selected = SystemParameters.HighContrast && stack.Expanded ? SystemColors.HighlightTextBrush : null;
            var swatch = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = Ui.Brush(stack.Color), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            var title = new TextBlock { Text = stack.Name, FontSize = 12, Foreground = selected ?? TabForeground(), FontWeight = stack.Expanded ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0), MaxWidth = 120, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = minimal ? Visibility.Collapsed : Visibility.Visible };
            var badge = new TextBlock { Text = count.ToString(), FontSize = 10, Foreground = selected ?? TabMutedForeground(), FontWeight = stack.Expanded ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 6, 0) };
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(swatch); content.Children.Add(title); content.Children.Add(badge);
            var rest = stack.Expanded ? (SystemParameters.HighContrast ? SystemColors.HighlightBrush : Ui.Brush(TintHex(stack.Color, .24))) : System.Windows.Media.Brushes.Transparent;
            var hover = stack.Expanded ? (SystemParameters.HighContrast ? SystemColors.HighlightBrush : Ui.Brush(TintHex(stack.Color, .36))) : (SystemParameters.HighContrast ? SystemColors.WindowBrush : Ui.Brush(UiTheme.DarkBarHover));
            var tab = new Border { Height = TabHeight, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(3), Background = rest, Cursor = Cursors.Hand, Child = content, AllowDrop = true, ToolTip = stack.Name + " · " + count + " " + Ui.Text("张便签") };
            tab.MouseEnter += (s, e) => tab.Background = hover;
            tab.MouseLeave += (s, e) => tab.Background = rest;
            Point start = new Point(); bool pressed = false, dragged = false;
            tab.MouseLeftButtonDown += (s, e) => { if (e.ChangedButton != MouseButton.Left) return; pressed = true; dragged = false; start = e.GetPosition(this); tab.CaptureMouse(); };
            tab.MouseMove += (s, e) =>
            {
                if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
                var position = e.GetPosition(this);
                if (Math.Abs(position.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(position.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = false; dragged = true; tab.ReleaseMouseCapture();
                DragDrop.DoDragDrop(tab, new DataObject(StackDragFormat, stack.Id), DragDropEffects.Move);
            };
            tab.MouseLeftButtonUp += (s, e) => { if (!pressed) return; pressed = false; tab.ReleaseMouseCapture(); if (!dragged) Toggle(stack); };
            tab.LostMouseCapture += (s, e) => { if (pressed && !dragged) pressed = false; };
            tab.DragOver += (s, e) => { if (e.Data.GetDataPresent(StackDragFormat)) { if (!SystemParameters.HighContrast) tab.Background = Ui.Brush(UiTheme.DarkMenuHighlight); e.Effects = DragDropEffects.Move; e.Handled = true; } };
            tab.DragLeave += (s, e) => tab.Background = rest;
            tab.Drop += (s, e) =>
            {
                var source = DraggedStack(e); if (source == null || source == stack) return;
                MoveStack(source, stack, e.GetPosition(tab).X > tab.ActualWidth / 2);
                e.Handled = true;
            };
            var menu = new ContextMenu();
            menu.Items.Add(Ui.Item("展开 / 收拢", () => Toggle(stack)));
            menu.Items.Add(Ui.Item("重命名…", () => { var name = Ui.Ask("堆叠名称", "名称", stack.Name); if (name != null) { stack.Name = name; host.Library.SaveCatalog(); Refresh(); } }));
            menu.Items.Add(Ui.Item("颜色…", () => { var color = Ui.Color(stack.Color); if (color != null) { stack.Color = color; host.Library.SaveCatalog(); Refresh(); } }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("关闭堆叠（保留便签）", () => { foreach (var n in host.Library.Notes.Values.Where(n => n.StackId == stack.Id)) { n.StackId = ""; host.Library.Save(n); } host.Library.Catalog.Stacks.Remove(stack); host.Library.SaveCatalog(); Refresh(); }));
            menu.Items.Add(Ui.Item("关闭堆叠内便签", () => { foreach (var n in host.Library.Notes.Values.Where(n => n.StackId == stack.Id).ToArray()) host.Library.Move(n, NoteState.Closed); }));
            ApplyDarkMenu(menu);
            tab.ContextMenu = menu;
            return tab;
        }
    }
}
