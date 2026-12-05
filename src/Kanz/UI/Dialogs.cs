using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Kanz.Core;

namespace Kanz.UI;

internal static class Dlg
{
    public static Border Card(Control content, double width = 460) => new()
    {
        Background = Brush("Surface"),
        BorderBrush = Brush("Line"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(22),
        Width = width,
        Child = content
    };

    public static IBrush Brush(string key)
    {
        var app = Application.Current;
        if (app != null)
        {
            foreach (var variant in new[] { app.ActualThemeVariant, Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
                if (app.TryGetResource(key, variant, out var v) && v is IBrush b) return b;
        }
        return Brushes.Black;
    }

    public static TextBlock Title(string text) => new()
    {
        Text = text,
        FontSize = 19,
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(0, 0, 0, 12)
    };

    public static TextBlock Body(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Brush("Muted"),
        FontSize = 13,
        LineHeight = 21
    };
}

public sealed class MessageDialog : Window
{
    public MessageDialog(string title, string body)
    {
        Title = title;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dlg.Brush("Bg");
        var ok = new Button { Content = "حسناً", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Left };
        ok.Click += (_, _) => Close();
        Content = Dlg.Card(new StackPanel
        {
            Spacing = 14,
            Children = { Dlg.Title(title), Dlg.Body(body), ok }
        }, 500);
        Padding = new Thickness(16);
    }
}

public sealed class AddDialog : Window
{
    private readonly TextBox _url;
    public AddDialog()
    {
        Title = "حفظ رابط";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dlg.Brush("Bg");
        Padding = new Thickness(16);
        _url = new TextBox { Watermark = "https://…", FontSize = 14 };
        var save = new Button { Content = "حفظ", Classes = { "primary" } };
        var cancel = new Button { Content = "إلغاء", Classes = { "ghost" } };
        save.Click += (_, _) => Close(_url.Text);
        cancel.Click += (_, _) => Close(null);
        Content = Dlg.Card(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Dlg.Title("حفظ رابط"),
                Dlg.Body("الصق رابطاً، أو اسحب صفحة من المتصفح إلى النافذة. الصورة المصغرة تُجلب من الموقع تلقائياً."),
                _url,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Children = { save, cancel }
                }
            }
        }, 540);
        Opened += (_, _) => _url.Focus();
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Close(_url.Text); };
    }
}

public sealed class ExportDialog : Window
{
    public ExportDialog()
    {
        Title = "تصدير";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dlg.Brush("Bg");
        Padding = new Thickness(16);

        var panel = new StackPanel { Spacing = 8 };
        void Option(string label, string hint, string key)
        {
            var b = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 10)
            };
            b.Content = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, FontSize = 13.5 },
                    new TextBlock { Text = hint, FontSize = 11.5, Foreground = Dlg.Brush("Muted") }
                }
            };
            b.Click += (_, _) => Close(key);
            panel.Children.Add(b);
        }
        Option("ملف إشارات للمتصفحات (HTML)", "يفتح في كروم وإيدج وفايرفوكس وسفاري", "html");
        Option("ملف كروم وإيدج (JSON)", "ملف الإشارات الذي يستورده المتصفح مباشرة", "chrome");
        Option("جدول بيانات (CSV)", "المجلد، الرابط، العنوان، الملاحظة، الوسوم، التاريخ", "csv");
        Option("قائمة روابط (TXT)", "رابط واحد في كل سطر", "txt");
        Option("نسخة كاملة (ZIP)", "كل شيء: الروابط والملاحظات والمقتطفات والملفات والصور", "zip");
        Option("صفحة HTML لمجموعة (نشر)", "ملف واحد مكتفٍ بذاته بالصور والوسوم والملاحظات، يُفتح في أي متصفح ويُرسل لأي شخص", "publish");

        Content = Dlg.Card(new StackPanel
        {
            Spacing = 12,
            Children = { Dlg.Title("تصدير"), Dlg.Body("كل صيغة هنا يمكن استيرادها مرة أخرى إلى كنز. وملفات المتصفح تُفتح فيه مباشرة."), panel }
        }, 540);
    }
}

