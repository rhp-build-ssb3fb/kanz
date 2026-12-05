using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Kanz.Core;

namespace Kanz.UI;

public partial class MainWindow : Window
{
    public MainViewModel Vm { get; private set; } = null!;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kanz");
        Vm = new MainViewModel(new Store(dataDir));
        DataContext = Vm;
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        Opened += (_, _) => { Vm.RunSearch(); StartClipboardWatch(); };
    }

    public MainWindow(MainViewModel vm) : this()
    {
        Vm = vm;
        DataContext = vm;
    }

    private void OnCardClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BookmarkVm b })
        {
            Vm.Selected = b;
            Vm.ReaderOpen = true;
        }
    }

    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: BookmarkVm b })
        {
            Vm.Selected = b;
            Vm.ReaderOpen = true;
        }
    }

    private void OnCloseReader(object? sender, RoutedEventArgs e) => Vm.ReaderOpen = false;

    private void OnGridView(object? sender, RoutedEventArgs e) => Vm.Grid = true;
    private void OnListView(object? sender, RoutedEventArgs e) => Vm.Grid = false;

    private void OnSortClick(object? sender, RoutedEventArgs e)
        => Vm.Sort = Vm.Sort == "added" ? "title" : "added";

    private void OnToggleLang(object? sender, RoutedEventArgs e)
        => Vm.Lang = Vm.Lang == "ar" ? "en" : "ar";

    private void OnToggleTheme(object? sender, RoutedEventArgs e)
    {
        Vm.Dark = !Vm.Dark;
        if (Application.Current != null)
            Application.Current.RequestedThemeVariant = Vm.Dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
    }

    private void OnScopeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string scope })
        {
            if (scope == "duplicates") { ShowDuplicates(); return; }
            var title = Strings.Get(Vm.Lang, scope);
            Vm.SetScope(scope, title);
        }
    }

    private void OnCollectionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: long id } b && b.DataContext is CollectionNodeVm node)
            Vm.SetCollection(id, node.Title);
    }

    private void OnTagClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }) Vm.SetTag(tag);
    }

    private void OnSavedSearchClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string q }) { Vm.SearchText = q; }
    }

    private void OnPauseThumbs(object? sender, RoutedEventArgs e) => Vm.TogglePauseThumbs();

    private async void OnAddClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new AddDialog();
        var url = await dialog.ShowDialog<string?>(this);
        if (string.IsNullOrWhiteSpace(url)) return;
        var outcome = await Vm.SaveUrlAsync(url.Trim());
        if (outcome.Message == "exists") Vm.Status = "الرابط موجود بالفعل";
    }

    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "استيراد",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Bookmarks") { Patterns = new[] { "*.html", "*.htm", "*.json", "*.csv", "*.txt" } },
                FilePickerFileTypes.All
            }
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path == null) return;
        Vm.Busy = true;
        var result = await Task.Run(() => Importer.ImportFile(path, Vm.Store));
        Vm.Busy = false;
        Vm.RefreshNav();
        Vm.RunSearch();
        Vm.Status = $"استيراد: {result.Added} جديد، {result.Merged} مدموج، {result.Skipped} متروك";
        var ids = Vm.Store.Search(new SearchRequest { Scope = "all", Limit = 2000 }, out _)
            .Where(b => b.AddedVia == "import").Select(b => b.Id).ToList();
        if (ids.Count > 0) Vm.EnqueueThumbs(ids);
        var dlg = new MessageDialog("تم الاستيراد",
            $"{result.Added} رابط جديد، {result.Merged} كان موجوداً فدُمج، {result.Skipped} لم يُقرأ.\n" +
            $"المكتبات: {result.Collections}، الزمن: {result.Elapsed.TotalSeconds:0.0} ثانية.\n" +
            "المصغرات تُجلب الآن في الخلفية ويمكنك إيقافها مؤقتاً من الشريط أعلى القائمة.");
        await dlg.ShowDialog(this);
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        var dlg = new ExportDialog();
        var choice = await dlg.ShowDialog<string?>(this);
        if (string.IsNullOrEmpty(choice)) return;
        var ext = choice switch
        {
            "html" => "html",
            "chrome" => "json",
            "csv" => "csv",
            "txt" => "txt",
            _ => "zip"
        };
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "تصدير",
            SuggestedFileName = "kanz-bookmarks." + ext,
            DefaultExtension = ext
        });
        if (file == null) return;
        var path = file.TryGetLocalPath();
        if (path == null) return;
        await Task.Run(() =>
        {
            switch (choice)
            {
                case "html": Exporter.ToNetscapeHtml(Vm.Store, path); break;
                case "chrome": Exporter.ToChromeJson(Vm.Store, path); break;
                case "csv": Exporter.ToCsv(Vm.Store, path); break;
                case "txt": Exporter.ToTxt(Vm.Store, path); break;
                default: Exporter.ToBackupZip(Vm.Store, path, Vm.Store.DataDir); break;
            }
        });
        Vm.Status = "تم التصدير: " + Path.GetFileName(path);
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        var dlg = new SettingsDialog(Vm);
        await dlg.ShowDialog(this);
    }

    private void OnSaveNote(object? sender, RoutedEventArgs e) => Vm.SaveReaderNote();

    private void OnAddHighlight(object? sender, RoutedEventArgs e) => Vm.AddHighlightFromBox();

    private void OnRemoveHighlight(object? sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is long id) Vm.RemoveHighlight(id);
    }

    private void OnDeleteBookmark(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected == null) return;
        Vm.Store.SetStatus(Vm.Selected.Id, "trash");
        Vm.ReaderOpen = false;
        Vm.RefreshNav();
        Vm.RunSearch();
        Vm.Status = Strings.Get(Vm.Lang, "trash");
    }

    private void OnOpenInBrowser(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected == null) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Vm.Selected.Model.Url,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private async void OnCopyLink(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected == null || Clipboard == null) return;
        await Clipboard.SetTextAsync(Vm.Selected.Model.Url);
        Vm.Status = "تم نسخ الرابط";
    }

    private async void OnEditBookmark(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected == null) return;
        var dlg = new EditDialog(Vm, Vm.Selected.Model);
        await dlg.ShowDialog(this);
        Vm.RefreshNav();
        Vm.RunSearch();
    }

    private async void ShowDuplicates()
    {
        var groups = await Task.Run(() => Vm.Store.Duplicates(60));
        var dlg = new DuplicatesDialog(Vm, groups);
        await dlg.ShowDialog(this);
        Vm.RefreshNav();
        Vm.RunSearch();
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains(DataFormats.Files) || e.Data.Contains(DataFormats.Text)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var items = e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => p != null).ToList() ?? new List<string?>();
        if (items.Count > 0)
        {
            foreach (var path in items)
            {
                if (path == null) continue;
                if (path.EndsWith(".html") || path.EndsWith(".json") || path.EndsWith(".csv") || path.EndsWith(".txt"))
                {
                    var res = await Task.Run(() => Importer.ImportFile(path, Vm.Store));
                    Vm.Status = $"استيراد: {res.Added} جديد، {res.Merged} مدموج";
                }
                else
                {
                    await Vm.SaveUrlAsync(path);
                }
            }
            Vm.RefreshNav();
            Vm.RunSearch();
            return;
        }
        var text = e.Data.GetText();
        if (UrlUtil.IsLikelyUrl(text))
        {
            var outcome = await Vm.SaveUrlAsync(text!.Trim());
            Vm.Status = outcome.Message == "exists" ? "الرابط موجود بالفعل" : "تم الحفظ";
        }
    }

    private string _lastClipboard = "";
    private DispatcherTimer? _clipTimer;

    private void StartClipboardWatch()
    {
        if (Vm.Store.GetSetting("clipboard_watch", "1") != "1") return;
        _clipTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _clipTimer.Tick += async (_, _) =>
        {
            try
            {
                var text = await Clipboard!.GetTextAsync();
                if (string.IsNullOrWhiteSpace(text) || text == _lastClipboard) return;
                _lastClipboard = text;
                if (!UrlUtil.IsLikelyUrl(text)) return;
                if (Vm.Store.FindByNorm(UrlUtil.Normalize(text)) != null) return;
                if (Vm.Store.GetSetting("clipboard_auto", "0") != "1") return;
                await Vm.SaveUrlAsync(text.Trim());
                Vm.Status = "حُفظ من الحافظة";
            }
            catch { }
        };
        _clipTimer.Start();
    }
}
