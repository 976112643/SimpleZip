using System.Windows;
using System.Windows.Input;

namespace SimpleZip
{
    /// <summary>中文 Fluent 风格确认框。</summary>
    public partial class ConfirmDialog : Window
    {
        public bool Confirmed { get; private set; }

        public ConfirmDialog(string title, string message, string confirmText = "继续", string cancelText = "取消")
        {
            InitializeComponent();
            Title = string.IsNullOrEmpty(title) ? "简单压缩" : title;
            TitleText.Text = string.IsNullOrEmpty(title) ? "确认" : title;
            MessageText.Text = message ?? "";
            OkButton.Content = string.IsNullOrEmpty(confirmText) ? "继续" : confirmText;
            CancelButton.Content = string.IsNullOrEmpty(cancelText) ? "取消" : cancelText;
            WindowGlass.Attach(this, RootBorder, 10);
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            WindowActivation.AttachPrompt(this);
            OkButton.Focus();
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            Confirmed = true;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            Confirmed = false;
            DialogResult = false;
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