public sealed class SettingsDialog : Window
{
    public SettingsDialog(MainViewModel vm)
    {
        Title = "إعدادات";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dlg.Brush("Bg");
        Padding = new Thickness(16);

        var bookmarklet = "javascript:(function(){window.open('http://127.0.0.1:17893/add?url='+encodeURIComponent(location.href)+'&title='+encodeURIComponent(document.title),'kanz','width=420,height=160');})();";
        var code = new SelectableTextBlock
        {
            Text = bookmarklet,
            FontFamily = new FontFamily("Consolas, DejaVu Sans Mono"),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dlg.Brush("Muted")
        };

        var clip = new CheckBox
        {
            Content = "حفظ تلقائي لأي رابط يُنسخ إلى الحافظة",
            IsChecked = vm.Store.GetSetting("clipboard_auto", "0") == "1"
        };
        clip.IsCheckedChanged += (_, _) => vm.Store.SetSetting("clipboard_auto", clip.IsChecked == true ? "1" : "0");

        var conc = new NumericUpDown { Minimum = 1, Maximum = 12, Value = vm.Thumbs.Concurrency, Width = 90 };
        conc.ValueChanged += (_, _) => vm.Thumbs.Concurrency = (int)(conc.Value ?? 4);

        var reindex = new Button { Content = "إعادة بناء الفهرس" };
        reindex.Click += async (_, _) =>
        {
            var d = new MessageDialog("الفهرس", "يعاد بناء فهرس البحث الآن.");
            await d.ShowDialog(this);
            await Task.Run(() => vm.Store.ReindexAll());
        };

        Content = Dlg.Card(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Dlg.Title("إعدادات"),
                Dlg.Body("الاختصار العام: Ctrl + Alt + D يحفظ الرابط المنسوخ أو يفتح نافذة الحفظ. الاختصار يعمل على ويندوز فقط."),
                Dlg.Body("أداة الحفظ في المتصفح: اسحب هذا الرابط إلى شريط الإشارات، واضغطه على أي صفحة."),
                code,
                clip,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children = { new TextBlock { Text = "عدد جلب المصغرات في نفس الوقت", VerticalAlignment = VerticalAlignment.Center }, conc }
                },
                reindex,
                Dlg.Body("مكان المكتبة: " + vm.Store.DataDir)
            }
        }, 610);
    }
}

