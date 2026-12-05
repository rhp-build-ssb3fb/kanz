using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Kanz.Core;

public sealed class SaveOutcome
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public bool Fetched { get; set; }
    public bool ImageFromSite { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>Saves a link and everything that makes it useful offline: readable copy, page image, thumbnail.</summary>
public sealed class SavePipeline
{
    private readonly Store _store;
    private readonly PageFetcher _fetcher;
    public SavePipeline(Store store, PageFetcher fetcher)
    {
        _store = store;
        _fetcher = fetcher;
    }

    public async Task<SaveOutcome> SaveAsync(string url, long? collectionId = null, IEnumerable<string>? tags = null,
        string addedVia = "app", CancellationToken ct = default)
    {
        var outcome = new SaveOutcome();
        if (!UrlUtil.TryParse(url, out var uri))
        {
            outcome.Message = "not-a-url";
            return outcome;
        }
        var clean = uri.ToString();
        var existing = _store.FindByNorm(UrlUtil.Normalize(clean));
        if (existing != null)
        {
            outcome.Id = existing.Id;
            outcome.Title = existing.Title;
            outcome.Message = "exists";
            return outcome;
        }

        var b = new Bookmark
        {
            Url = clean,
            Title = UrlUtil.TitleFromUrl(clean),
            CollectionId = collectionId,
            AddedVia = addedVia,
            Tags = (tags ?? Enumerable.Empty<string>()).ToList()
        };
        var id = _store.Save(b, false);
        outcome.Id = id;

        var page = await _fetcher.FetchAsync(clean, ct);
        if (page != null && !string.IsNullOrWhiteSpace(page.Html))
        {
            outcome.Fetched = true;
            var hash = UrlUtil.FileNameFor(b.UrlNorm, "");
            var archivePath = Path.Combine(_store.DataDir, "archive", hash + ".html");
            var textPath = Path.Combine(_store.DataDir, "archive", hash + ".txt");
            try { File.WriteAllText(archivePath, page.Html); } catch { }
            try { File.WriteAllText(textPath, page.Text); } catch { }

            var saved = _store.Get(id);
            if (saved != null)
            {
                saved.Title = string.IsNullOrWhiteSpace(page.Title) ? saved.Title : TextUtil.Clean(page.Title);
                saved.Excerpt = TextUtil.Excerpt(page.Description.Length > 0 ? page.Description : page.Text, 220);
                saved.ArchivePath = archivePath;
                saved.TextPath = textPath;
                saved.PageImages = page.Images.ToList();
                saved.WordCount = TextUtil.WordCount(page.Text);
                saved.ReadMinutes = Math.Max(1, saved.WordCount / 220);
                saved.Kind = GuessKind(clean, page);
                _store.Update(saved);
                outcome.Title = saved.Title;
            }

            var snapPath = Path.Combine(_store.DataDir, "snapshots", hash + ".png");
            try { File.WriteAllBytes(snapPath, Thumbs.PageSnapshot(page.Title, UrlUtil.Domain(clean), clean, page.Text)); } catch { }

            var thumb = await FetchBestImageAsync(page, hash, ct);
            if (thumb != null)
            {
                _store.SetThumb(id, thumb);
                outcome.ImageFromSite = true;
            }
            else
            {
                var ph = Path.Combine(_store.DataDir, "thumbs", hash + ".png");
                try { File.WriteAllBytes(ph, Thumbs.Placeholder(UrlUtil.Domain(clean), page.Title)); } catch { }
                _store.SetThumb(id, ph);
            }
        }
        else
        {
            var hash = UrlUtil.FileNameFor(b.UrlNorm, "");
            var ph = Path.Combine(_store.DataDir, "thumbs", hash + ".png");
            try { File.WriteAllBytes(ph, Thumbs.Placeholder(UrlUtil.Domain(clean), b.Title)); } catch { }
            _store.SetThumb(id, ph);
            outcome.Message = "offline";
        }
        return outcome;
    }

    private static string GuessKind(string url, PageInfo page)
    {
        var u = url.ToLowerInvariant();
        if (u.Contains("youtube.com") || u.Contains("youtu.be") || u.Contains("vimeo")) return "video";
        if (u.EndsWith(".pdf")) return "document";
        if (page.SiteName.Contains("Reddit", StringComparison.OrdinalIgnoreCase)) return "article";
        return page.Text.Length > 1500 ? "article" : "link";
    }

    /// <summary>Image chain: open graph, then the page's own images, then the site icon. Null means a placeholder.</summary>
    public async Task<string?> FetchBestImageAsync(PageInfo page, string hash, CancellationToken ct = default)
    {
        foreach (var candidate in page.Images.Take(6))
        {
            var bytes = await _fetcher.DownloadImageAsync(candidate, ct);
            if (bytes == null) continue;
            var normalized = Thumbs.Normalize(bytes);
            if (normalized == null) continue;
            var path = Path.Combine(_store.DataDir, "thumbs", hash + ".jpg");
            try { File.WriteAllBytes(path, normalized); return path; } catch { }
        }
        if (!string.IsNullOrWhiteSpace(page.Favicon))
        {
            var bytes = await _fetcher.DownloadImageAsync(page.Favicon, ct);
            if (bytes != null)
            {
                var normalized = Thumbs.Normalize(bytes);
                if (normalized != null)
                {
                    var path = Path.Combine(_store.DataDir, "thumbs", hash + "-icon.jpg");
                    try { File.WriteAllBytes(path, normalized); return path; } catch { }
                }
            }
        }
        return null;
    }

    public async Task<bool> RefreshThumbAsync(long bookmarkId, CancellationToken ct = default)
    {
        var b = _store.Get(bookmarkId);
        if (b == null) return false;
        var page = await _fetcher.FetchAsync(b.Url, ct);
        if (page == null) return false;
        var hash = UrlUtil.FileNameFor(b.UrlNorm, "");
        if (page.Images.Count > 0 && b.PageImages.Count == 0)
        {
            b.PageImages = page.Images.ToList();
            _store.Update(b);
        }
        var thumb = await FetchBestImageAsync(page, hash, ct);
        if (thumb != null) { _store.SetThumb(bookmarkId, thumb); return true; }
        return false;
    }
}

public sealed class ThumbProgress
{
    public int Done { get; set; }
    public int Pending { get; set; }
    public int Failed { get; set; }
    public long CurrentId { get; set; }
    public string CurrentTitle { get; set; } = "";
}

/// <summary>Resumable, pausable, rate-limited thumbnail refresh for imported bookmarks.</summary>
public sealed class ThumbWorker : IDisposable
{
    private readonly Store _store;
    private readonly SavePipeline _pipeline;
    private readonly PageFetcher _fetcher;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private readonly SemaphoreSlim _pauseGate = new(1, 1);

    public int Concurrency { get; set; } = 4;
    public bool IsRunning => _loop is { IsCompleted: false };
    public bool IsPaused { get; private set; }
    public ThumbProgress Progress { get; private set; } = new();
    public event Action<ThumbProgress>? Changed;

    public ThumbWorker(Store store, PageFetcher fetcher)
    {
        _store = store;
        _fetcher = fetcher;
        _pipeline = new SavePipeline(store, fetcher);
    }

    public void Start()
    {
        if (IsRunning) return;
        _cts = new CancellationTokenSource();
        IsPaused = false;
        var token = _cts.Token;
        _loop = Task.Run(() => LoopAsync(token), token);
    }

    public void Pause() { IsPaused = true; Raise(); }
    public void Resume() { IsPaused = false; Raise(); }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
    }

    private void Raise()
    {
        var (pending, done, failed) = _store.ThumbJobStats();
        Progress.Pending = pending;
        Progress.Done = done;
        Progress.Failed = failed;
        Changed?.Invoke(Progress);
    }

    private async Task LoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (IsPaused) { await Task.Delay(400, token); continue; }
                var batch = _store.NextThumbJobs(Concurrency * 2);
                if (batch.Count == 0) break;

                using var gate = new SemaphoreSlim(Concurrency, Concurrency);
                var tasks = new List<Task>();
                foreach (var id in batch)
                {
                    if (token.IsCancellationRequested) break;
                    await gate.WaitAsync(token);
                    tasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            if (IsPaused) return;
                            var b = _store.Get(id);
                            if (b == null) { _store.SetThumbJobState(id, "skipped"); return; }
                            Progress.CurrentId = id;
                            Progress.CurrentTitle = b.Title;
                            bool ok = false;
                            try { ok = await _pipeline.RefreshThumbAsync(id, token); } catch { ok = false; }
                            _store.SetThumbJobState(id, ok ? "done" : "failed");
                        }
                        finally
                        {
                            gate.Release();
                            Raise();
                        }
                    }, token));
                    await Task.Delay(180, token);
                }
                await Task.WhenAll(tasks);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }
        finally { Raise(); }
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
    }
}

public sealed class LinkCheckWorker
{
    private readonly Store _store;
    private readonly PageFetcher _fetcher;
    public event Action<int, int>? Progress;
    public bool IsRunning { get; private set; }

    public LinkCheckWorker(Store store, PageFetcher fetcher)
    {
        _store = store;
        _fetcher = fetcher;
    }

    public async Task RunAsync(int limit = 200, CancellationToken ct = default)
    {
        if (IsRunning) return;
        IsRunning = true;
        try
        {
            var items = _store.Search(new SearchRequest { Scope = "all", Limit = limit }, out _);
            int i = 0;
            foreach (var b in items)
            {
                if (ct.IsCancellationRequested) break;
                var (status, _) = await _fetcher.ProbeAsync(b.Url, ct);
                var fresh = _store.Get(b.Id);
                if (fresh != null)
                {
                    fresh.Broken = status is 404 or 410 or >= 500;
                    fresh.LastChecked = TextUtil.Iso(DateTime.UtcNow);
                    _store.Update(fresh);
                }
                i++;
                Progress?.Invoke(i, items.Count);
                await Task.Delay(120, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally { IsRunning = false; }
    }
}
