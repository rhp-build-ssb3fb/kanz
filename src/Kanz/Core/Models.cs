using System;
using System.Collections.Generic;

namespace Kanz.Core;

public sealed class Collection
{
    public long Id { get; set; }
    public long? ParentId { get; set; }
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "";
    public int Sort { get; set; }
    public int Count { get; set; }
    public List<Collection> Children { get; set; } = new();
    public int Depth { get; set; }
    public bool IsExpanded { get; set; } = true;
}

public sealed class Bookmark
{
    public long Id { get; set; }
    public string Url { get; set; } = "";
    public string UrlNorm { get; set; } = "";
    public string Title { get; set; } = "";
    public string Excerpt { get; set; } = "";
    public string Note { get; set; } = "";
    public long? CollectionId { get; set; }
    public string CollectionTitle { get; set; } = "";
    public bool Favorite { get; set; }
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string AddedVia { get; set; } = "app";
    public string ThumbPath { get; set; } = "";
    public string ArchivePath { get; set; } = "";
    public string TextPath { get; set; } = "";
    public string ImagePath { get; set; } = "";
    public string Kind { get; set; } = "link";
    public int WordCount { get; set; }
    public int ReadMinutes { get; set; }
    public bool Broken { get; set; }
    public string LastChecked { get; set; } = "";
    public string Status { get; set; } = "ok";
    public string Source { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public List<string> PageImages { get; set; } = new();
    public int HighlightCount { get; set; }
    public bool HasArchive => !string.IsNullOrEmpty(ArchivePath);
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
}

public sealed class Highlight
{
    public long Id { get; set; }
    public long BookmarkId { get; set; }
    public string Text { get; set; } = "";
    public string Note { get; set; } = "";
    public string Color { get; set; } = "amber";
    public string CreatedAt { get; set; } = "";
}

public sealed class TagCount
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

public sealed class SavedSearch
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Query { get; set; } = "";
}

public sealed class SearchRequest
{
    public string Text { get; set; } = "";
    public long? CollectionId { get; set; }
    public bool IncludeChildren { get; set; } = true;
    public string? Tag { get; set; }
    public string Scope { get; set; } = "all"; // all | unsorted | trash | favorites | broken | duplicates | notes | highlights
    public string Sort { get; set; } = "added"; // added | title | manual
    public int Limit { get; set; } = 200;
    public int Offset { get; set; }
    public bool MatchByMeaning { get; set; }
    public bool NoTags { get; set; }
    public string Kind { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
}

public sealed class DupGroup
{
    public string Key { get; set; } = "";
    public string Reason { get; set; } = ""; // url | title
    public List<Bookmark> Items { get; set; } = new();
}

public sealed class ImportResult
{
    public int Found { get; set; }
    public int Added { get; set; }
    public int Merged { get; set; }
    public int Skipped { get; set; }
    public int Collections { get; set; }
    public List<string> Notes { get; set; } = new();
    public TimeSpan Elapsed { get; set; }
}

public sealed class LinkCheckResult
{
    public long BookmarkId { get; set; }
    public int StatusCode { get; set; }
    public bool Broken { get; set; }
    public string Message { get; set; } = "";
}
