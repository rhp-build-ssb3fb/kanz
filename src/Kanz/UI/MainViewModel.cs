using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Kanz.Core;

namespace Kanz.UI;

public class Vm : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class BookmarkVm : Vm
{
    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private static readonly object Gate = new();

    public Bookmark Model { get; }
    public long Id => Model.Id;
    public string Title => string.IsNullOrWhiteSpace(Model.Title) ? Model.Url : Model.Title;
    public string Domain => UrlUtil.DisplayDomain(Model.Url);

    /// <summary>Domain fitted to the card's inner width: only ellipsised when it does not fit (plain dots, since the trimming glyph renders as a box in some fonts).</summary>
    public string DomainShort
    {
        get
        {
            var d = UrlUtil.DisplayDomain(Model.Url);
            if (d.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) d = d[4..];
            return TextUtil.Fit(d, CardW - 28, 12.5);
        }
    }
    public string DomainList => TextUtil.Fit(UrlUtil.DisplayDomain(Model.Url), 170, 12.5);
    /// <summary>Title wrapped to the card's inner width for the card's line count; no glyph-level trimming.</summary>
    public string TitleFitted => TextUtil.WrapFit(Title, CardW - 28, TitleFont, TitleLines);
    public string Excerpt => Model.Excerpt;
    /// <summary>One-line snippet trimmed on a word boundary with an ellipsis, so the row never clips mid-glyph.</summary>
    public string ExcerptLine => TextUtil.Excerpt(Model.Excerpt, 78);
    public string TagsText => Model.Tags.Count == 0 ? "" : string.Join("  ·  ", Model.Tags.Take(4));
    public bool HasTags => Model.Tags.Count > 0;
    public bool ShowTags { get; set; } = true;
    public bool ShowTagsNow => ShowTags && HasTags;
    // card metrics, filled in by MainViewModel for the current card size
    private double _cardW = 248;
    public double CardW
    {
        get => _cardW;
        set { _cardW = value; Raise(nameof(CardW)); Raise(nameof(DomainShort)); Raise(nameof(TitleFitted)); }
    }
    public double CardH { get; set; } = 250;
    public double ThumbH { get; set; } = 126;
    private int _titleLines = 2;
    public int TitleLines
    {
        get => _titleLines;
        set { _titleLines = value; Raise(nameof(TitleLines)); Raise(nameof(TitleFitted)); }
    }
    private double _titleFont = 13.5;
    public double TitleFont
    {
        get => _titleFont;
        set { _titleFont = value; Raise(nameof(TitleFont)); Raise(nameof(TitleFitted)); }
    }
    public double ListRowH { get; set; } = 74;
    public double ListThumbW { get; set; } = 92;
    public double ListThumbH { get; set; } = 54;
    public bool IsBroken => Model.Broken;
    public bool HasHighlights => Model.HighlightCount > 0;
    public string HighlightsLabel => Model.HighlightCount > 0 ? Model.HighlightCount.ToString() : "";
    public string Age => Relative(Model.CreatedAt);
    public Bitmap? Thumb => Load(Model.ThumbPath);
    public bool IsFavorite => Model.Favorite;
    public bool HasNote => !string.IsNullOrWhiteSpace(Model.Note);
    public string ReadMinutesText => Model.ReadMinutes > 0 ? Model.ReadMinutes + " د" : "";
    public void SetNote(string note) { Model.Note = note; Raise(nameof(HasNote)); }
    public void BumpHighlights() { Model.HighlightCount++; Raise(nameof(HasHighlights)); Raise(nameof(HighlightsLabel)); }

    public BookmarkVm(Bookmark model) => Model = model;

    public void RefreshThumb() => Raise(nameof(Thumb));

    public static Bitmap? Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        lock (Gate)
        {
            if (Cache.TryGetValue(path, out var cached)) return cached;
            try
            {
                using var fs = File.OpenRead(path);
                var bmp = new Bitmap(fs);
                Cache[path] = bmp;
                return bmp;
            }
            catch { Cache[path] = null; return null; }
        }
    }

    public static void ClearCache()
    {
        lock (Gate) Cache.Clear();
    }

    public static string Relative(string iso)
    {
        var dt = TextUtil.ParseIso(iso);
        if (dt.Year < 2000) return "";
        var span = DateTime.UtcNow - dt;
        if (span.TotalMinutes < 2) return "الآن";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} د";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} س";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays} يوم";
        if (span.TotalDays < 365) return $"{(int)(span.TotalDays / 30)} شهر";
        return $"{(int)(span.TotalDays / 365)} سنة";
    }
}

