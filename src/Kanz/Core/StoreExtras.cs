using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Kanz.Core;

public sealed record FileRow(long Id, long BookmarkId, string Name, string Path, long Size);

public sealed record Reminder(long BookmarkId, string DueAt);

public sealed partial class Store
{
    // ---------------- collections ----------------

    public void RenameCollection(long id, string title)
    {
        var t = TextUtil.Clean(title);
        if (t.Length == 0) return;
        using var cmd = Cmd("UPDATE collections SET title=$t WHERE id=$id", ("$t", t), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public void MoveCollection(long id, long? newParent)
    {
        if (newParent is long p && (p == id || CollectionAndDescendants(id).Contains(p))) return;
        using var cmd = Cmd("UPDATE collections SET parent_id=$p WHERE id=$id", ("$p", newParent), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Children move up one level, bookmarks go to Trash, then the collection is removed.</summary>
    public int DeleteCollection(long id)
    {
        long parent;
        using (var q = Cmd("SELECT COALESCE(parent_id,0) FROM collections WHERE id=$id", ("$id", id)))
            parent = Convert.ToInt64(q.ExecuteScalar() ?? 0L);

        using (var up = Cmd("UPDATE collections SET parent_id=$p WHERE parent_id=$id",
                   ("$p", parent == 0 ? null : parent), ("$id", id)))
            up.ExecuteNonQuery();

        int trashed;
        using (var t = Cmd("UPDATE bookmarks SET status='trash', updated_at=$u WHERE collection_id=$id AND status='ok'",
                   ("$u", TextUtil.Iso(DateTime.UtcNow)), ("$id", id)))
            trashed = t.ExecuteNonQuery();

        using (var del = Cmd("DELETE FROM collections WHERE id=$id", ("$id", id)))
            del.ExecuteNonQuery();
        return trashed;
    }

    public void ReorderCollection(long id, int delta)
    {
        if (delta == 0) return;
        long parent; int sort;
        using (var q = Cmd("SELECT COALESCE(parent_id,0), sort FROM collections WHERE id=$id", ("$id", id)))
        using (var r = q.ExecuteReader())
        {
            if (!r.Read()) return;
            parent = r.GetInt64(0);
            sort = r.GetInt32(1);
        }

        long other; int otherSort;
        var cmp = delta < 0 ? "<" : ">";
        var ord = delta < 0 ? "DESC" : "ASC";
        using (var q = Cmd($"SELECT id, sort FROM collections WHERE COALESCE(parent_id,0)=$p AND sort {cmp} $s ORDER BY sort {ord} LIMIT 1",
                   ("$p", parent), ("$s", sort)))
        using (var r = q.ExecuteReader())
        {
            if (!r.Read()) return;
            other = r.GetInt64(0);
            otherSort = r.GetInt32(1);
        }

        using var a = Cmd("UPDATE collections SET sort=$s WHERE id=$id", ("$s", otherSort), ("$id", id));
        a.ExecuteNonQuery();
        using var b = Cmd("UPDATE collections SET sort=$s WHERE id=$id", ("$s", sort), ("$id", other));
        b.ExecuteNonQuery();
    }

    // ---------------- manual order of bookmarks ----------------

    /// <summary>Moves one bookmark one place earlier (-1) or later (+1) inside its collection.</summary>
    public void ReorderBookmark(long id, int delta)
    {
        var all = Search(new SearchRequest { Scope = "all", Sort = "manual", Limit = 100000 }, out _);
        var idx = all.FindIndex(x => x.Id == id);
        if (idx < 0) return;
        var target = idx + delta;
        if (target < 0 || target >= all.Count) return;
        (all[idx], all[target]) = (all[target], all[idx]);
        for (int i = 0; i < all.Count; i++)
        {
            using var cmd = Cmd("UPDATE bookmarks SET manual_sort=$s WHERE id=$id", ("$s", i + 1), ("$id", all[i].Id));
            cmd.ExecuteNonQuery();
        }
    }

    // ---------------- tags ----------------

    /// <summary>Renames a tag, merging into the target if it already exists. Returns bookmarks touched.</summary>
    public int RenameTag(string from, string to)
    {
        var target = TextUtil.Clean(to).Trim('#');
        var source = TextUtil.Clean(from).Trim('#');
        if (target.Length == 0 || source.Length == 0 || string.Equals(target, source, StringComparison.OrdinalIgnoreCase))
            return 0;

        var targetId = EnsureTag(target);
        long sourceId;
        using (var q = Cmd("SELECT id FROM tags WHERE name=$n", ("$n", source)))
        {
            var got = q.ExecuteScalar();
            if (got is not long sid || sid <= 0) return 0;
            sourceId = sid;
        }

        int moved;
        using (var mv = Cmd("""
            INSERT OR IGNORE INTO bookmark_tags(bookmark_id, tag_id)
              SELECT bookmark_id, $to FROM bookmark_tags WHERE tag_id=$from;
            SELECT changes();
            """, ("$to", targetId), ("$from", sourceId)))
            moved = Convert.ToInt32(mv.ExecuteScalar() ?? 0);

        using (var del = Cmd("DELETE FROM tags WHERE id=$id", ("$id", sourceId))) del.ExecuteNonQuery();
        return moved;
    }

    public int DeleteTag(string name)
    {
        var n = TextUtil.Clean(name).Trim('#');
        long id;
        using (var q = Cmd("SELECT id FROM tags WHERE name=$n", ("$n", n)))
        {
            var got = q.ExecuteScalar();
            if (got is not long sid || sid <= 0) return 0;
            id = sid;
        }
        int count;
        using (var c = Cmd("SELECT COUNT(*) FROM bookmark_tags WHERE tag_id=$id", ("$id", id)))
            count = Convert.ToInt32(c.ExecuteScalar());
        using (var del = Cmd("DELETE FROM tags WHERE id=$id", ("$id", id))) del.ExecuteNonQuery();
        return count;
    }

    // ---------------- trash ----------------

    public void Restore(long id)
    {
        using var cmd = Cmd("UPDATE bookmarks SET status='ok', updated_at=$u WHERE id=$id",
            ("$u", TextUtil.Iso(DateTime.UtcNow)), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public int EmptyTrash()
    {
        var ids = new List<long>();
        using (var q = Cmd("SELECT id FROM bookmarks WHERE status='trash'"))
        using (var r = q.ExecuteReader())
            while (r.Read()) ids.Add(r.GetInt64(0));
        foreach (var id in ids) DeleteForever(id);
        return ids.Count;
    }

    /// <summary>Deletes trash older than the given number of days. Returns how many went.</summary>
    public int PurgeOldTrash(int days = 30)
    {
        var cutoff = TextUtil.Iso(DateTime.UtcNow.AddDays(-days));
        var ids = new List<long>();
        using (var q = Cmd("SELECT id FROM bookmarks WHERE status='trash' AND updated_at<>'' AND updated_at < $c", ("$c", cutoff)))
        using (var r = q.ExecuteReader())
            while (r.Read()) ids.Add(r.GetInt64(0));
        foreach (var id in ids) DeleteForever(id);
        return ids.Count;
    }

    // ---------------- reminders ----------------

    public void SetReminder(long bookmarkId, string? dueAtIso)
    {
        if (string.IsNullOrWhiteSpace(dueAtIso))
        {
            using var del = Cmd("DELETE FROM reminders WHERE bookmark_id=$id", ("$id", bookmarkId));
            del.ExecuteNonQuery();
            return;
        }
        using var cmd = Cmd("INSERT INTO reminders(bookmark_id,due_at) VALUES($id,$d) ON CONFLICT(bookmark_id) DO UPDATE SET due_at=$d",
            ("$id", bookmarkId), ("$d", dueAtIso));
        cmd.ExecuteNonQuery();
    }

    public string ReminderFor(long bookmarkId)
    {
        using var q = Cmd("SELECT due_at FROM reminders WHERE bookmark_id=$id", ("$id", bookmarkId));
        return q.ExecuteScalar() as string ?? "";
    }

    public int DueReminderCount(DateTime now)
    {
        using var q = Cmd("""
            SELECT COUNT(*) FROM reminders r JOIN bookmarks b ON b.id=r.bookmark_id
            WHERE b.status='ok' AND r.due_at<>'' AND r.due_at <= $n
            """, ("$n", TextUtil.Iso(now)));
        return Convert.ToInt32(q.ExecuteScalar());
    }

    // ---------------- attached files ----------------

    public long AddFile(long bookmarkId, string sourcePath)
    {
        var dir = Path.Combine(DataDir, "files");
        Directory.CreateDirectory(dir);
        var name = Path.GetFileName(sourcePath);
        var safe = new string(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray());
        var dest = Path.Combine(dir, bookmarkId + "-" + safe);
        File.Copy(sourcePath, dest, true);
        var size = new FileInfo(dest).Length;
        using var cmd = Cmd("INSERT INTO bookmark_files(bookmark_id,name,path,size) VALUES($b,$n,$p,$s); SELECT last_insert_rowid();",
            ("$b", bookmarkId), ("$n", name), ("$p", dest), ("$s", size));
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    public List<FileRow> Files(long bookmarkId)
    {
        var list = new List<FileRow>();
        using var cmd = Cmd("SELECT id,bookmark_id,name,path,size FROM bookmark_files WHERE bookmark_id=$b ORDER BY id",
            ("$b", bookmarkId));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new FileRow(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetInt64(4)));
        return list;
    }

    public void RemoveFile(long id)
    {
        string path = "";
        using (var q = Cmd("SELECT path FROM bookmark_files WHERE id=$id", ("$id", id)))
            path = q.ExecuteScalar() as string ?? "";
        using (var del = Cmd("DELETE FROM bookmark_files WHERE id=$id", ("$id", id))) del.ExecuteNonQuery();
        try { if (path.Length > 0 && File.Exists(path)) File.Delete(path); } catch { }
    }
}
