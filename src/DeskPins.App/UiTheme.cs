using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace DeskPins.App
{
    public static class UiTheme
    {
        public const string TitleActiveColor = "#4A4A4A", TitleInactiveColor = "#6B6B6B", PinColor = "#9CC3E5", PinHoverColor = "#C9DDF0", SoloColor = "#2F8F83";
        public static Brush Accent => SystemParameters.HighContrast ? SystemColors.HighlightBrush : Ui.Brush("#1268B3");
        public static Brush Surface => SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White;
        public static Brush Background => SystemParameters.HighContrast ? SystemColors.WindowBrush : Ui.Brush("#F5F7FA");
        public static Brush Text => SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ui.Brush("#243244");
        public static Brush Muted => SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ui.Brush("#596779");
        public static Brush Border => SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ui.Brush("#CBD3DD");
        public static Brush Danger => SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ui.Brush("#B42318");
        public static Brush Selected => SystemParameters.HighContrast ? SystemColors.HighlightBrush : Ui.Brush("#E6F1FB");
        public static Brush Hover => SystemParameters.HighContrast ? SystemColors.WindowBrush : Ui.Brush("#EEF3F9");
        public static Brush SelectedText => SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : Ui.Brush("#174E78");
        public static Brush TrackOff => SystemParameters.HighContrast ? SystemColors.GrayTextBrush : Ui.Brush("#B9C3CF");
        public static Brush TrackHover => SystemParameters.HighContrast ? SystemColors.HighlightBrush : Ui.Brush("#9FAFBF");
        public static Brush DangerBackground => SystemParameters.HighContrast ? SystemColors.WindowBrush : Ui.Brush("#FFF5F4");

        // 暗色浮条（堆叠面板）专用配色；高对比度由使用处退回系统色。
        public const string DarkBarBackground = "#3A434F", DarkBarBorder = "#4C5764", DarkBarHover = "#47515F";
        public const string DarkMenuBackground = "#3E4855", DarkMenuHighlight = "#4F5A69", DarkMenuBorder = "#586473";
        public const string DarkText = "#F1F4F8", DarkMuted = "#B5BFCC";

        public static void Apply(Window window)
        {
            window.Background = Surface; window.Foreground = Text;
            window.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"); window.FontSize = 13;
            window.UseLayoutRounding = true; window.SnapsToDevicePixels = true;
            var input = new Style(typeof(TextBox));
            input.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
            input.Setters.Add(new Setter(Control.BorderBrushProperty, Border));
            input.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            input.Setters.Add(new Setter(Control.BackgroundProperty, Surface));
            input.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            input.Setters.Add(new Setter(Control.MinHeightProperty, 32d));
            input.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            var inputFocus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            inputFocus.Setters.Add(new Setter(Control.BorderBrushProperty, Accent));
            input.Triggers.Add(inputFocus);
            window.Resources[typeof(TextBox)] = input;
            var password = new Style(typeof(PasswordBox));
            password.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
            password.Setters.Add(new Setter(Control.BorderBrushProperty, Border));
            password.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            password.Setters.Add(new Setter(Control.BackgroundProperty, Surface));
            password.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            password.Setters.Add(new Setter(Control.MinHeightProperty, 32d));
            password.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            var passwordFocus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            passwordFocus.Setters.Add(new Setter(Control.BorderBrushProperty, Accent));
            password.Triggers.Add(passwordFocus);
            window.Resources[typeof(PasswordBox)] = password;
            var combo = new Style(typeof(ComboBox));
            combo.Setters.Add(new Setter(Control.MinHeightProperty, 30d));
            combo.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 3, 6, 3)));
            combo.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            window.Resources[typeof(ComboBox)] = combo;
            window.Resources[typeof(ScrollBar)] = ThinScrollBarStyle();
            window.Loaded -= ThinScrollBarsLoaded;
            window.Loaded += ThinScrollBarsLoaded;
        }

        internal const double ThinScrollBarSize = 6d;

        private static void ThinScrollBarsLoaded(object sender, RoutedEventArgs e) { ApplyThinScrollBars((Window)sender); }

        public static void QueueThinScrollBars(DependencyObject root)
        {
            root.Dispatcher.BeginInvoke(new System.Action(() => ApplyThinScrollBars(root)), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        public static void ApplyThinScrollBars(DependencyObject root)
        {
            foreach (var bar in Visuals(root).OfType<ScrollBar>())
            {
                if (bar.Orientation == Orientation.Vertical) { bar.MinWidth = ThinScrollBarSize; bar.Width = ThinScrollBarSize; }
                else { bar.MinHeight = ThinScrollBarSize; bar.Height = ThinScrollBarSize; }
            }
        }

        private static System.Collections.Generic.IEnumerable<DependencyObject> Visuals(DependencyObject root)
        {
            yield return root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Visuals(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        public static Style ThinScrollBarStyle()
        {
            var style = new Style(typeof(ScrollBar));
            var vertical = new Trigger { Property = ScrollBar.OrientationProperty, Value = Orientation.Vertical };
            vertical.Setters.Add(new Setter(FrameworkElement.WidthProperty, ThinScrollBarSize));
            vertical.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, ThinScrollBarSize));
            var horizontal = new Trigger { Property = ScrollBar.OrientationProperty, Value = Orientation.Horizontal };
            horizontal.Setters.Add(new Setter(FrameworkElement.HeightProperty, ThinScrollBarSize));
            horizontal.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, ThinScrollBarSize));
            style.Triggers.Add(vertical); style.Triggers.Add(horizontal);
            return style;
        }

        public static Style ComboBoxStyle(bool centered = true)
        {
            var style = new Style(typeof(ComboBox));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Surface));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Border));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(centered ? 8 : 10, 0, 28, 0)));
            style.Setters.Add(new Setter(Control.MinHeightProperty, 30d));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, centered ? HorizontalAlignment.Center : HorizontalAlignment.Left));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));

            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            itemStyle.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            itemStyle.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            var itemTemplate = new ControlTemplate(typeof(ComboBoxItem));
            var itemRoot = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
            itemRoot.SetValue(System.Windows.Controls.Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            itemRoot.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(4));
            itemRoot.SetValue(System.Windows.Controls.Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            itemRoot.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 1, 4, 1));
            var itemContent = new FrameworkElementFactory(typeof(ContentPresenter));
            itemContent.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            itemContent.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            itemRoot.AppendChild(itemContent);
            itemTemplate.VisualTree = itemRoot;
            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTemplate));
            var itemSelected = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
            itemSelected.Setters.Add(new Setter(Control.BackgroundProperty, Selected));
            itemSelected.Setters.Add(new Setter(Control.ForegroundProperty, SelectedText));
            itemStyle.Triggers.Add(itemSelected);
            var itemHighlighted = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
            itemHighlighted.Setters.Add(new Setter(Control.BackgroundProperty, Selected)); itemStyle.Triggers.Add(itemHighlighted);
            style.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty, itemStyle));

            var template = new ControlTemplate(typeof(ComboBox));
            var root = new FrameworkElementFactory(typeof(Grid));
            var chrome = new FrameworkElementFactory(typeof(System.Windows.Controls.Border)); chrome.Name = "Chrome";
            chrome.SetValue(System.Windows.Controls.Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            chrome.SetValue(System.Windows.Controls.Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            chrome.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            chrome.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(4));
            root.AppendChild(chrome);

            var selection = new FrameworkElementFactory(typeof(ContentPresenter));
            selection.SetValue(ContentPresenter.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            selection.SetValue(ContentPresenter.HorizontalAlignmentProperty, centered ? HorizontalAlignment.Center : HorizontalAlignment.Left);
            selection.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            selection.SetValue(ContentPresenter.IsHitTestVisibleProperty, false);
            selection.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
            selection.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
            selection.SetValue(ContentPresenter.ContentStringFormatProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemStringFormatProperty));
            chrome.AppendChild(selection);

            var toggleTemplate = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton));
            var toggleRoot = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
            toggleRoot.SetValue(System.Windows.Controls.Border.BackgroundProperty, Brushes.Transparent);
            var arrow = new FrameworkElementFactory(typeof(TextBlock));
            arrow.SetValue(TextBlock.TextProperty, "");
            arrow.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
            arrow.SetValue(TextBlock.FontSizeProperty, 10d);
            arrow.SetValue(TextBlock.ForegroundProperty, Muted);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
            arrow.SetValue(UIElement.IsHitTestVisibleProperty, false);
            toggleRoot.AppendChild(arrow); toggleTemplate.VisualTree = toggleRoot;
            var toggle = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.ToggleButton)); toggle.Name = "DropDownToggle";
            toggle.SetValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding("IsDropDownOpen") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent), Mode = BindingMode.TwoWay });
            toggle.SetValue(Control.BackgroundProperty, Brushes.Transparent);
            toggle.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            toggle.SetValue(UIElement.FocusableProperty, false);
            toggle.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            toggle.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch);
            toggle.SetValue(Control.TemplateProperty, toggleTemplate);
            root.AppendChild(toggle);

            var popup = new FrameworkElementFactory(typeof(Popup)); popup.Name = "PART_Popup";
            popup.SetValue(Popup.IsOpenProperty, new TemplateBindingExtension(ComboBox.IsDropDownOpenProperty));
            popup.SetValue(Popup.PlacementProperty, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            popup.SetValue(Popup.PlacementTargetProperty, new Binding(".") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(FrameworkElement.WidthProperty, new Binding("ActualWidth") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
            var popupBorder = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
            popupBorder.SetValue(System.Windows.Controls.Border.BackgroundProperty, Surface);
            popupBorder.SetValue(System.Windows.Controls.Border.BorderBrushProperty, Border);
            popupBorder.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new Thickness(1));
            popupBorder.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(6));
            popupBorder.SetValue(System.Windows.Controls.Border.PaddingProperty, new Thickness(0, 4, 0, 4));
            popupBorder.SetValue(UIElement.EffectProperty, Ui.NoteShadow(true));
            var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
            scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            scroll.SetValue(FrameworkElement.MaxHeightProperty, 240d);
            scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            popupBorder.AppendChild(scroll); popup.AppendChild(popupBorder); root.AppendChild(popup);
            template.VisualTree = root;

            var focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focus.Setters.Add(new Setter(Control.BorderBrushProperty, Accent)); template.Triggers.Add(focus);
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BorderBrushProperty, Accent)); template.Triggers.Add(hover);
            var dropped = new Trigger { Property = ComboBox.IsDropDownOpenProperty, Value = true };
            dropped.Setters.Add(new Setter(Control.BorderBrushProperty, Accent)); template.Triggers.Add(dropped);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45)); template.Triggers.Add(disabled);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        public static Style ButtonStyle(bool primary = false, bool danger = false)
        {            var foreground = primary ? (SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : Brushes.White) : danger ? Danger : Text;
            var background = primary ? Accent : danger ? DangerBackground : Surface;
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.BackgroundProperty, background));
            style.Setters.Add(new Setter(Control.ForegroundProperty, foreground));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, primary ? Accent : danger ? Danger : Border));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border)); border.Name = "Chrome";
            border.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(4));
            border.SetValue(System.Windows.Controls.Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(System.Windows.Controls.Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true); border.AppendChild(content); template.VisualTree = border;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BorderBrushProperty, Accent)); template.Triggers.Add(hover);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(2))); focus.Setters.Add(new Setter(Control.BorderBrushProperty, Accent)); template.Triggers.Add(focus);
            var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, .8)); template.Triggers.Add(pressed);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45)); template.Triggers.Add(disabled);
            style.Setters.Add(new Setter(Control.TemplateProperty, template)); return style;
        }

        public static ControlTemplate SwitchTemplate()
        {
            var grid = new FrameworkElementFactory(typeof(System.Windows.Controls.Grid));
            grid.SetValue(FrameworkElement.WidthProperty, 40d);
            grid.SetValue(FrameworkElement.HeightProperty, 22d);
            var track = new FrameworkElementFactory(typeof(System.Windows.Controls.Border), "track");
            track.SetValue(System.Windows.Controls.Border.BackgroundProperty, TrackOff);
            track.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(11));
            track.SetValue(System.Windows.Controls.Border.BorderBrushProperty, Brushes.Transparent);
            track.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new Thickness(0));
            var knob = new FrameworkElementFactory(typeof(System.Windows.Controls.Border), "knob");
            knob.SetValue(FrameworkElement.WidthProperty, 18d);
            knob.SetValue(FrameworkElement.HeightProperty, 18d);
            knob.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(9));
            knob.SetValue(System.Windows.Controls.Border.BackgroundProperty, SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White);
            knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            knob.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            knob.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 0, 0));
            grid.AppendChild(track); grid.AppendChild(knob);
            var template = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton)) { VisualTree = grid };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, TrackHover, "track"));
            template.Triggers.Add(hover);
            var checkedTrigger = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            checkedTrigger.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, Accent, "track"));
            checkedTrigger.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "knob"));
            checkedTrigger.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 2, 0), "knob"));
            template.Triggers.Add(checkedTrigger);
            var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(System.Windows.Controls.Border.BorderBrushProperty, Text, "track"));
            focused.Setters.Add(new Setter(System.Windows.Controls.Border.BorderThicknessProperty, new Thickness(2), "track"));
            template.Triggers.Add(focused);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45));
            template.Triggers.Add(disabled);
            return template;
        }

        public static Style CheckBoxStyle()
        {
            var style = new Style(typeof(System.Windows.Controls.CheckBox));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12d));
            style.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            var box = new FrameworkElementFactory(typeof(System.Windows.Controls.Border), "box");
            box.SetValue(FrameworkElement.WidthProperty, 16d);
            box.SetValue(FrameworkElement.HeightProperty, 16d);
            box.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(3));
            box.SetValue(System.Windows.Controls.Border.BackgroundProperty, Surface);
            box.SetValue(System.Windows.Controls.Border.BorderBrushProperty, Border);
            box.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var glyph = new FrameworkElementFactory(typeof(System.Windows.Controls.TextBlock), "check");
            glyph.SetValue(System.Windows.Controls.TextBlock.TextProperty, "\uE73E");
            glyph.SetValue(System.Windows.Controls.TextBlock.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
            glyph.SetValue(System.Windows.Controls.TextBlock.FontSizeProperty, 10d);
            glyph.SetValue(System.Windows.Controls.TextBlock.ForegroundProperty, SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : Brushes.White);
            glyph.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            glyph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            glyph.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(glyph);
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 0, 0));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var root = new FrameworkElementFactory(typeof(System.Windows.Controls.StackPanel));
            root.SetValue(System.Windows.Controls.StackPanel.OrientationProperty, Orientation.Horizontal);
            root.AppendChild(box);
            root.AppendChild(content);
            root.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var template = new ControlTemplate(typeof(System.Windows.Controls.CheckBox)) { VisualTree = root };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(System.Windows.Controls.Border.BorderBrushProperty, Accent, "box"));
            template.Triggers.Add(hover);
            var isChecked = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            isChecked.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, Accent, "box"));
            isChecked.Setters.Add(new Setter(System.Windows.Controls.Border.BorderBrushProperty, Accent, "box"));
            isChecked.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "check"));
            template.Triggers.Add(isChecked);
            var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(System.Windows.Controls.Border.BorderBrushProperty, Accent, "box"));
            focused.Setters.Add(new Setter(System.Windows.Controls.Border.BorderThicknessProperty, new Thickness(2), "box"));
            template.Triggers.Add(focused);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45));
            template.Triggers.Add(disabled);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        public static Style TabControlStyle()
        {
            var style = new Style(typeof(System.Windows.Controls.TabControl));
            var template = new ControlTemplate(typeof(System.Windows.Controls.TabControl));
            var grid = new FrameworkElementFactory(typeof(System.Windows.Controls.Grid));
            var row0 = new FrameworkElementFactory(typeof(System.Windows.Controls.RowDefinition)); row0.SetValue(System.Windows.Controls.RowDefinition.HeightProperty, GridLength.Auto);
            var row1 = new FrameworkElementFactory(typeof(System.Windows.Controls.RowDefinition)); row1.SetValue(System.Windows.Controls.RowDefinition.HeightProperty, new GridLength(1, GridUnitType.Star));
            grid.AppendChild(row0); grid.AppendChild(row1);
            var tabPanel = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.TabPanel), "TabPanel");
            tabPanel.SetValue(System.Windows.Controls.Panel.IsItemsHostProperty, true);
            tabPanel.SetValue(System.Windows.Controls.Panel.BackgroundProperty, Brushes.Transparent);
            tabPanel.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            grid.AppendChild(tabPanel);
            var content = new FrameworkElementFactory(typeof(ContentPresenter), "PART_SelectedContentHost");
            content.SetValue(ContentPresenter.ContentSourceProperty, "SelectedContent");
            content.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(System.Windows.Controls.TabControl.SelectedContentTemplateProperty));
            content.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 12, 0, 0));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            content.SetValue(System.Windows.Controls.Grid.RowProperty, 1);
            grid.AppendChild(content);
            template.VisualTree = grid;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            return style;
        }

        public static Style TabItemStyle()
        {
            var style = new Style(typeof(System.Windows.Controls.TabItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Muted));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 13d));
            style.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            var border = new FrameworkElementFactory(typeof(System.Windows.Controls.Border), "Chrome");
            border.SetValue(System.Windows.Controls.Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(System.Windows.Controls.Border.BorderBrushProperty, Brushes.Transparent);
            border.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(System.Windows.Controls.Border.PaddingProperty, new Thickness(14, 7, 14, 7));
            border.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 4, 0));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, false);
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            var template = new ControlTemplate(typeof(System.Windows.Controls.TabItem)) { VisualTree = border };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, Hover, "Chrome"));
            template.Triggers.Add(hover);
            var selected = new Trigger { Property = System.Windows.Controls.TabItem.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, Selected, "Chrome"));
            template.Triggers.Add(selected);
            var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(System.Windows.Controls.Border.BorderBrushProperty, Accent, "Chrome"));
            template.Triggers.Add(focused);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            var selectedText = new Trigger { Property = System.Windows.Controls.TabItem.IsSelectedProperty, Value = true };
            selectedText.Setters.Add(new Setter(Control.ForegroundProperty, SelectedText));
            selectedText.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            style.Triggers.Add(selectedText);
            return style;
        }
    }
}
