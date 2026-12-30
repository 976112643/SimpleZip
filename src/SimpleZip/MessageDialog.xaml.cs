using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SimpleZip
{
    /// <summary>统一主题消息框：信息/警告/错误/确认四类矢量图标，支持 OK/OKCancel/YesNo/YesNoCancel 与 ESC/回车语义。</summary>
    public partial class MessageDialog : Window
    {
        private const string IconInfo = "M9,1 A8,8 0 1 1 9,17 A8,8 0 1 1 9,1 M9,8.2 V12.8 M9,5.6 L9,5.7";
        private const string IconWarning = "M9,1.8 L16.5,15.2 H1.5 Z M9,6.5 V10.8 M9,12.8 L9,13.0";
        private const string IconError = "M9,1 A8,8 0 1 1 9,17 A8,8 0 1 1 9,1 M6,6 L12,12 M12,6 L6,12";
        private const string IconQuestion = "M9,1 A8,8 0 1 1 9,17 A8,8 0 1 1 9,1 M6.6,6.7 C6.7,4.8 8.1,4 9.6,4 C11.2,4 12.5,5 12.5,6.6 C12.5,8.2 11.2,8.8 10,9.5 C9.3,10 9,10.5 9,11.4 M9,14 L9,14.1";

        private MessageBoxResult _result = MessageBoxResult.None;
        private MessageBoxResult _closeResult = MessageBoxResult.Cancel;
        private Button _defaultButton;

        public MessageBoxResult Result { get { return _result; } }

        public MessageDialog(string caption, string message, MessageBoxButton buttons, MessageBoxImage image)
        {
            InitializeComponent();
            Title = string.IsNullOrEmpty(caption) ? "简单压缩" : caption;
            TitleText.Text = string.IsNullOrEmpty(caption) ? "提示" : caption;
            MessageText.Text = message ?? "";
            ApplyIcon(image);
            BuildButtons(buttons);
            WindowGlass.Attach(this, RootBorder, 10);
        }

        private void ApplyIcon(MessageBoxImage image)
        {
            if (image == MessageBoxImage.Warning)
            {
                IconPath.Data = Geometry.Parse(IconWarning);
                IconHost.SetResourceReference(Border.BackgroundProperty, "WarningBgBrush");
                IconPath.SetResourceReference(Path.StrokeProperty, "WarningTextBrush");
            }
            else if (image == MessageBoxImage.Error || image == MessageBoxImage.Stop || image == MessageBoxImage.Hand)
            {
                IconPath.Data = Geometry.Parse(IconError);
                IconHost.SetResourceReference(Border.BackgroundProperty, "DangerBgBrush");
                IconPath.SetResourceReference(Path.StrokeProperty, "DangerTextBrush");
            }
            else if (image == MessageBoxImage.Question)
            {
                IconPath.Data = Geometry.Parse(IconQuestion);
                IconHost.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                IconPath.SetResourceReference(Path.StrokeProperty, "AccentTextBrush");
            }
            else
            {
                IconPath.Data = Geometry.Parse(IconInfo);
                IconHost.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                IconPath.SetResourceReference(Path.StrokeProperty, "AccentTextBrush");
            }
        }

        private void BuildButtons(MessageBoxButton buttons)
        {
            if (buttons == MessageBoxButton.OK)
            {
                _closeResult = MessageBoxResult.OK;
                AddButton("确定", MessageBoxResult.OK, true, true, true);
            }
            else if (buttons == MessageBoxButton.OKCancel)
            {
                _closeResult = MessageBoxResult.Cancel;
                AddButton("确定", MessageBoxResult.OK, true, false, true);
                AddButton("取消", MessageBoxResult.Cancel, false, true, false);
            }
            else if (buttons == MessageBoxButton.YesNo)
            {
                _closeResult = MessageBoxResult.No;
                AddButton("是", MessageBoxResult.Yes, true, false, true);
                AddButton("否", MessageBoxResult.No, false, true, false);
            }
            else
            {
                _closeResult = MessageBoxResult.Cancel;
                AddButton("是", MessageBoxResult.Yes, true, false, true);
                AddButton("否", MessageBoxResult.No, false, false, false);
                AddButton("取消", MessageBoxResult.Cancel, false, true, false);
            }
        }

        private void AddButton(string text, MessageBoxResult result, bool primary, bool isCancel, bool isDefault)
        {
            var btn = new Button
            {
                Content = text,
                MinWidth = 76,
                Height = 32,
                Margin = new Thickness(8, 0, 0, 0),
                IsDefault = isDefault,
                IsCancel = isCancel
            };
            btn.SetResourceReference(StyleProperty, primary ? "PrimaryButton" : "BaseButton");
            btn.Click += (s, e) =>
            {
                _result = result;
                _closeResult = result;
                Close();
            };
            ButtonPanel.Children.Add(btn);
            if (isDefault) _defaultButton = btn;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (Owner == null)
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                ShowInTaskbar = true;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                ShowInTaskbar = false;
            }
            WindowActivation.Attach(this);
            if (_defaultButton != null) _defaultButton.Focus();
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_result == MessageBoxResult.None) _result = _closeResult;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            _result = _closeResult;
            Close();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }
    }
}