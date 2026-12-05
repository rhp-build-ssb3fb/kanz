using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Kanz.Core;

public sealed partial class Store : IDisposable
{
    private readonly SqliteConnection _db;
    public string DataDir { get; }
    public string DbPath { get; }

    public Store(string dataDir, string? dbFile = null)
    {
        DataDir = dataDir;
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(Path.Combine(dataDir, "archive"));
        Directory.CreateDirectory(Path.Combine(dataDir, "thumbs"));
        Directory.CreateDirectory(Path.Combine(dataDir, "snapshots"));
        DbPath = dbFile ?? Path.Combine(dataDir, "kanz.db");
        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; PRAGMA temp_store=MEMORY; PRAGMA cache_size=-64000;");
        EnsureSchema();
    }

    private void Exec(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private SqliteCommand Cmd(string sql, params (string, object?)[] args)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return cmd;
    }

    private void EnsureSchema()
    {
        Exec("""
        CREATE TABLE IF NOT EXISTS collections(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          parent_id INTEGER NULL REFERENCES collections(id) ON DELETE CASCADE,
          title TEXT NOT NULL,
          icon TEXT NOT NULL DEFAULT '',
          sort INTEGER NOT NULL DEFAULT 0,
          created_at TEXT NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS bookmarks(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          url TEXT NOT NULL,
          url_norm TEXT NOT NULL,
          title TEXT NOT NULL DEFAULT '',
          excerpt TEXT NOT NULL DEFAULT '',
          note TEXT NOT NULL DEFAULT '',
          collection_id INTEGER NULL REFERENCES collections(id) ON DELETE SET NULL,
          favorite INTEGER NOT NULL DEFAULT 0,
          created_at TEXT NOT NULL DEFAULT '',
          updated_at TEXT NOT NULL DEFAULT '',
          added_via TEXT NOT NULL DEFAULT 'app',
          thumb_path TEXT NOT NULL DEFAULT '',
          archive_path TEXT NOT NULL DEFAULT '',
          text_path TEXT NOT NULL DEFAULT '',
          image_path TEXT NOT NULL DEFAULT '',
          kind TEXT NOT NULL DEFAULT 'link',
          word_count INTEGER NOT NULL DEFAULT 0,
          read_minutes INTEGER NOT NULL DEFAULT 0,
          broken INTEGER NOT NULL DEFAULT 0,
          last_checked TEXT NOT NULL DEFAULT '',
          status TEXT NOT NULL DEFAULT 'ok',
          source TEXT NOT NULL DEFAULT '',
          manual_sort INTEGER NOT NULL DEFAULT 0,
          page_images TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_bm_coll ON bookmarks(collection_id);
        CREATE INDEX IF NOT EXISTS ix_bm_created ON bookmarks(created_at DESC);
        CREATE INDEX IF NOT EXISTS ix_bm_status ON bookmarks(status);
        CREATE TABLE IF NOT EXISTS tags(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          name TEXT NOT NULL UNIQUE,
          norm TEXT NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS bookmark_tags(
          bookmark_id INTEGER NOT NULL REFERENCES bookmarks(id) ON DELETE CASCADE,
          tag_id INTEGER NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
          PRIMARY KEY(bookmark_id, tag_id)
        );
        CREATE INDEX IF NOT EXISTS ix_bookmarks_norm ON bookmarks(url_norm);
        CREATE TABLE IF NOT EXISTS highlights(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          bookmark_id INTEGER NOT NULL REFERENCES bookmarks(id) ON DELETE CASCADE,
          text TEXT NOT NULL,
          note TEXT NOT NULL DEFAULT '',
          color TEXT NOT NULL DEFAULT 'amber',
          created_at TEXT NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS saved_searches(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          name TEXT NOT NULL,
          query TEXT NOT NULL,
          sort INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS thumb_jobs(
          bookmark_id INTEGER PRIMARY KEY,
          state TEXT NOT NULL DEFAULT 'pending',
          attempts INTEGER NOT NULL DEFAULT 0,
          updated_at TEXT NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL DEFAULT '');
        CREATE VIRTUAL TABLE IF NOT EXISTS fts USING fts5(
          bookmark_id UNINDEXED, title, excerpt, note, url, tags, body,
          tokenize='unicode61 remove_diacritics 2');
        """);
        Exec("""
        CREATE TABLE IF NOT EXISTS reminders(
          bookmark_id INTEGER PRIMARY KEY REFERENCES bookmarks(id) ON DELETE CASCADE,
          due_at TEXT NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS bookmark_files(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          bookmark_id INTEGER NOT NULL REFERENCES bookmarks(id) ON DELETE CASCADE,
          name TEXT NOT NULL,
          path TEXT NOT NULL,
          size INTEGER NOT NULL DEFAULT 0,
          added_at TEXT NOT NULL DEFAULT ''
        );
        """);
        TryAddColumn("bookmarks", "page_images", "TEXT NOT NULL DEFAULT ''");
    }

    private void TryAddColumn(string table, string column, string decl)
    {
        try
        {
            using var cmd = Cmd($"ALTER TABLE {table} ADD COLUMN {column} {decl}");
            cmd.ExecuteNonQuery();
        }
        catch { /* already exists */ }
    }