public sealed class EditDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly Bookmark _b;
    private readonly TextBox _title;
    private readonly TextBox _note;
    private readonly TextBox _tags;
    private readonly ComboBox _coll;
    private readonly Image _preview;

    public EditDialog(MainViewModel vm, Bookmark b)
    {
        _vm = vm;
        _b = b;
        Title = "تعديل";
        Width = 620;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dlg.Brush("Bg");
        Padding = new Thickness(16);

        _title = new TextBox { Text = b.Title };
        _note = new TextBox { Text = b.Note, AcceptsReturn = true, Height = 80, TextWrapping = TextWrapping.Wrap };
        _tags = new TextBox { Text = string.Join(", ", b.Tags) };
        var collections = new List<Collection> { new() { Id = 0, Title = "بدون مكتبة" } };
        collections.AddRange(vm.Store.Collections());
        _coll = new ComboBox { ItemsSource = collections, SelectedIndex = 0 };
        _coll.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Collection>((c, _) => new TextBlock { Text = c.Title });
        var idx = collections.FindIndex(c => c.Id == (b.CollectionId ?? 0));
        _coll.SelectedIndex = idx < 0 ? 0 : idx;

        _preview = new Image { Height = 150, Stretch = Stretch.UniformToFill };
        LoadPreview();

        var fromSite = new Button { Content = "جلب من الموقع" };
        fromSite.Click += async (_, _) =>
        {
            fromSite.IsEnabled = false;
            var ok = await _vm.Pipeline.RefreshThumbAsync(_b.Id);
            LoadPreview();
            fromSite.IsEnabled = true;
        };
        var paste = new Button { Content = "لصق صورة" };
        paste.Click += async (_, _) =>
        {
            var bmp = await Clipboard.GetDataAsync("PNG") as Stream;
            if (bmp == null) return;
            using var ms = new MemoryStream();
            await bmp.CopyToAsync(ms);
            ApplyImageBytes(ms.ToArray());
        };
        var upload = new Button { Content = "رفع صورة" };
        upload.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Images") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp" } } }
            });
            if (files.Count == 0) return;
            var path = files[0].TryGetLocalPath();
            if (path == null) return;
            ApplyImageBytes(await File.ReadAllBytesAsync(path));
        };
        var fromPage = new Button { Content = "صور من الصفحة" };
        fromPage.Click += async (_, _) =>
        {
            var picker = new ImagePickerDialog(_vm, _b);
            await picker.ShowDialog(this);
            LoadPreview();
        };

        var save = new Button { Content = "حفظ", Classes = { "primary" } };
        var cancel = new Button { Content = "إلغاء", Classes = { "ghost" } };
        save.Click += (_, _) =>
        {
            _b.Title = _title.Text ?? _b.Title;
            _b.Note = _note.Text ?? "";
            _b.Tags = TextUtil.SplitTags(_tags.Text);
            if (_coll.SelectedItem is Collection c) _b.CollectionId = c.Id == 0 ? null : c.Id;
            _vm.Store.Update(_b);
            Close();
        };
        cancel.Click += (_, _) => Close();

        Content = Dlg.Card(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Dlg.Title("تعديل الرابط"),
                Dlg.Body(b.Url),
                new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Height = 150, Background = Dlg.Brush("ChipBg"), Child = _preview },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { fromSite, paste, upload, fromPage }
                },
                _title, _note, _tags, _coll,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, cancel } }
            }
        }, 590);
    }

    private void LoadPreview()
    {
        var fresh = _vm.Store.Get(_b.Id);
        if (fresh != null) _b.ThumbPath = fresh.ThumbPath;
        var bmp = BookmarkVm.Load(_b.ThumbPath);
        if (bmp != null) _preview.Source = bmp;
    }

    private void ApplyImageBytes(byte[] bytes)
    {
        var normalized = Thumbs.Normalize(bytes) ?? bytes;
        var path = Path.Combine(_vm.Store.DataDir, "thumbs", UrlUtil.FileNameFor(_b.UrlNorm, "") + "-custom.jpg");
        File.WriteAllBytes(path, normalized);
        _vm.Store.SetThumb(_b.Id, path);
        BookmarkVm.ClearCache();
        LoadPreview();
    }
}

public sealed class ImagePickerDialog : Window
{
    public ImagePickerDialog(MainViewModel vm, Bookmark b)
    {
        Title = "صور من الصفحة";
        Width = 760;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dlg.Brush("Bg");
        Padding = new Thickness(16);

        var wrap = new WrapPanel();
        foreach (var url in b.PageImages.Take(14))
        {
            var btn = new Button { Margin = new Thickness(6), Padding = new Thickness(0) };
            var img = new Image { Width = 210, Height = 118, Stretch = Stretch.UniformToFill };
            var border = new Border
            {
                Width = 210,
                Height = 118,
                CornerRadius = new CornerRadius(10),
                ClipToBounds = true,
                Background = Dlg.Brush("ChipBg"),
                Child = img
            };
            btn.Content = border;
            btn.Click += async (_, _) =>
            {
                var bytes = await vm.Fetcher.DownloadImageAsync(url);
                if (bytes == null) return;
                var norm = Thumbs.Normalize(bytes);
                if (norm == null) return;
                var path = Path.Combine(vm.Store.DataDir, "thumbs", UrlUtil.FileNameFor(b.UrlNorm, "") + "-pick.jpg");
                await File.WriteAllBytesAsync(path, norm);
                vm.Store.SetThumb(b.Id, path);
                BookmarkVm.ClearCache();
                Close();
            };
            _ = LoadAsync(img, url, vm);
            wrap.Children.Add(btn);
        }

        Content = Dlg.Card(new StackPanel
        {
            Spacing = 10,
            Children = { Dlg.Title("اختر صورة من الصفحة"), new ScrollViewer { Height = 430, Content = wrap } }
        }, 720);
    }

