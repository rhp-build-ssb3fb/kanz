using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using Kanz.Core;

namespace Kanz.UI;

public partial class MainViewModel
{
    // ---------------- collections ----------------

    public long CreateCollection(string title, long? parentId = null)
    {
        var id = Store.AddCollection(title, parentId);
        RefreshNav();
        Status = Strings.Get(_lang, "saved_ok");
        return id;
    }

    public void RenameCollection(long id, string title)
    {
        Store.RenameCollection(id, title);
        RefreshNav();
        RunSearch();
    }

    public void DeleteCollection(long id)
    {
        var trashed = Store.DeleteCollection(id);
        if (_collectionId == id) { _collectionId = null; _scope = "all"; HeaderTitle = Strings.Get(_lang, "collections"); }
        RefreshNav();
        RunSearch();
        Status = trashed > 0 ? $"{trashed} → {Strings.Get(_lang, "trash")}" : Strings.Get(_lang, "saved_ok");
    }

    public void MoveCollection(long id, int delta)
    {
        Store.ReorderCollection(id, delta);
        RefreshNav();
    }

    public void NestCollection(long id, long? parentId)
    {
        Store.MoveCollection(id, parentId);
        RefreshNav();
    }

    public string PublishCollection(long collectionId, string filePath)
    {
        var path = Publish.CollectionHtml(Store, collectionId, filePath, IsArabic);
        Status = $"{Strings.Get(_lang, "publish_ok")}: {Path.GetFileName(path)}";
        return path;
    }

    // ---------------- tags ----------------

    public void RenameTag(string from, string to)
    {
        var moved = Store.RenameTag(from, to);
        RefreshNav();
        RunSearch();
        Status = $"{moved} · {to}";
    }

    public void DeleteTag(string name)
    {
        var n = Store.DeleteTag(name);
        if (_tag == name) { _tag = null; _scope = "all"; HeaderTitle = Strings.Get(_lang, "collections"); }
        RefreshNav();
        RunSearch();
        Status = $"{n} · {name}";
    }

    // ---------------- trash and reminders ----------------

    public void RestoreBookmark(long id)
    {
        Store.Restore(id);
        RefreshNav();
        RunSearch();
        Status = Strings.Get(_lang, "restore");
    }

    public int EmptyTrash()
    {
        var n = Store.EmptyTrash();
        RefreshNav();
        RunSearch();
        Status = $"{n} · {Strings.Get(_lang, "empty_trash")}";
        return n;
    }

    public void SetReminder(long bookmarkId, DateTime? due)
    {
        Store.SetReminder(bookmarkId, due is null ? null : TextUtil.Iso(due.Value));
        RefreshDue();
    }

    public string ReminderFor(long bookmarkId) => Store.ReminderFor(bookmarkId);

    // ---------------- files ----------------

    public int AttachFiles(long bookmarkId, IEnumerable<string> paths)
    {
        int n = 0;
        foreach (var p in paths)
        {
            try { if (File.Exists(p)) { Store.AddFile(bookmarkId, p); n++; } }
            catch { }
        }
        if (n > 0) { LoadReader(); Status = $"{n} · {Strings.Get(_lang, "files")}"; }
        return n;
    }

    public void OpenFile(FileRow f)
    {
        try
        {
            Process.Start(new ProcessStartInfo(f.Path) { UseShellExecute = true });
        }
        catch { Status = f.Name; }
    }

    // ---------------- bulk actions ----------------

    public void BulkMove(long? collectionId)
    {
        foreach (var item in Selection.ToList())
        {
            var m = Store.Get(item.Id);
            if (m == null) continue;
            m.CollectionId = collectionId;
            Store.Update(m);
        }
        var n = Selection.Count;
        SetSelection(Array.Empty<BookmarkVm>());
        RefreshNav();
        RunSearch();
        Status = $"{n} · {Strings.Get(_lang, "move")}";
    }

    public void BulkTag(string tags)
    {
        var add = TextUtil.SplitTags(tags);
        foreach (var item in Selection.ToList())
        {
            var m = Store.Get(item.Id);
            if (m == null) continue;
            m.Tags = m.Tags.Concat(add).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Store.Update(m);
        }
        var n = Selection.Count;
        SetSelection(Array.Empty<BookmarkVm>());
        RefreshNav();
        RunSearch();
        Status = $"{n} · {Strings.Get(_lang, "add_tags")}";
    }

    public void BulkDelete()
    {
        foreach (var item in Selection.ToList()) Store.SetStatus(item.Id, "trash");
        var n = Selection.Count;
        SetSelection(Array.Empty<BookmarkVm>());
        RefreshNav();
        RunSearch();
        Status = $"{n} → {Strings.Get(_lang, "trash")}";
    }

    public void BulkOpen()
    {
        var n = 0;
        foreach (var item in Selection.ToList())
        {
            try { Process.Start(new ProcessStartInfo(item.Model.Url) { UseShellExecute = true }); n++; }
            catch { }
        }
        Status = $"{n} · {Strings.Get(_lang, "open_all")}";
    }

    // ---------------- preview refresh ----------------

    public async Task RefreshPreviewAsync(long bookmarkId)
    {
        var m = Store.Get(bookmarkId);
        if (m == null) return;
        Busy = true;
        Status = Strings.Get(_lang, "refresh");
        try
        {
            var page = await Fetcher.FetchAsync(m.Url);
            if (page != null)
            {
                if (!string.IsNullOrWhiteSpace(page.Title)) m.Title = page.Title;
                if (!string.IsNullOrWhiteSpace(page.Description)) m.Excerpt = page.Description;
                if (!string.IsNullOrWhiteSpace(page.Text))
                {
                    var textPath = Path.Combine(Store.DataDir, "archive", m.Id + ".txt");
                    File.WriteAllText(textPath, page.Text);
                    m.TextPath = textPath;
                    m.WordCount = TextUtil.WordCount(page.Text);
                    m.ReadMinutes = Math.Max(1, m.WordCount / 220);
                }
                Store.Update(m);
                var bytes = Kanz.Core.Thumbs.PageSnapshot(m.Title, UrlUtil.DisplayDomain(m.Url), m.Url, page.Text);
                var path = Path.Combine(Store.DataDir, "thumbs", m.Id + "-snap.png");
                File.WriteAllBytes(path, bytes);
                m.ThumbPath = path;
                Store.SetThumb(m.Id, path);
            }
        }
        catch { }
        finally
        {
            Busy = false;
            RunSearch();
            Status = Strings.Get(_lang, "saved_ok");
        }
    }

    // ---------------- quick save from the hotkey ----------------

    public Task QuickSaveAsync(string? clipboardText)
    {
        var url = (clipboardText ?? "").Trim();
        if (!UrlUtil.IsLikelyUrl(url)) return Task.CompletedTask;
        return SaveUrlAsync(url);
    }
}
