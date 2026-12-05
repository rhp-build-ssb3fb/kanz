using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Kanz.UI;

/// <summary>One-field prompt used for collection and tag names.</summary>
public sealed class PromptDialog : Window
{
    private readonly TextBox _box;
    private string? _result;

    public PromptDialog(string title, string label, string initial = "")
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dlg.Brush("Bg");
        Padding = new Thickness(16);
        CanResize = false;

        _box = new TextBox { Text = initial, Watermark = label, FontSize = 14 };

        var ok = new Button { Content = "حفظ", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "إلغاء", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 0, 0) };

        ok.Click += (_, _) => { _result = _box.Text ?? ""; Close(); };
        cancel.Click += (_, _) => { _result = null; Close(); };
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { _result = _box.Text ?? ""; Close(); }
            if (e.Key == Avalonia.Input.Key.Escape) { _result = null; Close(); }
        };

        Content = Dlg.Card(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Dlg.Title(title),
                Dlg.Body(label),
                _box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, ok }
                }
            }
        });

        Opened += (_, _) => _box.Focus();
    }

    public Task<string?> Ask(Window owner) => ShowDialog<string?>(owner);

    public string? Result => _result;
}