public sealed class CollectionNodeVm
{
    public Collection Model { get; }
    public long Id => Model.Id;
    public string Title => Model.Title;
    public int Count => Model.Count;
    public int Depth => Model.Depth;
    public bool HasChildren => Model.Children.Count > 0;
    public Avalonia.Thickness Pad => new Avalonia.Thickness(8 + Model.Depth * 14, 6, 10, 6);
    public CollectionNodeVm(Collection c) => Model = c;
}

public sealed class HighlightVm
{
    public Highlight Model { get; }
    public long Id => Model.Id;
    public string Text => Model.Text;
    public string Note => Model.Note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Model.Note);
    public HighlightVm(Highlight h) => Model = h;
}

public sealed class TagVm
{
    public string Name { get; }
    public int Count { get; }
    public string Label => "#" + Name;
    public TagVm(string name, int count) { Name = name; Count = count; }
}

public sealed partial class MainViewModel : Vm
{
    public Store Store { get; }
    public PageFetcher Fetcher { get; }
    public SavePipeline Pipeline { get; }
    public ThumbWorker Thumbs { get; }

    public ObservableCollection<CollectionNodeVm> Collections { get; } = new();
    public ObservableCollection<TagVm> Tags { get; } = new();
    public ObservableCollection<BookmarkVm> Items { get; } = new();
    public ObservableCollection<SavedSearch> SavedSearches { get; } = new();

    private string _searchText = "";
    private string _scope = "all";
    private long? _collectionId;
    private string? _tag;
    private string _sort = "added";
    private string _layout = "grid";
    private double _readerFont = 15;
    private bool _readerNight;
    private string _hlColor = "amber";
    private string _filterKind = "";
    private bool _noTags;
    private string _lang = "ar";
    private int _total;
    private string _status = "";
    private string _headerTitle = "كل الروابط";
    private long _lastQueryMs;
    private BookmarkVm? _selected;
    private bool _readerOpen;
    private bool _busy;
    private string _thumbStatus = "";
    private bool _thumbRunning;
    private bool _thumbPaused;

    public string SearchText { get => _searchText; set { if (Set(ref _searchText, value)) DebouncedSearch(); } }
    public string Sort { get => _sort; set { if (Set(ref _sort, value)) { Raise(nameof(SortLabel)); RunSearch(); } } }
    public string SortLabel => Strings.Get(_lang, _sort == "title" ? "sort_title" : "sort_added");
    public bool Grid
    {
        get => _layout == "grid";
        set => Layout = value ? "grid" : "list";
    }

    public string Layout
    {
        get => _layout;
        set
        {
            if (!Set(ref _layout, value)) return;
            Raise(nameof(IsGrid)); Raise(nameof(IsList)); Raise(nameof(IsHeadlines)); Raise(nameof(Grid));
            Store.SetSetting("layout", value);
        }
    }

    public bool IsGrid => _layout == "grid";
    public bool IsList => _layout == "list";
    public bool IsHeadlines => _layout == "headlines";

    // ---- multi-select (list view) ----
    public ObservableCollection<BookmarkVm> Selection { get; } = new();
    public bool HasMulti => Selection.Count > 1;
    public string SelectionText => Selection.Count == 0 ? "" : $"{Selection.Count} {Strings.Get(_lang, "selected_n")}";

    public void SetSelection(IEnumerable<BookmarkVm> items)
    {
        Selection.Clear();
        foreach (var i in items) Selection.Add(i);
        Raise(nameof(HasMulti)); Raise(nameof(SelectionText));
    }

    // ---- reader comfort ----
    public double ReaderFont
    {
        get => _readerFont;
        set
        {
            var v = Math.Clamp(Math.Round(value, 0), 12, 26);
            if (!Set(ref _readerFont, v)) return;
            Store.SetSetting("reader_font", v.ToString("0"));
            Raise(nameof(ReaderLineHeight));
        }
    }

    public bool ReaderNight
    {
        get => _readerNight;
        set { if (Set(ref _readerNight, value)) Store.SetSetting("reader_night", value ? "1" : "0"); }
    }

