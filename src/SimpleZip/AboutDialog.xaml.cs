using System.Windows;
using System.Windows.Input;

namespace SimpleZip
{
    /// <summary>帮助 → 关于：复用 AboutPanel，内容与“设置 → 关于”完全一致。</summary>
    public partial class AboutDialog : Window
    {
        public AboutDialog()
        {
            InitializeComponent();
            WindowGlass.Attach(this, RootBorder, 10);
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            WindowActivation.AttachPrompt(this);
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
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