    private static async Task LoadAsync(Image img, string url, MainViewModel vm)
    {
        var bytes = await vm.Fetcher.DownloadImageAsync(url);
        if (bytes == null) return;
        try
        {
            using var ms = new MemoryStream(bytes);
            img.Source = new Bitmap(ms);
        }
        catch { }
    }
}

public sealed class DuplicatesDialog : Window
{
    public DuplicatesDialog(MainViewModel vm, List<DupGroup> groups)
    {
        Title = "المكررة";
        Width = 880;
        Height = 660;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dlg.Brush("Bg");
        Padding = new Thickness(16);

        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(Dlg.Title($"المكررة: {groups.Count} مجموعة"));
        panel.Children.Add(Dlg.Body("كل مجموعة تعرض نسخها جنباً إلى جنب. اختر النسخة التي تبقى، والباقي يُدمج فيها: الوسوم والملاحظات والهايلايتس تنتقل إليها، ثم تُنقل الزيادة إلى السلة."));

        foreach (var g in groups.Take(30))
        {
            var card = new Border
            {
                Background = Dlg.Brush("Surface"),
                BorderBrush = Dlg.Brush("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14)
            };
            var inner = new StackPanel { Spacing = 10 };
            inner.Children.Add(new TextBlock
            {
                Text = (g.Reason == "url" ? "نفس الرابط" : "نفس العنوان") + " · " + g.Items.Count + " نسخة",
                FontSize = 11.5,
                Foreground = Dlg.Brush("Muted")
            });

            var cols = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            foreach (var item in g.Items)
            {
                var col = new Border
                {
                    Width = 242,
                    Background = Dlg.Brush("ChipBg"),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10)
                };
                var body = new StackPanel { Spacing = 6 };
                var thumb = new Border { Height = 96, Width = 226, CornerRadius = new CornerRadius(7), ClipToBounds = true, Background = Dlg.Brush("ChipBg"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,0,0,6) };
                var bmp = BookmarkVm.Load(item.ThumbPath);
                if (bmp != null) thumb.Child = new Image { Source = bmp, Stretch = Stretch.Uniform, Width = 226, Height = 96 };
                body.Children.Add(thumb);
                body.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeight.SemiBold, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 222 });
                body.Children.Add(new TextBlock { Text = UrlUtil.Domain(item.Url), FontSize = 11, Foreground = Dlg.Brush("Muted"), Margin = new Thickness(0, 2, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis });
                body.Children.Add(new TextBlock
                {
                    Text = (item.Tags.Count == 0 ? "بلا وسوم" : string.Join(" · ", item.Tags.Take(3))) +
                           " · " + (string.IsNullOrWhiteSpace(item.Note) ? "بلا ملاحظة" : "بها ملاحظة") +
                           " · " + item.HighlightCount + " هايلايت",
                    FontSize = 10.5,
                    Foreground = Dlg.Brush("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 222
                });
                var keep = new Button { Content = "احتفظ بهذا", FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
                keep.Click += (_, _) =>
                {
                    var merged = vm.Store.MergeGroup(g, item.Id);
                    vm.RefreshNav();
                    vm.RunSearch();
                    keep.Content = $"تم دمج {merged}";
                    keep.IsEnabled = false;
                };
                body.Children.Add(keep);
                col.Child = body;
                cols.Children.Add(col);
            }
            inner.Children.Add(cols);
            card.Child = inner;
            panel.Children.Add(card);
        }

        Content = Dlg.Card(new ScrollViewer { Height = 580, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = panel }, 830);
    }
}