    public string HighlightColor
    {
        get => _hlColor;
        set { if (Set(ref _hlColor, value)) { Raise(nameof(IsAmber)); Raise(nameof(IsRose)); Raise(nameof(IsSky)); Raise(nameof(IsGreen)); } }
    }
    public bool IsAmber => _hlColor == "amber";
    public bool IsRose => _hlColor == "rose";
    public bool IsSky => _hlColor == "sky";
    public bool IsGreen => _hlColor == "green";

    // ---- filters ----
    public string FilterKind
    {
        get => _filterKind;
        set { if (Set(ref _filterKind, value)) RunSearch(); }
    }
    public bool NoTagsFilter
    {
        get => _noTags;
        set { if (Set(ref _noTags, value)) RunSearch(); }
    }

    public int DueCount { get => _dueCount; set { if (Set(ref _dueCount, value)) Raise(nameof(DueText)); } }
    private int _dueCount;
    public string DueText => _dueCount > 0 ? _dueCount.ToString() : "";
    public void RefreshDue() => DueCount = Store.DueReminderCount(DateTime.UtcNow);

    // ---- card size (small / medium / large), remembered between runs
    private string _cardSize = "m";
    public string CardSize
    {
        get => _cardSize;
        set
        {
            if (!Set(ref _cardSize, value)) return;
            Store.SetSetting("card_size", value);
            Raise(nameof(CardWidth)); Raise(nameof(CardHeight)); Raise(nameof(CardThumbHeight));
            Raise(nameof(CardTitleLines)); Raise(nameof(ShowCardTags));
            Raise(nameof(ListRowHeight)); Raise(nameof(ListThumbWidth)); Raise(nameof(ListThumbHeight));
            Raise(nameof(IsSmallCard)); Raise(nameof(IsMediumCard)); Raise(nameof(IsLargeCard));
            RunSearch();
        }
    }
    public bool IsSmallCard => _cardSize == "s";
    public bool IsMediumCard => _cardSize == "m";
    public bool IsLargeCard => _cardSize == "l";
    // small fits five across at 1240px, medium three, large two
    public double CardWidth => _cardSize switch { "s" => 164, "l" => 400, _ => 248 };
    public double CardHeight => _cardSize switch { "s" => 186, "l" => 400, _ => 250 };
    public double CardThumbHeight => _cardSize switch { "s" => 96, "l" => 232, _ => 126 };
    public int CardTitleLines => _cardSize == "l" ? 3 : 2;
    public double CardTitleFont => _cardSize switch { "s" => 12.5, "l" => 15, _ => 13.5 };
    public bool ShowCardTags => _cardSize != "s";
    public double ListRowHeight => _cardSize switch { "s" => 52, "l" => 104, _ => 74 };
    public double ListThumbWidth => _cardSize switch { "s" => 64, "l" => 128, _ => 92 };
    public double ListThumbHeight => _cardSize switch { "s" => 38, "l" => 76, _ => 54 };
    public string Lang
    {
        get => _lang;
        set
        {
            if (!Set(ref _lang, value)) return;
            Raise(nameof(IsArabic)); Raise(nameof(IsEnglish)); Raise(nameof(SortLabel));
            if (_collectionId == null && _tag == null) HeaderTitle = Strings.Get(value, _scope);
            Status = $"{_total} {Strings.Get(value, _scope == "all" ? "items" : "results")} · {LastQueryMs} ms";
        }
    }
    public bool IsArabic => _lang == "ar";
    public bool IsEnglish => _lang == "en";
    private string _theme = "dark";
    public string Theme
    {
        get => _theme;
        set { if (!Set(ref _theme, value)) return; Store.SetSetting("theme", value); }
    }
    public int Total { get => _total; set { if (Set(ref _total, value)) Raise(nameof(TotalText)); } }
    public string TotalText => $"{_total}";
    public string HeaderTitle { get => _headerTitle; set => Set(ref _headerTitle, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string ThumbStatus { get => _thumbStatus; set => Set(ref _thumbStatus, value); }
    public bool ThumbRunning { get => _thumbRunning; set => Set(ref _thumbRunning, value); }
    public bool ThumbPaused { get => _thumbPaused; set => Set(ref _thumbPaused, value); }
    public bool Busy { get => _busy; set => Set(ref _busy, value); }
    public long LastQueryMs { get => _lastQueryMs; set { if (Set(ref _lastQueryMs, value)) Raise(nameof(QueryBadge)); } }
    public string QueryBadge => $"{_lastQueryMs} ms";
    public BookmarkVm? Selected { get => _selected; set { if (Set(ref _selected, value)) { Raise(nameof(HasSelection)); LoadReader(); } } }
    public bool HasSelection => _selected != null;
    public bool ReaderOpen { get => _readerOpen; set => Set(ref _readerOpen, value); }

    public ObservableCollection<HighlightVm> ReaderHighlights { get; } = new();
    private string _readerBody = "";
    private string _readerNote = "";
    private string _newHighlight = "";
    public string ReaderBody { get => _readerBody; set => Set(ref _readerBody, value); }
    public string ReaderNote { get => _readerNote; set => Set(ref _readerNote, value); }
    public string NewHighlightText { get => _newHighlight; set => Set(ref _newHighlight, value); }
    public bool ReaderHasHighlights => ReaderHighlights.Count > 0;
    public ObservableCollection<FileRow> ReaderFiles { get; } = new();
    public bool ReaderHasFiles => ReaderFiles.Count > 0;
    public double ReaderLineHeight => Math.Round(ReaderFont * 1.72, 1);
    public Avalonia.Controls.Control NotePreview => MarkdownView.Build(_selected?.Model.Note, 12.5, IsArabic);
    public bool ShowNotePreview
    {
        get
        {
            var n = _selected?.Model.Note ?? "";
            return n.Contains("**") || n.Contains("](") || n.Contains("`") || n.Contains("\n- ");
        }
    }
    public bool ReaderNoHighlights => ReaderHighlights.Count == 0;

    public void LoadReader()
    {
        ReaderHighlights.Clear();
        ReaderNote = _selected?.Model.Note ?? "";
        ReaderBody = "";
        if (_selected == null) { Raise(nameof(ReaderHasHighlights)); Raise(nameof(ReaderNoHighlights)); return; }
        foreach (var h in Store.Highlights(_selected.Id)) ReaderHighlights.Add(new HighlightVm(h));
        ReaderFiles.Clear();
        foreach (var f in Store.Files(_selected.Id)) ReaderFiles.Add(f);
        Raise(nameof(ReaderHasFiles));
        var m = _selected.Model;
        if (!string.IsNullOrWhiteSpace(m.TextPath) && File.Exists(m.TextPath))
        {
            try { ReaderBody = File.ReadAllText(m.TextPath); } catch { ReaderBody = m.Excerpt; }
        }
        if (string.IsNullOrWhiteSpace(ReaderBody)) ReaderBody = m.Excerpt;
        Raise(nameof(ReaderHasHighlights)); Raise(nameof(ReaderNoHighlights)); Raise(nameof(NotePreview)); Raise(nameof(ShowNotePreview));
    }

    public void AddHighlightFromBox()
    {
        if (_selected == null || string.IsNullOrWhiteSpace(NewHighlightText)) return;
        Store.AddHighlight(_selected.Id, NewHighlightText.Trim(), "", _hlColor);
        NewHighlightText = "";
        _selected.BumpHighlights();
        LoadReader();
        Status = Strings.Get(_lang, "saved_ok");
    }

    public void RemoveHighlight(long id)
    {
        Store.DeleteHighlight(id);
        if (_selected != null && _selected.Model.HighlightCount > 0) { _selected.Model.HighlightCount--; _selected.BumpHighlights(); }
        LoadReader();
    }

    public void SaveReaderNote()
    {
        if (_selected == null) return;
        var m = Store.Get(_selected.Id);
        if (m == null) return;
        m.Note = ReaderNote;
        Store.Update(m);
        _selected.SetNote(ReaderNote);
        Raise(nameof(NotePreview)); Raise(nameof(ShowNotePreview));
        Status = Strings.Get(_lang, "saved_ok");
    }

    public MainViewModel(Store store)
    {
        Store = store;
        _theme = Store.GetSetting("theme", "dark");
        if (Theming.All.All(t => t.Key != _theme)) _theme = "dark";
        _cardSize = Store.GetSetting("card_size", "m");
        if (_cardSize is not ("s" or "m" or "l")) _cardSize = "m";
        _layout = Store.GetSetting("layout", "grid");
        if (_layout is not ("grid" or "list" or "headlines")) _layout = "grid";
        double.TryParse(Store.GetSetting("reader_font", "15"), out _readerFont);
        if (_readerFont < 12 || _readerFont > 26) _readerFont = 15;
        _readerNight = Store.GetSetting("reader_night", "0") == "1";
        Fetcher = new PageFetcher();
        Pipeline = new SavePipeline(store, Fetcher);
        Thumbs = new ThumbWorker(store, Fetcher);
        Thumbs.Changed += p =>
        {
            ThumbRunning = Thumbs.IsRunning;
            ThumbPaused = Thumbs.IsPaused;
            ThumbStatus = p.Pending > 0
                ? $"{p.Done} / {p.Done + p.Pending}"
                : (p.Failed > 0 ? $"تم، فشل {p.Failed}" : "تم");
            Raise(nameof(ThumbStatus));
        };
        RefreshNav();
        RunSearch();
    }

    public void RefreshNav()
    {
        Collections.Clear();
        foreach (var c in Flatten(Store.CollectionTree())) Collections.Add(new CollectionNodeVm(c));
        Tags.Clear();
        foreach (var t in Store.Tags().Take(18)) Tags.Add(new TagVm(t.Name, t.Count));
        SavedSearches.Clear();
        foreach (var s in Store.SavedSearches()) SavedSearches.Add(s);
        RefreshDue();
    }

    private static IEnumerable<Collection> Flatten(IEnumerable<Collection> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            foreach (var k in Flatten(n.Children)) yield return k;
        }
    }

    private CancellationTokenSource? _debounce;

    private void DebouncedSearch()
    {
        _debounce?.Cancel();
        _debounce = new CancellationTokenSource();
        var token = _debounce.Token;
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(70, token);
                if (!token.IsCancellationRequested)
                    Avalonia.Threading.Dispatcher.UIThread.Post(RunSearch);
            }
            catch (TaskCanceledException) { }
        });
    }

    public void SetScope(string scope, string title)
    {
        _scope = scope;
        _collectionId = null;
        _tag = null;
        HeaderTitle = string.IsNullOrEmpty(title) ? Strings.Get(_lang, scope) : title;
        RunSearch();
    }

    public long? CurrentCollectionId => _collectionId;

    public void SetCollection(long id, string title)
    {
        _scope = "all";
        _collectionId = id;
        _tag = null;
        HeaderTitle = title;
        RunSearch();
    }

    public void SetTag(string tag)
    {
        _scope = "all";
        _collectionId = null;
        _tag = tag;
        HeaderTitle = "#" + tag;
        RunSearch();
    }

    public void RunSearch()
    {
        var sw = Stopwatch.StartNew();
        var req = new SearchRequest
        {
            Text = _searchText,
            Scope = _scope,
            CollectionId = _collectionId,
            Tag = _tag,
            Sort = _sort,
            Limit = 400,
            Kind = _filterKind,
            NoTags = _noTags
        };
        var list = Store.Search(req, out var total);
        sw.Stop();
        Items.Clear();
        foreach (var b in list)
            Items.Add(new BookmarkVm(b)
            {
                ShowTags = ShowCardTags, CardW = CardWidth, CardH = CardHeight, ThumbH = CardThumbHeight,
                TitleLines = CardTitleLines, TitleFont = CardTitleFont,
                ListRowH = ListRowHeight, ListThumbW = ListThumbWidth, ListThumbH = ListThumbHeight,
            });
        Total = total;
        LastQueryMs = sw.ElapsedMilliseconds;
        Status = $"{total} {Strings.Get(_lang, _scope == "all" && _collectionId == null && _tag == null ? "items" : "results")} · {LastQueryMs} ms";
    }

    public async Task<SaveOutcome> SaveUrlAsync(string url, long? coll = null)
    {
        Busy = true;
        try
        {
            var outcome = await Pipeline.SaveAsync(url, coll, null, "app");
            RefreshNav();
            RunSearch();
            return outcome;
        }
        finally { Busy = false; }
    }

    public void EnqueueThumbs(IEnumerable<long> ids)
    {
        Store.EnqueueThumbJobs(ids);
        Thumbs.Start();
        ThumbRunning = true;
    }

    public void TogglePauseThumbs()
    {
        if (Thumbs.IsPaused) Thumbs.Resume(); else Thumbs.Pause();
        ThumbPaused = Thumbs.IsPaused;
    }
}
