using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskPins.Core;

namespace DeskPins.App
{
    public sealed class LinkTarget
    {
        public string Address { get; private set; }
        public Uri Uri { get; private set; }
        public Hyperlink Hyperlink { get; private set; }
        internal LinkTarget(string address, Uri uri, Hyperlink hyperlink) { Address = address; Uri = uri; Hyperlink = hyperlink; }
    }

    public sealed class TextEditor : RichTextBox
    {
        private static readonly DependencyProperty[] formatProperties = { TextElement.FontFamilyProperty, TextElement.FontSizeProperty, TextElement.FontWeightProperty, TextElement.FontStyleProperty, TextElement.ForegroundProperty, Inline.TextDecorationsProperty };
        private static object[] copiedFormat;
        private bool normalizing;
        private bool loading;
        private Window hostWindow;
        private readonly ToolTip linkToolTip = new ToolTip { Placement = PlacementMode.Mouse, StaysOpen = true, Focusable = false, IsHitTestVisible = false };
        private string hoveredLinkText;
        private TextPointer contextPointer;
        public bool LinksClickable = true;
        public List<string> CustomLinkSchemes = new List<string>();
        public event EventHandler LinkEdited;
        public bool CheckboxTrailingSpace = true;
        public bool MarkdownAutoFormat = true;
        public string PlainText { get { return new TextRange(Document.ContentStart, Document.ContentEnd).Text.TrimEnd('\r', '\n').Replace("​", ""); } }
        public string SelectedPlainText { get { return Selection.IsEmpty ? PlainText : Selection.Text.Replace("​", ""); } }
        public void CopyFormat() { copiedFormat = formatProperties.Select(p => Selection.GetPropertyValue(p)).ToArray(); }
        public void PasteFormat() { if (IsReadOnly || copiedFormat == null) return; for (int i = 0; i < formatProperties.Length; i++) if (copiedFormat[i] != DependencyProperty.UnsetValue) Selection.ApplyPropertyValue(formatProperties[i], copiedFormat[i]); }
        public void Quote() { if (IsReadOnly) return; var range = new TextRange(Document.ContentStart, Document.ContentEnd); range.Text = string.Join("\n", range.Text.TrimEnd('\r', '\n').Replace("\r\n", "\n").Split('\n').Select(line => "> " + line)) + "\n\n"; CaretPosition = Document.ContentEnd; }
        public void DeleteLine() { if (IsReadOnly) return; var start = CaretPosition.GetLineStartPosition(0); if (start == null) return; var end = start.GetLineStartPosition(1) ?? Document.ContentEnd; new TextRange(start, end).Text = ""; }
        public TextEditor()
        {
            BorderThickness = new Thickness(0); Padding = new Thickness(7, 3, 7, 5); AcceptsTab = true; IsDocumentEnabled = true;
            IsInactiveSelectionHighlightEnabled = true;
            Document = new FlowDocument { PagePadding = new Thickness(0) };
            ApplyParagraphStyle(Document);
            // 链接只有在按住 Ctrl 时才打开；普通点击留给正文编辑，并通过悬停 Tip 显示目标地址。
            AddHandler(Hyperlink.RequestNavigateEvent, new System.Windows.Navigation.RequestNavigateEventHandler((s, e) =>
            {
                if (LinksClickable && (Keyboard.Modifiers & ModifierKeys.Control) != 0) OpenLink(e.Uri);
                e.Handled = true;
            }));
            PreviewMouseLeftButtonDown += OnEditorMouseLeftButtonDown;
            PreviewMouseMove += OnEditorMouseMove;
            MouseLeave += (s, e) => { HideLinkTip(); ClearValue(CursorProperty); };
            PreviewMouseRightButtonDown += (s, e) => { contextPointer = GetPositionFromPoint(e.GetPosition(this), true); };
            PreviewKeyDown += OnEditorPreviewKeyDown;
            PreviewKeyUp += (s, e) => { if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl) { if (IsMouseOver) UpdateEditorHover(Mouse.GetPosition(this)); else { HideLinkTip(); ClearValue(CursorProperty); } } };
            LostMouseCapture += (s, e) => HideLinkTip();
            TextChanged += (s, e) => { NormalizeParagraphMargins(); HideLinkTip(); };
            DataObject.AddPastingHandler(this, MarkdownPaste);
            PreviewKeyDown += MarkdownKeyDown;
            Loaded += (s, e) => AttachWindowKeys();
            Unloaded += (s, e) => { DetachWindowKeys(); HideLinkTip(); };
        }
        private void OnEditorMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            contextPointer = null;
            Point point = e.GetPosition(this);
            if (!IsReadOnly && ToggleCheckboxAt(point)) { e.Handled = true; return; }
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && LinksClickable)
            {
                var target = LinkAt(point);
                if (target != null)
                {
                    e.Handled = true;
                    if (target.Uri != null) OpenLink(target.Uri);
                    return;
                }
            }
            if (!ctrl)
            {
                var pointer = GetPositionFromPoint(point, true);
                if (pointer != null && FindHyperlink(pointer) != null)
                {
                    // 普通点击把光标放进链接文字用于编辑，而不是触发超链接导航。
                    CaretPosition = pointer.GetInsertionPosition(LogicalDirection.Forward) ?? pointer;
                }
            }
        }
        private void OnEditorMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { HideLinkTip(); return; }
            UpdateEditorHover(e.GetPosition(this));
        }
        private void UpdateEditorHover(Point point)
        {
            if (!IsReadOnly && CheckboxAt(point) != null) { Cursor = Cursors.Hand; HideLinkTip(); return; }
            if (LinksClickable && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                var target = LinkAt(point);
                if (target != null)
                {
                    Cursor = Cursors.Hand;
                    ShowLinkTip(target.Address);
                    return;
                }
            }
            ClearValue(CursorProperty);
            HideLinkTip();
        }
        private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl)
            {
                Dispatcher.BeginInvoke(new Action(() => { if (IsMouseOver) UpdateEditorHover(Mouse.GetPosition(this)); }), DispatcherPriority.Input);
            }
            else if (e.Key == Key.Apps) contextPointer = null;
        }
        private void ShowLinkTip(string address)
        {
            if (string.IsNullOrEmpty(address)) return;
            if (hoveredLinkText == address && linkToolTip.IsOpen) return;
            hoveredLinkText = address;
            linkToolTip.Content = address;
            linkToolTip.PlacementTarget = this;
            linkToolTip.IsOpen = true;
        }
        private void HideLinkTip()
        {
            if (linkToolTip.IsOpen) linkToolTip.IsOpen = false;
            hoveredLinkText = null;
        }
        public LinkTarget LinkAtCaret { get { return LinkAt(CaretPosition); } }
        public Hyperlink HyperlinkAtCaret { get { return FindHyperlink(Selection.IsEmpty ? CaretPosition : Selection.Start); } }
        public Hyperlink HyperlinkForContextMenu
        {
            get
            {
                var pointer = contextPointer ?? (Selection.IsEmpty ? CaretPosition : Selection.Start);
                var link = FindHyperlink(pointer);
                if (link == null && !Selection.IsEmpty) link = FindHyperlink(Selection.End);
                contextPointer = null;
                return link;
            }
        }
        public LinkTarget LinkAt(Point point)
        {
            var position = GetPositionFromPoint(point, true);
            return position == null ? null : LinkAt(position);
        }
        public LinkTarget LinkAt(TextPointer position)
        {
            if (position == null) return null;
            var hyperlink = FindHyperlink(position);
            if (hyperlink != null)
            {
                Uri uri = hyperlink.NavigateUri;
                string address = uri != null ? uri.OriginalString : (hyperlink.ToolTip as string);
                if (uri == null && !string.IsNullOrWhiteSpace(address)) Uri.TryCreate(address, UriKind.Absolute, out uri);
                if (uri == null || string.IsNullOrWhiteSpace(uri.Scheme)) return null;
                return new LinkTarget(string.IsNullOrEmpty(address) ? uri.OriginalString : address, uri, hyperlink);
            }
            var run = position.Parent as Run;
            if (run == null) return null;
            int offset = new TextRange(run.ContentStart, position).Text.Length;
            string found = LinkPolicy.FindAutoLink(run.Text ?? "", offset);
            if (found == null) return null;
            Uri plainUri;
            if (!Uri.TryCreate(found, UriKind.Absolute, out plainUri) || string.IsNullOrWhiteSpace(plainUri.Scheme)) return null;
            return new LinkTarget(found, plainUri, null);
        }
        private static Hyperlink FindHyperlink(TextPointer position)
        {
            DependencyObject current = position == null ? null : position.Parent;
            while (current != null)
            {
                var link = current as Hyperlink;
                if (link != null) return link;
                var content = current as FrameworkContentElement;
                current = content != null && content.Parent != null ? content.Parent : LogicalTreeHelper.GetParent(current);
            }
            return null;
        }
        private void MarkdownKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Tab && (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift))
            {
                if (MarkdownEditing.ChangeListIndent(this, Keyboard.Modifiers == ModifierKeys.Shift)) e.Handled = true;
                return;
            }
            if (!MarkdownAutoFormat || IsReadOnly || e.Key == Key.ImeProcessed) return;
            if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None) { if (MarkdownEditing.TryAutoFormat(this)) e.Handled = true; }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { if (MarkdownEditing.Enter(this)) e.Handled = true; }
        }
        private void AttachWindowKeys()
        {
            var window = Window.GetWindow(this);
            if (window == null || ReferenceEquals(window, hostWindow)) return;
            DetachWindowKeys();
            hostWindow = window; hostWindow.PreviewKeyDown += WindowPreviewKeyDown;
        }
        private void DetachWindowKeys()
        {
            if (hostWindow == null) return;
            hostWindow.PreviewKeyDown -= WindowPreviewKeyDown; hostWindow = null;
        }
        // Tab 在部分 WPF 输入路径会在 RichTextBox 类处理阶段被键盘导航吞掉；在窗口隧道阶段先处理列表缩进。
        private void WindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsKeyboardFocusWithin || e.Key != Key.Tab || (Keyboard.Modifiers != ModifierKeys.None && Keyboard.Modifiers != ModifierKeys.Shift)) return;
            try { if (MarkdownEditing.ChangeListIndent(this, Keyboard.Modifiers == ModifierKeys.Shift)) e.Handled = true; }
            catch (Exception) { }
        }
        private void MarkdownPaste(object sender, DataObjectPastingEventArgs e) { if (MarkdownAutoFormat && !IsReadOnly && MarkdownEditing.TryPaste(this, e)) e.CancelCommand(); }
        private static void ApplyParagraphStyle(FlowDocument document)
        {
            var style = new Style(typeof(Paragraph));
            style.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
            document.Resources[typeof(Paragraph)] = style;
        }
        private void NormalizeParagraphMargins()
        {
            if (normalizing || loading) return;
            normalizing = true;
            try
            {
                double baseSize = Document.FontSize > 0 ? Document.FontSize : 12;
                foreach (var block in Document.Blocks.ToArray()) NormalizeBlock(block, baseSize);
            }
            finally { normalizing = false; }
        }
        private static void NormalizeBlock(Block block, double baseSize)
        {
            var paragraph = block as Paragraph;
            if (paragraph != null)
            {
                MarkdownRenderer.NormalizeCheckboxes(paragraph.Inlines);
                string marker;
                if (MarkdownList.TryMarker(paragraph, out marker))
                {
                    if (paragraph.BorderThickness.Left > 0 || paragraph.FontStyle == FontStyles.Italic) { paragraph.TextIndent = 0; return; }
                    MarkdownList.Apply(paragraph, MarkdownList.LevelFromPrefix(paragraph), marker, baseSize);
                    return;
                }
                if (paragraph.Margin != new Thickness(0)) paragraph.Margin = new Thickness(0);
                return;
            }
            var list = block as List;
            if (list != null)
            {
                MarkdownRenderer.ApplyListLayout(list, baseSize);
                foreach (ListItem item in list.ListItems.ToArray()) foreach (var child in item.Blocks.ToArray()) NormalizeBlock(child, baseSize);
            }
        }
        public void Read(Note n)
        {
            loading = true;
            try
            {
                Document = new FlowDocument { PagePadding = new Thickness(0), FontFamily = new FontFamily(n.FontName), FontSize = IntegerSize(n.FontSize) };
                ApplyParagraphStyle(Document);
                var range = new TextRange(Document.ContentStart, Document.ContentEnd);
                if (n.Body != null && n.Body.Length > 0) { using (var s = new MemoryStream(n.Body)) { try { range.Load(s, DataFormats.Rtf); } catch (ArgumentException) { range.Text = n.PlainText ?? Encoding.UTF8.GetString(n.Body); } } }
                else range.Text = n.PlainText ?? "";
            }
            finally { loading = false; }
            NormalizeParagraphMargins();
            loading = true;
            try { MarkdownRenderer.ConvertLists(Document, Document.FontSize > 0 ? Document.FontSize : 12); }
            finally { loading = false; }
            NormalizeParagraphMargins();
            NormalizeIntegerSizes();
            Foreground = Ui.Brush(n.Foreground); IsReadOnly = n.Locked;
        }
        public void Write(Note n)
        {
            var range = new TextRange(Document.ContentStart, Document.ContentEnd);
            using (var s = new MemoryStream()) { range.Save(s, DataFormats.Rtf); n.Body = s.ToArray(); }
            n.PlainText = range.Text.TrimEnd('\r', '\n').Replace("​", "");
        }
        public void ConvertLegacyLists()
        {
            loading = true;
            try { MarkdownRenderer.ConvertLists(Document, Document.FontSize > 0 ? Document.FontSize : 12); }
            finally { loading = false; }
            NormalizeParagraphMargins();
        }
        public void InsertText(string text) { if (IsReadOnly) return; Selection.Text = text; CaretPosition = Selection.End; }
        public void InsertImage(BitmapSource image)
        {
            if (IsReadOnly || image == null) return;
            var element = new Image { Source = image, Width = Math.Min(400, image.Width), Stretch = Stretch.Uniform };
            new InlineUIContainer(element, CaretPosition); CaretPosition = CaretPosition.GetNextInsertionPosition(LogicalDirection.Forward) ?? Document.ContentEnd;
        }
        public static bool TryParseLinkAddress(string address, out Uri uri)
        {
            uri = null;
            if (string.IsNullOrWhiteSpace(address)) return false;
            if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out uri)) return false;
            return !string.IsNullOrWhiteSpace(uri.Scheme);
        }
        public void Link()
        {
            if (IsReadOnly) return;
            string label = Selection.IsEmpty ? "" : Selection.Text;
            string address = Ui.Ask("插入链接", "链接地址", "https://");
            if (address == null) return;
            Uri uri;
            if (!TryParseLinkAddress(address, out uri)) throw new ArgumentException(Ui.Text("链接地址无效。"));
            InsertLink(string.IsNullOrEmpty(label) ? uri.OriginalString : label, uri);
        }
        public Hyperlink InsertLink(string label, string address)
        {
            Uri uri;
            if (!TryParseLinkAddress(address, out uri)) throw new ArgumentException(Ui.Text("链接地址无效。"));
            return InsertLink(label, uri);
        }
        private Hyperlink InsertLink(string label, Uri uri)
        {
            if (IsReadOnly) return null;
            BeginChange();
            try
            {
                string text = string.IsNullOrEmpty(label) ? uri.OriginalString : label;
                TextPointer insertAt = Selection.IsEmpty ? CaretPosition : Selection.Start;
                if (!Selection.IsEmpty) Selection.Text = "";
                CaretPosition = insertAt.GetInsertionPosition(LogicalDirection.Forward) ?? insertAt;
                var link = new Hyperlink(new Run(text), CaretPosition) { NavigateUri = uri, ToolTip = uri.OriginalString };
                CaretPosition = link.ElementEnd;
                return link;
            }
            finally { EndChange(); }
        }
        private static string HyperlinkText(Hyperlink link) { return new TextRange(link.ContentStart, link.ContentEnd).Text; }
        public void UpdateLink(Hyperlink link, string label, string address)
        {
            if (link == null || IsReadOnly) return;
            Uri uri;
            if (!TryParseLinkAddress(address, out uri)) throw new ArgumentException(Ui.Text("链接地址无效。"));
            BeginChange();
            try
            {
                link.NavigateUri = uri;
                link.ToolTip = uri.OriginalString;
                string replacement = label ?? "";
                if (!string.Equals(HyperlinkText(link), replacement, StringComparison.Ordinal))
                {
                    link.Inlines.Clear();
                    link.Inlines.Add(new Run(replacement));
                }
            }
            finally { EndChange(); }
            HideLinkTip();
            var edited = LinkEdited;
            if (edited != null) edited(this, EventArgs.Empty);
            Focus();
        }
        public void EditLink(Hyperlink link)
        {
            if (link == null || IsReadOnly) return;
            string address = link.NavigateUri != null ? link.NavigateUri.OriginalString : (link.ToolTip as string) ?? "";
            var dialog = new LinkEditorWindow(HyperlinkText(link), address) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true) return;
            UpdateLink(link, dialog.LinkLabel, dialog.LinkAddress);
        }
        public void RemoveLink(Hyperlink link)
        {
            if (link == null || IsReadOnly) return;
            var siblings = link.SiblingInlines;
            if (siblings == null) return;
            string text = HyperlinkText(link);
            var run = new Run(text);
            BeginChange();
            try
            {
                siblings.InsertBefore(link, run);
                siblings.Remove(link);
                CaretPosition = run.ContentEnd;
            }
            finally { EndChange(); }
            HideLinkTip();
            var edited = LinkEdited;
            if (edited != null) edited(this, EventArgs.Empty);
            Focus();
        }
        public void Format(string action)
        {
            if (IsReadOnly) return;
            switch (action)
            {
                case "bold": EditingCommands.ToggleBold.Execute(null, this); break;
                case "italic": EditingCommands.ToggleItalic.Execute(null, this); break;
                case "underline": EditingCommands.ToggleUnderline.Execute(null, this); break;
                case "strike": var current = Selection.GetPropertyValue(Inline.TextDecorationsProperty); Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, current is TextDecorationCollection && ((TextDecorationCollection)current).Contains(TextDecorations.Strikethrough[0]) ? null : TextDecorations.Strikethrough); break;
                case "bullets": MarkdownEditing.ApplyBulletList(this, false); break;
                case "numbers": MarkdownEditing.ApplyBulletList(this, true); break;
                case "left": EditingCommands.AlignLeft.Execute(null, this); break;
                case "center": EditingCommands.AlignCenter.Execute(null, this); break;
                case "right": EditingCommands.AlignRight.Execute(null, this); break;
                case "ltr": ApplyDirection(FlowDirection.LeftToRight); break;
                case "rtl": ApplyDirection(FlowDirection.RightToLeft); break;
                case "date": InsertText(DateTime.Now.ToString("yyyy-MM-dd HH:mm")); break;
                case "checkbox": InsertText(CheckboxTrailingSpace ? "☐ " : "☐"); break;
                case "rule": InsertText("\n────────────────────\n"); break;
                case "link": Link(); break;
            }
            Focus();
        }
        public void FontDialog()
        {
            if (IsReadOnly) return;
            var dialog = new TextFormatWindow(this) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() == true) Focus();
        }
        private static double IntegerSize(double size) { return Math.Max(1, Math.Round(size, MidpointRounding.AwayFromZero)); }
        private static double ScaledSize(double size, int delta, double minimum, double maximum)
        {
            int scaled = (int)IntegerSize(size) + (delta > 0 ? 1 : -1);
            return Math.Max(minimum, Math.Min(maximum, scaled));
        }
        private static System.Collections.Generic.List<Tuple<TextPointer, TextPointer, double>> FontSegments(TextRange range)
        {
            var segments = new System.Collections.Generic.List<Tuple<TextPointer, TextPointer, double>>();
            var position = range.Start;
            while (position.CompareTo(range.End) < 0)
            {
                TextPointer next;
                if (position.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    next = position.GetPositionAtOffset(position.GetTextInRun(LogicalDirection.Forward).Length) ?? range.End;
                    if (next.CompareTo(range.End) > 0) next = range.End;
                    object current = position.Parent.GetValue(TextElement.FontSizeProperty);
                    double size = current is double ? (double)current : range.GetPropertyValue(TextElement.FontSizeProperty) is double ? (double)range.GetPropertyValue(TextElement.FontSizeProperty) : 10;
                    if (next.CompareTo(position) > 0) segments.Add(Tuple.Create(position, next, size));
                }
                else
                {
                    next = position.GetNextContextPosition(LogicalDirection.Forward) ?? range.End;
                    if (next.CompareTo(range.End) > 0) next = range.End;
                }
                if (next.CompareTo(position) <= 0) break;
                position = next;
            }
            return segments;
        }
        private void NormalizeIntegerSizes()
        {
            var range = new TextRange(Document.ContentStart, Document.ContentEnd);
            var segments = FontSegments(range);
            for (int i = segments.Count - 1; i >= 0; i--)
            {
                var segment = segments[i];
                new TextRange(segment.Item1, segment.Item2).ApplyPropertyValue(TextElement.FontSizeProperty, IntegerSize(segment.Item3));
            }
        }
        public Tuple<double, double> Scale(int delta, double minimum, double maximum)
        {
            bool hadSelection = !Selection.IsEmpty;
            var range = hadSelection ? new TextRange(Selection.Start, Selection.End) : new TextRange(Document.ContentStart, Document.ContentEnd);
            var caret = CaretPosition;
            var segments = FontSegments(range);
            if (segments.Count == 0)
            {
                object current = range.GetPropertyValue(TextElement.FontSizeProperty);
                double size = current is double ? (double)current : Document.FontSize;
                if (!IsReadOnly) size = ScaledSize(size, delta, minimum, maximum);
                if (!IsReadOnly) range.ApplyPropertyValue(TextElement.FontSizeProperty, size);
                return Tuple.Create(size, size);
            }
            double smallest = double.MaxValue, largest = double.MinValue;
            foreach (var segment in segments)
            {
                double size = IsReadOnly ? segment.Item3 : ScaledSize(segment.Item3, delta, minimum, maximum);
                smallest = Math.Min(smallest, size); largest = Math.Max(largest, size);
            }
            if (!IsReadOnly)
            {
                for (int i = segments.Count - 1; i >= 0; i--)
                {
                    var segment = segments[i];
                    double size = ScaledSize(segment.Item3, delta, minimum, maximum);
                    new TextRange(segment.Item1, segment.Item2).ApplyPropertyValue(TextElement.FontSizeProperty, size);
                }
                if (hadSelection) Selection.Select(range.Start, range.End);
                else if (caret != null) CaretPosition = caret;
            }
            return Tuple.Create(smallest, largest);
        }
        public void Highlight(string color)
        {
            if (IsReadOnly) return;
            var range = Selection.IsEmpty ? new TextRange(Document.ContentStart, Document.ContentEnd) : Selection;
            range.ApplyPropertyValue(TextElement.BackgroundProperty, string.IsNullOrWhiteSpace(color) ? null : Ui.Brush(color));
        }
        public void ToggleDirection()
        {
            if (IsReadOnly) return;
            bool wholeDocument = Selection.IsEmpty;
            var range = wholeDocument ? new TextRange(Document.ContentStart, Document.ContentEnd) : Selection;
            var paragraphs = ParagraphsInRange(range);
            if (paragraphs.Count == 0) return;
            FlowDirection current = wholeDocument
                ? (paragraphs.Any(p => p.FlowDirection == FlowDirection.RightToLeft) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight)
                : paragraphs[0].FlowDirection;
            FlowDirection target = current == FlowDirection.LeftToRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            if (wholeDocument)
            {
                // 整篇切换以文档方向为准，并清掉段落 / 行内残留的本地方向，保证再次触发可整体切回。
                Document.FlowDirection = target;
                foreach (var paragraph in paragraphs) ClearDirectionLocalValue(paragraph);
            }
            else
            {
                foreach (var paragraph in paragraphs) SetParagraphDirection(paragraph, target);
            }
        }
        public void ApplyDirection(FlowDirection direction)
        {
            if (IsReadOnly) return;
            if (Selection.IsEmpty)
            {
                Document.FlowDirection = direction;
                foreach (var paragraph in ParagraphsInRange(new TextRange(Document.ContentStart, Document.ContentEnd))) ClearDirectionLocalValue(paragraph);
            }
            else foreach (var paragraph in ParagraphsInRange(Selection)) SetParagraphDirection(paragraph, direction);
        }
        private List<Paragraph> ParagraphsInRange(TextRange range)
        {
            var result = new List<Paragraph>();
            foreach (var block in Document.Blocks) CollectParagraphs(block, range, result);
            return result;
        }
        private static void CollectParagraphs(Block block, TextRange range, List<Paragraph> result)
        {
            var paragraph = block as Paragraph;
            if (paragraph != null)
            {
                if (paragraph.ContentEnd.CompareTo(range.Start) >= 0 && paragraph.ContentStart.CompareTo(range.End) <= 0) result.Add(paragraph);
                return;
            }
            var section = block as Section;
            if (section != null) { foreach (var child in section.Blocks) CollectParagraphs(child, range, result); return; }
            var list = block as List;
            if (list != null) { foreach (var item in list.ListItems) foreach (var child in item.Blocks) CollectParagraphs(child, range, result); return; }
            var table = block as Table;
            if (table != null) { foreach (var group in table.RowGroups) foreach (var row in group.Rows) foreach (var cell in row.Cells) foreach (var child in cell.Blocks) CollectParagraphs(child, range, result); }
        }
        private static void SetParagraphDirection(Paragraph paragraph, FlowDirection direction)
        {
            ClearDirectionLocalValue(paragraph);
            paragraph.FlowDirection = direction;
        }
        private static void ClearDirectionLocalValue(Paragraph paragraph)
        {
            paragraph.ClearValue(FrameworkElement.FlowDirectionProperty);
            ClearInlineDirection(paragraph.Inlines);
        }
        private static void ClearInlineDirection(InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                inline.ClearValue(FrameworkElement.FlowDirectionProperty);
                var span = inline as Span;
                if (span != null) ClearInlineDirection(span.Inlines);
            }
        }
        public bool Find(string term)
        {
            if (string.IsNullOrEmpty(term)) return false;
            var text = new StringBuilder(); var starts = new System.Collections.Generic.List<TextPointer>(); var ends = new System.Collections.Generic.List<TextPointer>();
            var p = Document.ContentStart;
            while (p != null && p.CompareTo(Document.ContentEnd) < 0)
            {
                if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    string run = p.GetTextInRun(LogicalDirection.Forward); text.Append(run);
                    for (int i = 0; i < run.Length; i++) { starts.Add(p.GetPositionAtOffset(i)); ends.Add(p.GetPositionAtOffset(i + 1)); }
                    p = p.GetPositionAtOffset(run.Length);
                }
                else { if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement || (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementEnd && (p.Parent is Paragraph || p.Parent is LineBreak))) { text.Append('\n'); starts.Add(p); ends.Add(p.GetNextContextPosition(LogicalDirection.Forward)); } p = p.GetNextContextPosition(LogicalDirection.Forward); }
            }
            if (starts.Count == 0) return false;
            int from = starts.FindIndex(pointer => pointer.CompareTo(Selection.End) >= 0); string content = text.ToString();
            int offset = from < 0 ? -1 : content.IndexOf(term, from, StringComparison.OrdinalIgnoreCase);
            if (offset < 0) offset = content.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (offset < 0) return false;
            Selection.Select(starts[offset], ends[offset + term.Length - 1]); Focus(); return true;
        }
        private TextRange CheckboxAt(Point point)
        {
            var position = GetPositionFromPoint(point, true);
            if (position == null) return null;
            foreach (var offset in new[] { 0, -1, 1, -2, 2 })
            {
                var candidate = offset == 0 ? position : position.GetPositionAtOffset(offset);
                if (candidate == null) continue;
                var next = candidate.GetPositionAtOffset(1, LogicalDirection.Forward);
                if (next == null) continue;
                var rect = candidate.GetCharacterRect(LogicalDirection.Forward);
                if (rect.IsEmpty || point.X < rect.Left - 8 || point.X > rect.Right + 12 || point.Y < rect.Top - 6 || point.Y > rect.Bottom + 6) continue;
                var range = new TextRange(candidate, next);
                if (range.Text == "☐" || range.Text == "☑") return range;
            }
            return null;
        }
        public bool ToggleCheckboxAt(Point point)
        {
            if (IsReadOnly) return false;
            var range = CheckboxAt(point);
            if (range == null) return false;
            range.Text = range.Text == "☐" ? "☑" : "☐";
            CaretPosition = range.End;
            Focus();
            return true;
        }
        public bool OpenLink(Uri uri)
        {
            if (uri == null) return false;
            if (!LinkPolicy.IsAllowed(uri, CustomLinkSchemes))
            {
                Ui.Error(new InvalidOperationException(string.Format(Ui.Text("此链接协议不在允许列表中：{0}。可在 设置 → 内容 → 链接协议 中添加。"), uri.Scheme)));
                return false;
            }
            try { Process.Start(new ProcessStartInfo(uri.OriginalString) { UseShellExecute = true }); return true; }
            catch (Exception ex) { Ui.Error(ex); return false; }
        }
    }
}
