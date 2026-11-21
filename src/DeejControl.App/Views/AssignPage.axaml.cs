using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DeejControl.Views;

public partial class AssignPage : UserControl
{
    public AssignPage()
    {
        InitializeComponent();
        // Numeric fields (TextBox.digits): refuse non-digit keystrokes before they reach the text.
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
    }

    private static void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (e.Source is Control c && c.FindAncestorOfType<TextBox>(includeSelf: true) is { } box
            && box.Classes.Contains("digits")
            && e.Text is { Length: > 0 } text && !text.All(char.IsAsciiDigit))
        {
            e.Handled = true;
        }
    }
}
