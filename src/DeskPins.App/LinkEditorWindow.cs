using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeskPins.App
{
    // 便签内已有链接的编辑弹窗：修改显示文字与链接地址，不修改链接以外的正文。
    public sealed class LinkEditorWindow : Window
    {
        private readonly TextBox labelBox, addressBox;
        private readonly TextBlock errorText;

        public string LinkLabel { get; private set; }
        public string LinkAddress { get; private set; }

        public LinkEditorWindow(string label, string address)
        {
            Title = Ui.Text("编辑链接");
            Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Ui.FitDialog(this, 380, 0);

            labelBox = new TextBox { Text = label ?? "", MinWidth = 280, MinHeight = 30, Padding = new Thickness(6, 3, 6, 3) };
            addressBox = new TextBox { Text = address ?? "", MinWidth = 280, MinHeight = 30, Padding = new Thickness(6, 3, 6, 3) };
            AutomationProperties.SetName(labelBox, Ui.Text("显示文字"));
            AutomationProperties.SetName(addressBox, Ui.Text("链接地址"));
            errorText = new TextBlock { Foreground = UiTheme.Danger, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 0) };

            var panel = new StackPanel();
            Ui.Field(panel, "显示文字", labelBox);
            Ui.Field(panel, "链接地址", addressBox);
            panel.Children.Add(errorText);

            var ok = Ui.PrimaryButton("确定", () => { if (ApplyChanges()) DialogResult = true; }); ok.IsDefault = true;
            var cancel = Ui.Button("取消", () => Close()); cancel.IsCancel = true;
            Ui.DialogContent(this, panel, ok, cancel);

            addressBox.TextChanged += (s, e) => errorText.Text = "";
            Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(() => { addressBox.Focus(); addressBox.SelectAll(); }), DispatcherPriority.Input);
        }

        public bool ApplyChanges()
        {
            string label = labelBox.Text ?? "";
            string address = (addressBox.Text ?? "").Trim();
            Uri uri;
            if (!TextEditor.TryParseLinkAddress(address, out uri))
            {
                errorText.Text = Ui.Text("链接地址无效。");
                addressBox.Focus();
                return false;
            }
            errorText.Text = "";
            LinkLabel = label;
            LinkAddress = address;
            return true;
        }
    }
}
