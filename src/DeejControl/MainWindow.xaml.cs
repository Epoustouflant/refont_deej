using System.Windows;
using System.Windows.Controls;
using DeejControl.ViewModels;

namespace DeejControl
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void SerialLogTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (DataContext is MainViewModel { AutoScrollEnabled: true })
            {
                SerialLogTextBox.ScrollToEnd();
            }
        }
    }
}