    // ---------------- collections ----------------

    public long AddCollection(string title, long? parentId = null, string icon = "")
    {
        using var cmd = Cmd(
            "INSERT INTO collections(parent_id,title,icon,sort,created_at) VALUES($p,$t,$i,(SELECT COALESCE(MAX(sort),0)+1 FROM collections),$c); SELECT last_insert_rowid();",
            ("$p", parentId), ("$t", title.Trim()), ("$i", icon), ("$c", TextUtil.Iso(DateTime.UtcNow)));
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    public long EnsureCollectionPath(IEnumerable<string> parts)
    {
        long? parent = null;
        foreach (var raw in parts)
        {
            var part = TextUtil.Clean(raw);
            if (part.Length == 0) continue;
            using var find = Cmd("SELECT id FROM collections WHERE COALESCE(parent_id,0)=COALESCE($p,0) AND title=$t LIMIT 1",
                ("$p", parent), ("$t", part));
            var found = find.ExecuteScalar();
            if (found is long id && id > 0) { parent = id; continue; }
            parent = AddCollection(part, parent);
        }
        return parent ?? 0;
    }

    public List<Collection> Collections()
    {
        var list = new List<Collection>();
        using var cmd = Cmd("SELECT id,parent_id,title,icon,sort FROM collections ORDER BY sort,title");
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new Collection
            {
                Id = r.GetInt64(0),
                ParentId = r.IsDBNull(1) ? null : r.GetInt64(1),
                Title = r.GetString(2),
                Icon = r.GetString(3),
                Sort = r.GetInt32(4)
            });
        var counts = CountsByCollection();
        foreach (var c in list) c.Count = counts.TryGetValue(c.Id, out var n) ? n : 0;
        return list;
    }

    private Dictionary<long, int> CountsByCollection()
    {
        var d = new Dictionary<long, int>();
        using var cmd = Cmd("SELECT collection_id, COUNT(*) FROM bookmarks WHERE status='ok' AND collection_id IS NOT NULL GROUP BY collection_id");
        using var r = cmd.ExecuteReader();
        while (r.Read()) d[r.GetInt64(0)] = r.GetInt32(1);
        return d;
    }

    public List<Collection> CollectionTree()
    {
        var flat = Collections();
        var byId = flat.ToDictionary(c => c.Id);
        var roots = new List<Collection>();
        foreach (var c in flat)
        {
            if (c.ParentId is long p && byId.ContainsKey(p)) byId[p].Children.Add(c);
            else roots.Add(c);
        }
        void Walk(Collection c, int depth)
        {
            c.Depth = depth;
            c.Children = c.Children.OrderBy(k => k.Sort).ThenBy(k => k.Title).ToList();
            foreach (var k in c.Children) Walk(k, depth + 1);
        }
        foreach (var r in roots) Walk(r, 0);
        int Sum(Collection c) { c.Count += c.Children.Sum(Sum); return c.Count; }
        foreach (var r in roots) Sum(r);
        return roots.OrderBy(r => r.Sort).ThenBy(r => r.Title).ToList();
    }

    public List<long> CollectionAndDescendants(long id)
    {
        var result = new List<long>();
        using var cmd = Cmd("""
            WITH RECURSIVE t(id) AS (
              SELECT id FROM collections WHERE id=$id
              UNION ALL SELECT c.id FROM collections c JOIN t ON c.parent_id=t.id
            ) SELECT id FROM t
            """, ("$id", id));
        using var r = cmd.ExecuteReader();
        while (r.Read()) result.Add(r.GetInt64(0));
        return result;
    }

    // ---------------- bookmarks ----------------

    public long Save(Bookmark b, bool mergeIfExists = true, bool forceNew = false)
    {
        b.UrlNorm = UrlUtil.Normalize(b.Url);
        var existing = forceNew ? null : FindByNorm(b.UrlNorm);
        if (existing != null)
        {
            if (!mergeIfExists) return existing.Id;
            Merge(existing, b);
            return existing.Id;
        }
        b.CreatedAt = string.IsNullOrEmpty(b.CreatedAt) ? TextUtil.Iso(DateTime.UtcNow) : b.CreatedAt;
        b.UpdatedAt = TextUtil.Iso(DateTime.UtcNow);
        using var cmd = Cmd("""
            INSERT INTO bookmarks(url,url_norm,title,excerpt,note,collection_id,favorite,created_at,updated_at,added_via,
              thumb_path,archive_path,text_path,image_path,kind,word_count,read_minutes,broken,last_checked,status,source,page_images)
            VALUES($url,$norm,$title,$excerpt,$note,$coll,$fav,$created,$updated,$via,$thumb,$arch,$text,$img,$kind,$wc,$rm,0,'',$status,$src,$pi);
            SELECT last_insert_rowid();
            """,
            ("$url", b.Url), ("$norm", b.UrlNorm), ("$title", b.Title), ("$excerpt", b.Excerpt), ("$note", b.Note),
            ("$coll", b.CollectionId), ("$fav", b.Favorite ? 1 : 0), ("$created", b.CreatedAt), ("$updated", b.UpdatedAt),
            ("$via", b.AddedVia), ("$thumb", b.ThumbPath), ("$arch", b.ArchivePath), ("$text", b.TextPath), ("$img", b.ImagePath),
            ("$kind", b.Kind), ("$wc", b.WordCount), ("$rm", b.ReadMinutes), ("$status", b.Status), ("$src", b.Source),
            ("$pi", string.Join('\n', b.PageImages)));
        var id = (long)(cmd.ExecuteScalar() ?? 0L);
        b.Id = id;
        if (b.Tags.Count > 0) SetTags(id, b.Tags);
        Index(b);
        return id;
    }

