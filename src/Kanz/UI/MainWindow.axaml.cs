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
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Kanz.Core;

namespace Kanz.UI;

public partial class MainWindow : Window
{
    public MainViewModel Vm { get; private set; } = null!;

    public MainWindow() : this(DefaultViewModel()) { }

    private static MainViewModel DefaultViewModel()
    {
        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kanz");
        return new MainViewModel(new Store(dataDir));
    }

    public MainWindow(MainViewModel vm)
    {
        AvaloniaXamlLoader.Load(this);
        Vm = vm;
        DataContext = vm;
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        Theming.Apply(Vm.Theme);
        Opened += (_, _) => { Vm.RunSearch(); SyncSizeButtons(); BuildThemeSwatches(); StartClipboardWatch(); };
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
        if (sender is not ListBox lb) return;
        var items = lb.SelectedItems?.OfType<BookmarkVm>().ToList() ?? new List<BookmarkVm>();
        Vm.SetSelection(items);
        if (items.Count == 1) Vm.Selected = items[0];
        else if (items.Count == 0) Vm.ReaderOpen = false;
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Vm.Selection.Count == 1)
        {
            Vm.Selected = Vm.Selection[0];
            Vm.ReaderOpen = true;
        }
    }

    private void OnCloseReader(object? sender, RoutedEventArgs e) => Vm.ReaderOpen = false;

    private void OnGridView(object? sender, RoutedEventArgs e) => Vm.Layout = "grid";
    private void OnHeadlinesView(object? sender, RoutedEventArgs e) => Vm.Layout = "headlines";

    private async void OnNewCollection(object? sender, RoutedEventArgs e) => await NewCollection(null);
    private async void OnCollectionNewChild(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is CollectionNodeVm node) await NewCollection(node.Id);
    }

    private async Task NewCollection(long? parentId)
    {
        var prompt = new PromptDialog(Strings.Get(Vm.Lang, "new_collection"), Strings.Get(Vm.Lang, "collection_name"));
        var name = await prompt.Ask(this);
        if (!string.IsNullOrWhiteSpace(name)) Vm.CreateCollection(name.Trim(), parentId);
    }

    private async void OnCollectionRename(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not CollectionNodeVm node) return;
        var prompt = new PromptDialog(Strings.Get(Vm.Lang, "rename"), Strings.Get(Vm.Lang, "collection_name"), node.Title);
        var name = await prompt.Ask(this);
        if (!string.IsNullOrWhiteSpace(name)) Vm.RenameCollection(node.Id, name.Trim());
    }

    private void OnCollectionUp(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is CollectionNodeVm node) Vm.MoveCollection(node.Id, -1);
    }

    private void OnCollectionDown(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is CollectionNodeVm node) Vm.MoveCollection(node.Id, 1);
    }

    private async void OnCollectionDelete(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not CollectionNodeVm node) return;
        var ask = new MessageDialog(Strings.Get(Vm.Lang, "delete"),
            $"{node.Title}\n\n{Strings.Get(Vm.Lang, "trash")}");
        await ask.ShowDialog(this);
        Vm.DeleteCollection(node.Id);
    }

    private async void OnCollectionPublish(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not CollectionNodeVm node) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.Get(Vm.Lang, "publish"),
            SuggestedFileName = SafeName(node.Title) + ".html",
            DefaultExtension = "html",
            FileTypeChoices = new[] { new FilePickerFileType("HTML") { Patterns = new[] { "*.html" } } }
        });
        if (file is null) return;
        var path = Vm.PublishCollection(node.Id, file.Path.LocalPath);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { }
    }

    private static string SafeName(string name)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars();
        return new string(name.Select(c => bad.Contains(c) ? '-' : c).ToArray());
    }

    private async void OnTagRename(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not TagVm tag) return;
        var prompt = new PromptDialog(Strings.Get(Vm.Lang, "rename"), Strings.Get(Vm.Lang, "tag_name"), tag.Name);
        var name = await prompt.Ask(this);
        if (!string.IsNullOrWhiteSpace(name)) Vm.RenameTag(tag.Name, name.Trim());
    }

    private void OnTagDelete(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is TagVm tag) Vm.DeleteTag(tag.Name);
    }

    private async void OnEmptyTrash(object? sender, RoutedEventArgs e)
    {
        var ask = new MessageDialog(Strings.Get(Vm.Lang, "empty_trash"), Strings.Get(Vm.Lang, "empty_trash"));
        await ask.ShowDialog(this);
        Vm.EmptyTrash();
    }

    private async void OnBulkMove(object? sender, RoutedEventArgs e)
    {
        var prompt = new PromptDialog(Strings.Get(Vm.Lang, "move"), Strings.Get(Vm.Lang, "collection_name"));
        var name = await prompt.Ask(this);
        if (string.IsNullOrWhiteSpace(name)) return;
        var target = Vm.Collections.FirstOrDefault(c => string.Equals(c.Title, name.Trim(), StringComparison.OrdinalIgnoreCase));
        long? id = target?.Id;
        if (id is null && name.Trim().Length > 0) id = Vm.CreateCollection(name.Trim());
        Vm.BulkMove(id);
    }

    private async void OnBulkTag(object? sender, RoutedEventArgs e)
    {
        var prompt = new PromptDialog(Strings.Get(Vm.Lang, "add_tags"), "a, b");
        var tags = await prompt.Ask(this);
        if (!string.IsNullOrWhiteSpace(tags)) Vm.BulkTag(tags);
    }

    private void OnTypeFilter(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string kind }) Vm.FilterKind = kind;
    }

    private void OnBulkOpen(object? sender, RoutedEventArgs e) => Vm.BulkOpen();
    private void OnBulkDelete(object? sender, RoutedEventArgs e) => Vm.BulkDelete();

    private void OnReaderSmaller(object? sender, RoutedEventArgs e) => Vm.ReaderFont -= 1;
    private void OnReaderBigger(object? sender, RoutedEventArgs e) => Vm.ReaderFont += 1;
    private void OnReaderNight(object? sender, RoutedEventArgs e) => Vm.ReaderNight = !Vm.ReaderNight;
    private void OnColorAmber(object? sender, RoutedEventArgs e) => Vm.HighlightColor = "amber";
    private void OnColorRose(object? sender, RoutedEventArgs e) => Vm.HighlightColor = "rose";
    private void OnColorSky(object? sender, RoutedEventArgs e) => Vm.HighlightColor = "sky";
    private void OnColorGreen(object? sender, RoutedEventArgs e) => Vm.HighlightColor = "green";

    private async void OnAttachFile(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true });
        Vm.AttachFiles(Vm.Selected.Id, files.Select(f => f.Path.LocalPath));
    }

    private async void OnAttachToCard(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not BookmarkVm card) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true });
        Vm.AttachFiles(card.Id, files.Select(f => f.Path.LocalPath));
    }

    private void OnOpenFile(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is long id)
        {
            var f = Vm.ReaderFiles.FirstOrDefault(x => x.Id == id);
            if (f != null) Vm.OpenFile(f);
        }
    }

    private async void OnRefreshPreview(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is BookmarkVm card) await Vm.RefreshPreviewAsync(card.Id);
    }

    private void OnRestoreCard(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is BookmarkVm card) Vm.RestoreBookmark(card.Id);
    }

    private async void OnSetReminder(object? sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not BookmarkVm card) return;
        var prompt = new PromptDialog(Strings.Get(Vm.Lang, "reminder"), "2026-12-06 09:00",
            Vm.ReminderFor(card.Id) is { Length: > 0 } existing ? existing[..Math.Min(16, existing.Length)].Replace('T', ' ') : DateTime.Now.AddDays(1).ToString("yyyy-MM-dd HH:mm"));
        var text = await prompt.Ask(this);
        if (text is null) return;
        if (text.Trim().Length == 0) { Vm.SetReminder(card.Id, null); return; }
        if (DateTime.TryParse(text.Trim(), out var due)) Vm.SetReminder(card.Id, due);
    }
    private void OnSizeSmall(object? sender, RoutedEventArgs e) { Vm.CardSize = "s"; SyncSizeButtons(); }
    private void OnSizeMedium(object? sender, RoutedEventArgs e) { Vm.CardSize = "m"; SyncSizeButtons(); }
    private void OnSizeLarge(object? sender, RoutedEventArgs e) { Vm.CardSize = "l"; SyncSizeButtons(); }

    private void SyncSizeButtons()
    {
        foreach (var (name, size) in new[] { ("SizeS", "s"), ("SizeM", "m"), ("SizeL", "l") })
        {
            var b = this.FindControl<Button>(name);
            if (b is null) continue;
            b.Classes.Set("primary", Vm.CardSize == size);
            b.Classes.Set("ghost", Vm.CardSize != size);
        }
    }
    private void OnListView(object? sender, RoutedEventArgs e) => Vm.Grid = false;

    private void OnSortClick(object? sender, RoutedEventArgs e)
        => Vm.Sort = Vm.Sort == "added" ? "title" : "added";

    private void OnToggleLang(object? sender, RoutedEventArgs e)
        => Vm.Lang = Vm.Lang == "ar" ? "en" : "ar";

    private void BuildThemeSwatches()
    {
        var host = this.FindControl<StackPanel>("ThemeSwatches");
        if (host is null) return;
        host.Children.Clear();
        foreach (var t in Theming.All)
        {
            var dot = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.Parse(t.Bg)),
                BorderBrush = new SolidColorBrush(Color.Parse(t.Accent)),
                BorderThickness = new Thickness(1.5),
            };
            var ring = new Border
            {
                Padding = new Thickness(2), CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1.5),
                BorderBrush = new SolidColorBrush(Vm.Theme == t.Key
                    ? Color.Parse(Theming.Find(Vm.Theme).Accent)
                    : Colors.Transparent),
                Child = dot,
            };
            var btn = new Button { Classes = { "ghost" }, Padding = new Thickness(2), Content = ring };
            ToolTip.SetTip(btn, Vm.Lang == "ar" ? t.Ar : t.En);
            var key = t.Key;
            btn.Click += (_, _) =>
            {
                Vm.Theme = key;
                Theming.Apply(key);
                BuildThemeSwatches();
            };
            host.Children.Add(btn);
        }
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
            "publish" => "html",
            "html" => "html",
            "chrome" => "json",
            "csv" => "csv",
            "txt" => "txt",
            _ => "zip"
        };
        var publishTarget = Vm.CurrentCollectionId ?? Vm.Collections.FirstOrDefault()?.Id ?? 0;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "تصدير",
            SuggestedFileName = (choice == "publish" ? SafeName(Vm.HeaderTitle) : "kanz-bookmarks") + "." + ext,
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
                case "publish":
                    if (publishTarget > 0) Publish.CollectionHtml(Vm.Store, publishTarget, path, Vm.IsArabic);
                    break;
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
                else if (Vm.Selected != null && !path.EndsWith(".url"))
                {
                    // a file dropped while a bookmark is open is attached to it
                    Vm.AttachFiles(Vm.Selected.Id, new[] { path });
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

    private Hotkey? _hotkey;

    private void StartHotkey()
    {
        _hotkey ??= new Hotkey(async () =>
        {
            string? text = null;
            try { text = await Clipboard.GetTextAsync(); } catch { }
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () => await Vm.QuickSaveAsync(text));
        });
        _hotkey.Start();
    }

    private async void OnShortcut(object? sender, KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var search = this.FindControl<TextBox>("SearchBox");

        if (ctrl && e.Key == Key.F) { search?.Focus(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.N) { OnAddClick(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (ctrl && e.Key == Key.E) { OnExportClick(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (e.Key == Key.Escape)
        {
            if (Vm.ReaderOpen) { Vm.ReaderOpen = false; e.Handled = true; }
            else if (Vm.HasMulti) { Vm.SetSelection(Array.Empty<BookmarkVm>()); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Delete && Vm.Selected != null && !Vm.ReaderOpen)
        {
            OnDeleteBookmark(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F2 && Vm.Selected != null) { OnEditBookmark(this, new RoutedEventArgs()); e.Handled = true; }
    }

    protected override void OnClosed(EventArgs e)
    {
        _hotkey?.Dispose();
        base.OnClosed(e);
    }
}
