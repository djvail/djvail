namespace VailITNotes.Core.Data;

/// <summary>A note's details without its body. Times are UTC.</summary>
/// <param name="Title">The title as stored: empty for a note named by its first line.</param>
public sealed record NoteInfo(Guid Id, string Title, DateTime CreatedUtc, DateTime ModifiedUtc, int Length)
{
    /// <summary>The name to show: the title, or the note's first line if it has no title.</summary>
    public string DisplayTitle { get; init; } = Title;
    public NoteProps Props { get; init; } = NoteProps.Empty;
}

/// <summary>A saved history version of a note, without its body. Times are UTC.</summary>
public sealed record NoteVersionInfo(Guid Id, Guid NoteId, string Title, DateTime CreatedUtc, int Length);

/// <summary>A note with its body.</summary>
/// <param name="Title">The title as stored: empty for a note named by its first line.</param>
public sealed record Note(Guid Id, string Title, string Body, DateTime CreatedUtc, DateTime ModifiedUtc)
{
    public NoteProps Props { get; init; } = NoteProps.Empty;
    public string DisplayTitle => NoteTitles.Display(Title, Body);
}
