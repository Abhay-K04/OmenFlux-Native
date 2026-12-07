using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OmenFLUX.Dialogs
{
    public partial class CyberDialog : Window
    {
        public string InputValue => TxtInput.Text.Trim();

        private CyberDialog(Window? owner, string title, string message, bool isInput, string confirmText, bool isDanger)
        {
            InitializeComponent();
            if (owner != null) Owner = owner;

            TxtTitle.Text = title;
            TxtMessage.Text = message;
            BtnConfirm.Content = confirmText;

            if (isDanger)
            {
                BtnConfirm.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x55));
                BtnConfirm.BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x55));
                BtnConfirm.Foreground = Brushes.White;
            }

            if (isInput)
            {
                TxtInput.Visibility = Visibility.Visible;
                Loaded += (_, _) =>
                {
                    TxtInput.Focus();
                    TxtInput.SelectAll();
                };
            }
        }

        public static string? Prompt(Window owner, string title, string message, string confirmText = "SAVE PROFILE")
        {
            var dlg = new CyberDialog(owner, title, message, isInput: true, confirmText: confirmText, isDanger: false);
            return dlg.ShowDialog() == true ? dlg.InputValue : null;
        }

        public static bool Confirm(Window owner, string title, string message, string confirmText = "CONFIRM", bool isDanger = true)
        {
            var dlg = new CyberDialog(owner, title, message, isInput: false, confirmText: confirmText, isDanger: isDanger);
            return dlg.ShowDialog() == true;
        }

        private void TxtInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                DialogResult = true;
                Close();
            }
            else if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