    private void Merge(Bookmark existing, Bookmark incoming)
    {
        var tags = new HashSet<string>(existing.Tags, StringComparer.OrdinalIgnoreCase);
        foreach (var t in incoming.Tags) tags.Add(t);
        var title = string.IsNullOrWhiteSpace(existing.Title) || existing.Title.Length < 4 ? incoming.Title : existing.Title;
        var excerpt = string.IsNullOrWhiteSpace(existing.Excerpt) ? incoming.Excerpt : existing.Excerpt;
        var note = string.IsNullOrWhiteSpace(existing.Note) ? incoming.Note : existing.Note;
        var coll = existing.CollectionId ?? incoming.CollectionId;
        using var cmd = Cmd("""
            UPDATE bookmarks SET title=$t, excerpt=$e, note=$n, collection_id=$c, updated_at=$u,
              thumb_path=CASE WHEN thumb_path='' THEN $thumb ELSE thumb_path END,
              archive_path=CASE WHEN archive_path='' THEN $arch ELSE archive_path END,
              text_path=CASE WHEN text_path='' THEN $txt ELSE text_path END,
              image_path=CASE WHEN image_path='' THEN $img ELSE image_path END
            WHERE id=$id
            """,
            ("$t", title), ("$e", excerpt), ("$n", note), ("$c", coll), ("$u", TextUtil.Iso(DateTime.UtcNow)),
            ("$thumb", incoming.ThumbPath), ("$arch", incoming.ArchivePath), ("$txt", incoming.TextPath), ("$img", incoming.ImagePath),
            ("$id", existing.Id));
        cmd.ExecuteNonQuery();
        if (tags.Count > 0) SetTags(existing.Id, tags);
        var merged = Get(existing.Id);
        if (merged != null) Index(merged);
    }

    public Bookmark? FindByNorm(string norm)
    {
        using var cmd = Cmd("SELECT id FROM bookmarks WHERE url_norm=$n LIMIT 1", ("$n", norm));
        var id = cmd.ExecuteScalar();
        return id is long v ? Get(v) : null;
    }

    public Bookmark? Get(long id)
    {
        using var cmd = Cmd(BaseSelect + " WHERE b.id=$id", ("$id", id));
        using var r = cmd.ExecuteReader();
        return r.Read() ? Map(r) : null;
    }

    private const string BaseSelect = """
        SELECT b.id,b.url,b.url_norm,b.title,b.excerpt,b.note,b.collection_id,COALESCE(c.title,''),b.favorite,
               b.created_at,b.updated_at,b.added_via,b.thumb_path,b.archive_path,b.text_path,b.image_path,b.kind,
               b.word_count,b.read_minutes,b.broken,b.last_checked,b.status,b.source,
               (SELECT group_concat(t.name,'|') FROM bookmark_tags bt JOIN tags t ON t.id=bt.tag_id WHERE bt.bookmark_id=b.id),
               (SELECT COUNT(*) FROM highlights h WHERE h.bookmark_id=b.id),
               b.page_images
        FROM bookmarks b LEFT JOIN collections c ON c.id=b.collection_id
        """;

    private static Bookmark Map(SqliteDataReader r)
    {
        var b = new Bookmark
        {
            Id = r.GetInt64(0),
            Url = r.GetString(1),
            UrlNorm = r.GetString(2),
            Title = r.GetString(3),
            Excerpt = r.GetString(4),
            Note = r.GetString(5),
            CollectionId = r.IsDBNull(6) ? null : r.GetInt64(6),
            CollectionTitle = r.GetString(7),
            Favorite = r.GetInt32(8) == 1,
            CreatedAt = r.GetString(9),
            UpdatedAt = r.GetString(10),
            AddedVia = r.GetString(11),
            ThumbPath = r.GetString(12),
            ArchivePath = r.GetString(13),
            TextPath = r.GetString(14),
            ImagePath = r.GetString(15),
            Kind = r.GetString(16),
            WordCount = r.GetInt32(17),
            ReadMinutes = r.GetInt32(18),
            Broken = r.GetInt32(19) == 1,
            LastChecked = r.GetString(20),
            Status = r.GetString(21),
            Source = r.GetString(22),
            HighlightCount = r.GetInt32(24)
        };
        if (!r.IsDBNull(23))
            b.Tags = r.GetString(23).Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!r.IsDBNull(25))
            b.PageImages = r.GetString(25).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        return b;
    }

    public void Update(Bookmark b)
    {
        b.UrlNorm = UrlUtil.Normalize(b.Url);
        using var cmd = Cmd("""
            UPDATE bookmarks SET url=$url,url_norm=$norm,title=$title,excerpt=$excerpt,note=$note,collection_id=$coll,
              favorite=$fav,updated_at=$u,thumb_path=$thumb,archive_path=$arch,text_path=$txt,image_path=$img,
              kind=$kind,word_count=$wc,read_minutes=$rm,broken=$broken,last_checked=$lc,status=$status,page_images=$pi
            WHERE id=$id
            """,
            ("$url", b.Url), ("$norm", b.UrlNorm), ("$title", b.Title), ("$excerpt", b.Excerpt), ("$note", b.Note),
            ("$coll", b.CollectionId), ("$fav", b.Favorite ? 1 : 0), ("$u", TextUtil.Iso(DateTime.UtcNow)),
            ("$thumb", b.ThumbPath), ("$arch", b.ArchivePath), ("$txt", b.TextPath), ("$img", b.ImagePath),
            ("$kind", b.Kind), ("$wc", b.WordCount), ("$rm", b.ReadMinutes), ("$broken", b.Broken ? 1 : 0),
            ("$lc", b.LastChecked), ("$status", b.Status), ("$pi", string.Join('\n', b.PageImages)), ("$id", b.Id));
        cmd.ExecuteNonQuery();
        SetTags(b.Id, b.Tags);
        var fresh = Get(b.Id);
        if (fresh != null) Index(fresh);
    }

    public void SetStatus(long id, string status)
    {
        using var cmd = Cmd("UPDATE bookmarks SET status=$s, updated_at=$u WHERE id=$id",
            ("$s", status), ("$u", TextUtil.Iso(DateTime.UtcNow)), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public void SetThumb(long id, string path)
    {
        using var cmd = Cmd("UPDATE bookmarks SET thumb_path=$p, updated_at=$u WHERE id=$id",
            ("$p", path), ("$u", TextUtil.Iso(DateTime.UtcNow)), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public void DeleteForever(long id)
    {
        using (var cmd = Cmd("DELETE FROM bookmarks WHERE id=$id", ("$id", id))) cmd.ExecuteNonQuery();
        using (var f = Cmd("DELETE FROM fts WHERE bookmark_id=$id", ("$id", id))) f.ExecuteNonQuery();
        using (var j = Cmd("DELETE FROM thumb_jobs WHERE bookmark_id=$id", ("$id", id))) j.ExecuteNonQuery();
    }

    public int CountAll()
    {
        using var cmd = Cmd("SELECT COUNT(*) FROM bookmarks WHERE status='ok'");
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public int CountTrash()
    {
        using var cmd = Cmd("SELECT COUNT(*) FROM bookmarks WHERE status='trash'");
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    // ---------------- tags ----------------

    private long EnsureTag(string name)
    {
        var norm = TextUtil.Fold(name);
        using var find = Cmd("SELECT id FROM tags WHERE name=$n OR norm=$norm LIMIT 1", ("$n", name), ("$norm", norm));
        var found = find.ExecuteScalar();
        if (found is long id && id > 0) return id;
        using var ins = Cmd("INSERT INTO tags(name,norm) VALUES($n,$norm); SELECT last_insert_rowid();", ("$n", name), ("$norm", norm));
        return (long)(ins.ExecuteScalar() ?? 0L);
    }

    public void SetTags(long bookmarkId, IEnumerable<string> tags)
    {
        using (var del = Cmd("DELETE FROM bookmark_tags WHERE bookmark_id=$id", ("$id", bookmarkId)))
            del.ExecuteNonQuery();
        foreach (var t in tags.Select(x => TextUtil.Clean(x)).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var tagId = EnsureTag(t);
            using var ins = Cmd("INSERT OR IGNORE INTO bookmark_tags(bookmark_id,tag_id) VALUES($b,$t)", ("$b", bookmarkId), ("$t", tagId));
            ins.ExecuteNonQuery();
        }
    }

    public List<TagCount> Tags()
    {
        var list = new List<TagCount>();
        using var cmd = Cmd("""
            SELECT t.name, COUNT(*) FROM bookmark_tags bt
            JOIN tags t ON t.id=bt.tag_id JOIN bookmarks b ON b.id=bt.bookmark_id
            WHERE b.status='ok' GROUP BY t.id ORDER BY COUNT(*) DESC, t.name LIMIT 300
            """);
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new TagCount { Name = r.GetString(0), Count = r.GetInt32(1) });
        return list;
    }

    // ---------------- FTS ----------------

    public void Index(Bookmark b)
    {
        using (var del = Cmd("DELETE FROM fts WHERE bookmark_id=$id", ("$id", b.Id))) del.ExecuteNonQuery();
        var body = b.TextPath.Length > 0 && File.Exists(b.TextPath) ? SafeRead(b.TextPath) : "";
        using var ins = Cmd("INSERT INTO fts(bookmark_id,title,excerpt,note,url,tags,body) VALUES($id,$t,$e,$n,$u,$g,$b)",
            ("$id", b.Id),
            ("$t", TextUtil.Fold(b.Title)),
            ("$e", TextUtil.Fold(b.Excerpt)),
            ("$n", TextUtil.Fold(b.Note)),
            ("$u", TextUtil.Fold(b.Url)),
            ("$g", TextUtil.Fold(string.Join(' ', b.Tags))),
            ("$b", TextUtil.Fold(body)));
        ins.ExecuteNonQuery();
    }

    private static string SafeRead(string path)
    {
        try { return File.ReadAllText(path); } catch { return ""; }
    }

    public void ReindexAll(Action<int, int>? progress = null)
    {
        var ids = new List<long>();
        using (var cmd = Cmd("SELECT id FROM bookmarks"))
        using (var r = cmd.ExecuteReader()) while (r.Read()) ids.Add(r.GetInt64(0));
        Exec("BEGIN");
        int done = 0;
        foreach (var id in ids)
        {
            var b = Get(id);
            if (b != null) Index(b);
            done++;
            if (done % 200 == 0) progress?.Invoke(done, ids.Count);
        }
        Exec("COMMIT");
        progress?.Invoke(ids.Count, ids.Count);
    }

    // ---------------- search ----------------

    public List<Bookmark> Search(SearchRequest r, out int total)
    {
        var where = new List<string>();
        var args = new List<(string, object?)>();

        switch (r.Scope)
        {
            case "trash": where.Add("b.status='trash'"); break;
            case "unsorted": where.Add("b.status='ok' AND b.collection_id IS NULL"); break;
            case "favorites": where.Add("b.status='ok' AND b.favorite=1"); break;
            case "broken": where.Add("b.status='ok' AND b.broken=1"); break;
            case "notes": where.Add("b.status='ok' AND b.note<>''"); break;
            case "highlights": where.Add("b.status='ok' AND EXISTS(SELECT 1 FROM highlights h WHERE h.bookmark_id=b.id)"); break;
            case "due": where.Add("b.status='ok' AND EXISTS(SELECT 1 FROM reminders rm WHERE rm.bookmark_id=b.id AND rm.due_at<>'' AND rm.due_at <= $nowDue)");
                args.Add(("$nowDue", TextUtil.Iso(DateTime.UtcNow))); break;
            case "files": where.Add("b.status='ok' AND EXISTS(SELECT 1 FROM bookmark_files bf WHERE bf.bookmark_id=b.id)"); break;
            case "untagged": where.Add("b.status='ok' AND NOT EXISTS(SELECT 1 FROM bookmark_tags bt WHERE bt.bookmark_id=b.id)"); break;
            default: where.Add("b.status='ok'"); break;
        }

        if (r.CollectionId is long cid)
        {
            if (r.IncludeChildren)
            {
                var ids = CollectionAndDescendants(cid);
                where.Add($"b.collection_id IN ({string.Join(",", ids.DefaultIfEmpty(-1))})");
            }
            else
            {
                where.Add("b.collection_id=$coll");
                args.Add(("$coll", cid));
            }
        }

        if (!string.IsNullOrWhiteSpace(r.Tag))
        {
            where.Add("EXISTS(SELECT 1 FROM bookmark_tags bt JOIN tags t ON t.id=bt.tag_id WHERE bt.bookmark_id=b.id AND t.name=$tag)");
            args.Add(("$tag", r.Tag));
        }

        var text = (r.Text ?? "").Trim();

        // field filters: note:false, note:true, tag:x, site:example.com, type:article, is:favorite, is:broken, has:highlight
        foreach (var rawTok in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var tok = rawTok.Trim();
            var colon = tok.IndexOf(':');
            if (colon <= 0) continue;
            var field = tok[..colon].ToLowerInvariant();
            var val = tok[(colon + 1)..].Trim();
            if (val.Length == 0) continue;
            switch (field)
            {
                case "note":
                    if (val is "false" or "0" or "no") where.Add("(b.note IS NULL OR b.note='')");
                    else where.Add("(b.note IS NOT NULL AND b.note<>'')");
                    break;
                case "tag":
                    where.Add("EXISTS(SELECT 1 FROM bookmark_tags bt JOIN tags t ON t.id=bt.tag_id WHERE bt.bookmark_id=b.id AND t.name=$ftag)");
                    args.Add(("$ftag", val));
                    break;
                case "site":
                    where.Add("b.url LIKE $fsite");
                    args.Add(("$fsite", "%" + val.TrimStart('*') + "%"));
                    break;
                case "type":
                    where.Add("b.kind=$fkind");
                    args.Add(("$fkind", val.ToLowerInvariant()));
                    break;
                case "is" when val is "favorite" or "starred":
                    where.Add("b.favorite=1"); break;
                case "is" when val is "broken":
                    where.Add("b.broken=1"); break;
                case "is" when val is "unread":
                    where.Add("b.status='ok'"); break;
                case "title":
                    where.Add("b.title LIKE $ftitle");
                    args.Add(("$ftitle", "%" + val + "%")); break;
                case "link" or "url":
                    where.Add("b.url LIKE $flink");
                    args.Add(("$flink", "%" + val + "%")); break;
                case "excerpt":
                    where.Add("b.excerpt LIKE $fexc");
                    args.Add(("$fexc", "%" + val + "%")); break;
                case "created":
                    if (val.Length > 1 && (val[0] == '<' || val[0] == '>'))
                    {
                        where.Add(val[0] == '<' ? "b.created_at < $fcr" : "b.created_at > $fcr");
                        args.Add(("$fcr", val[1..]));
                    }
                    else
                    {
                        where.Add("b.created_at LIKE $fcr");
                        args.Add(("$fcr", val + "%"));
                    }
                    break;
                case "notag":
                    if (val is "true" or "1" or "yes") where.Add("NOT EXISTS(SELECT 1 FROM bookmark_tags bt WHERE bt.bookmark_id=b.id)");
                    break;
                case "has" when val is "highlight" or "highlights":
                    where.Add("EXISTS(SELECT 1 FROM highlights h WHERE h.bookmark_id=b.id)"); break;
                default:
                    continue;
            }
            text = text.Replace(rawTok, " ").Trim();
        }

        // quotes keep a phrase together, a leading minus excludes, match:OR relaxes the words
        var phrases = new List<string>();
        var negatives = new List<string>();
        var loose = new List<string>();
        var orMatch = false;
        foreach (var raw in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var tok = raw.Trim();
            if (tok.Length == 0) continue;
            if (tok.Equals("match:OR", StringComparison.OrdinalIgnoreCase)) { orMatch = true; continue; }
            if (tok.Length > 2 && tok[0] == '"' && tok[^1] == '"') { phrases.Add(tok[1..^1]); continue; }
            if (tok.Length > 1 && tok[0] == '-' && tok[1] != '-') { negatives.Add(tok[1..]); continue; }
            loose.Add(tok);
        }

        var terms = new List<string>();
        foreach (var p in phrases)
        {
            var q = TextUtil.FtsQuery(p);
            if (q.Length > 0) terms.Add("(" + q + ")");
        }
        if (loose.Count > 0)
        {
            var q = TextUtil.FtsQuery(string.Join(" ", loose));
            if (q.Length > 0) terms.Add(orMatch ? "(" + q.Replace(" AND ", " OR ") + ")" : "(" + q + ")");
        }

        if (terms.Count > 0)
        {
            where.Add("b.id IN (SELECT bookmark_id FROM fts WHERE fts MATCH $q)");
            args.Add(("$q", string.Join(" AND ", terms)));
        }
        else if (phrases.Count == 0 && loose.Count == 0 && negatives.Count == 0 && text.Length > 0)
        {
            where.Add("(b.title LIKE $like OR b.url LIKE $like)");
            args.Add(("$like", "%" + text + "%"));
        }

        for (int i = 0; i < negatives.Count; i++)
        {
            var q = TextUtil.FtsQuery(negatives[i]);
            if (q.Length == 0) continue;
            where.Add($"b.id NOT IN (SELECT bookmark_id FROM fts WHERE fts MATCH $neg{i})");
            args.Add(($"$neg{i}", q));
        }

        if (r.NoTags) where.Add("NOT EXISTS(SELECT 1 FROM bookmark_tags bt WHERE bt.bookmark_id=b.id)");
        if (!string.IsNullOrWhiteSpace(r.Kind))
        {
            where.Add("b.kind=$rkind");
            args.Add(("$rkind", r.Kind));
        }
        if (!string.IsNullOrWhiteSpace(r.From)) { where.Add("b.created_at >= $rfrom"); args.Add(("$rfrom", r.From)); }
        if (!string.IsNullOrWhiteSpace(r.To)) { where.Add("b.created_at <= $rto"); args.Add(("$rto", r.To + "~")); }

        var whereSql = string.Join(" AND ", where);
        using (var countCmd = Cmd($"SELECT COUNT(*) FROM bookmarks b WHERE {whereSql}", args.ToArray()))
            total = Convert.ToInt32(countCmd.ExecuteScalar());

        var order = r.Sort switch
        {
            "title" => "b.title COLLATE NOCASE ASC",
            "manual" => "b.manual_sort ASC, b.id ASC",
            _ => "b.created_at DESC, b.id DESC"
        };

        // Two steps: pick ids first (cheap, index-ordered), then load full rows for just that page.
        // Loading BaseSelect for a 100k-row match made SQLite evaluate six correlated subqueries
        // per row before sorting; on 100,000 rows that was ~1s per keystroke.
        var pageIds = new List<long>();
        var idSql = $"SELECT b.id FROM bookmarks b WHERE {whereSql} ORDER BY {order} LIMIT {r.Limit} OFFSET {r.Offset}";
        using (var idCmd = Cmd(idSql, args.ToArray()))
        using (var idRd = idCmd.ExecuteReader())
            while (idRd.Read()) pageIds.Add(idRd.GetInt64(0));

        var list = new List<Bookmark>();
        if (pageIds.Count > 0)
        {
            var pageSql = BaseSelect + $" WHERE b.id IN ({string.Join(",", pageIds)})";
            using var cmd = Cmd(pageSql);
            using var rd = cmd.ExecuteReader();
            var byId = new Dictionary<long, Bookmark>();
            while (rd.Read()) { var m = Map(rd); byId[m.Id] = m; }
            foreach (var id in pageIds) if (byId.TryGetValue(id, out var bm)) list.Add(bm);
        }
        return list;
    }

    // ---------------- duplicates ----------------

    public List<DupGroup> Duplicates(int limit = 200)
    {
        var groups = new List<DupGroup>();

        var keys = new List<string>();
        using (var cmd = Cmd("SELECT url_norm FROM bookmarks WHERE status='ok' GROUP BY url_norm HAVING COUNT(*)>1 LIMIT $lim", ("$lim", limit)))
        using (var r = cmd.ExecuteReader()) while (r.Read()) keys.Add(r.GetString(0));
        foreach (var k in keys)
        {
            using var q = Cmd(BaseSelect + " WHERE b.url_norm=$k AND b.status='ok' ORDER BY b.id", ("$k", k));
            using var rr = q.ExecuteReader();
            var g = new DupGroup { Key = k, Reason = "url" };
            while (rr.Read()) g.Items.Add(Map(rr));
            if (g.Items.Count > 1) groups.Add(g);
        }

        var titles = new List<string>();
        using (var cmd = Cmd("""
            SELECT lower(trim(title)) t, COUNT(*) c FROM bookmarks
            WHERE status='ok' AND length(trim(title))>6
            GROUP BY t HAVING c>1 ORDER BY c DESC LIMIT $lim
            """, ("$lim", limit)))
        using (var r = cmd.ExecuteReader()) while (r.Read()) titles.Add(r.GetString(0));
        foreach (var t in titles)
        {
            using var q = Cmd(BaseSelect + " WHERE lower(trim(b.title))=$t AND b.status='ok' ORDER BY b.id", ("$t", t));
            using var rr = q.ExecuteReader();
            var g = new DupGroup { Key = t, Reason = "title" };
            while (rr.Read()) g.Items.Add(Map(rr));
            if (g.Items.Select(i => i.UrlNorm).Distinct().Count() > 1) groups.Add(g);
        }
        return groups;
    }

    /// <summary>Merges every other copy into the keeper: union of tags, notes and highlights; the rest go to Trash.</summary>
    public int MergeGroup(DupGroup group, long keepId)
    {
        var keep = Get(keepId);
        if (keep == null) return 0;
        var tags = new HashSet<string>(keep.Tags, StringComparer.OrdinalIgnoreCase);
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(keep.Note)) notes.Add(keep.Note);
        var merged = 0;
        foreach (var item in group.Items.Where(i => i.Id != keepId))
        {
            foreach (var t in item.Tags) tags.Add(t);
            if (!string.IsNullOrWhiteSpace(item.Note) && !notes.Contains(item.Note)) notes.Add(item.Note);
            foreach (var h in Highlights(item.Id))
                AddHighlight(keepId, h.Text, h.Note, h.Color);
            if (string.IsNullOrWhiteSpace(keep.ThumbPath) && !string.IsNullOrWhiteSpace(item.ThumbPath))
            {
                keep.ThumbPath = item.ThumbPath;
                SetThumb(keepId, item.ThumbPath);
            }
            SetStatus(item.Id, "trash");
            merged++;
        }
        keep.Note = string.Join("\n\n", notes);
        keep.Tags = tags.ToList();
        Update(keep);
        return merged;
    }

    // ---------------- highlights ----------------

    public long AddHighlight(long bookmarkId, string text, string note = "", string color = "amber")
    {
        using var cmd = Cmd("INSERT INTO highlights(bookmark_id,text,note,color,created_at) VALUES($b,$t,$n,$c,$d); SELECT last_insert_rowid();",
            ("$b", bookmarkId), ("$t", text.Trim()), ("$n", note.Trim()), ("$c", color), ("$d", TextUtil.Iso(DateTime.UtcNow)));
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    public List<Highlight> Highlights(long bookmarkId)
    {
        var list = new List<Highlight>();
        using var cmd = Cmd("SELECT id,bookmark_id,text,note,color,created_at FROM highlights WHERE bookmark_id=$b ORDER BY id DESC",
            ("$b", bookmarkId));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new Highlight { Id = r.GetInt64(0), BookmarkId = r.GetInt64(1), Text = r.GetString(2), Note = r.GetString(3), Color = r.GetString(4), CreatedAt = r.GetString(5) });
        return list;
    }

    public void DeleteHighlight(long id)
    {
        using var cmd = Cmd("DELETE FROM highlights WHERE id=$id", ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public int HighlightCount()
    {
        using var cmd = Cmd("SELECT COUNT(*) FROM highlights");
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    // ---------------- saved searches ----------------

    public List<SavedSearch> SavedSearches()
    {
        var list = new List<SavedSearch>();
        using var cmd = Cmd("SELECT id,name,query FROM saved_searches ORDER BY sort,id");
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new SavedSearch { Id = r.GetInt64(0), Name = r.GetString(1), Query = r.GetString(2) });
        return list;
    }

    public long AddSavedSearch(string name, string query)
    {
        using var cmd = Cmd("INSERT INTO saved_searches(name,query,sort) VALUES($n,$q,(SELECT COALESCE(MAX(sort),0)+1 FROM saved_searches)); SELECT last_insert_rowid();",
            ("$n", name), ("$q", query));
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    public void DeleteSavedSearch(long id)
    {
        using var cmd = Cmd("DELETE FROM saved_searches WHERE id=$id", ("$id", id));
        cmd.ExecuteNonQuery();
    }

    // ---------------- thumb job queue ----------------

    public void EnqueueThumbJobs(IEnumerable<long> ids)
    {
        foreach (var id in ids)
        {
            using var cmd = Cmd("INSERT INTO thumb_jobs(bookmark_id,state,attempts,updated_at) VALUES($id,'pending',0,$u) ON CONFLICT(bookmark_id) DO UPDATE SET state='pending', updated_at=$u",
                ("$id", id), ("$u", TextUtil.Iso(DateTime.UtcNow)));
            cmd.ExecuteNonQuery();
        }
    }

    public List<long> NextThumbJobs(int max)
    {
        var list = new List<long>();
        using var cmd = Cmd("SELECT bookmark_id FROM thumb_jobs WHERE state='pending' ORDER BY bookmark_id LIMIT $m", ("$m", max));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    public void SetThumbJobState(long id, string state)
    {
        using var cmd = Cmd("UPDATE thumb_jobs SET state=$s, attempts=attempts+1, updated_at=$u WHERE bookmark_id=$id",
            ("$s", state), ("$u", TextUtil.Iso(DateTime.UtcNow)), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public (int pending, int done, int failed) ThumbJobStats()
    {
        int p = 0, d = 0, f = 0;
        using var cmd = Cmd("SELECT state, COUNT(*) FROM thumb_jobs GROUP BY state");
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var s = r.GetString(0);
            var n = r.GetInt32(1);
            if (s == "pending") p = n; else if (s == "done") d = n; else f += n;
        }
        return (p, d, f);
    }

    public void ClearThumbJobs(string state = "done")
    {
        using var cmd = Cmd("DELETE FROM thumb_jobs WHERE state=$s", ("$s", state));
        cmd.ExecuteNonQuery();
    }

    // ---------------- settings ----------------

    public string GetSetting(string key, string fallback = "")
    {
        using var cmd = Cmd("SELECT value FROM settings WHERE key=$k", ("$k", key));
        var v = cmd.ExecuteScalar();
        return v is string s ? s : fallback;
    }

    public void SetSetting(string key, string value)
    {
        using var cmd = Cmd("INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Bulk load used by the selftest search benchmark: synthetic rows in one transaction.</summary>
    public void BulkLoad(int count, string prefix = "https://bench.example/item/")
    {
        using var tx = _db.BeginTransaction();
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO bookmarks(url,url_norm,title,excerpt,note,created_at,updated_at,added_via,status)
            VALUES($u,$n,$t,$e,'',$c,$c,'bench','ok');
            SELECT last_insert_rowid();
            """;
        var pu = cmd.Parameters.Add("$u", Microsoft.Data.Sqlite.SqliteType.Text);
        var pn = cmd.Parameters.Add("$n", Microsoft.Data.Sqlite.SqliteType.Text);
        var pt = cmd.Parameters.Add("$t", Microsoft.Data.Sqlite.SqliteType.Text);
        var pe = cmd.Parameters.Add("$e", Microsoft.Data.Sqlite.SqliteType.Text);
        var pc = cmd.Parameters.Add("$c", Microsoft.Data.Sqlite.SqliteType.Text);
        using var ftsCmd = _db.CreateCommand();
        ftsCmd.CommandText = "INSERT INTO fts(bookmark_id,title,excerpt,note,url,tags,body) VALUES($id,$t,$e,'',$u,'','');";
        var fid = ftsCmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Integer);
        var ft = ftsCmd.Parameters.Add("$t", Microsoft.Data.Sqlite.SqliteType.Text);
        var fe = ftsCmd.Parameters.Add("$e", Microsoft.Data.Sqlite.SqliteType.Text);
        var fu = ftsCmd.Parameters.Add("$u", Microsoft.Data.Sqlite.SqliteType.Text);
        var now = TextUtil.Iso(DateTime.UtcNow);
        for (int i = 0; i < count; i++)
        {
            pu.Value = prefix + i;
            pn.Value = prefix + i;
            pt.Value = "عنصر تجريبي " + i + " benchmark row";
            pe.Value = "excerpt " + i + " sample text for search timing";
            pc.Value = now;
            var newId = (long)(cmd.ExecuteScalar() ?? 0L);
            fid.Value = newId;
            ft.Value = "عنصر تجريبي " + i + " benchmark row";
            fe.Value = "excerpt " + i + " sample text for search timing";
            fu.Value = prefix + i;
            ftsCmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void Dispose() => _db.Dispose();
}
