namespace VailITNotes.Core.Data;

/// <summary>A note's details without its body. Times are UTC.</summary>
public sealed record NoteInfo(Guid Id, string Title, DateTime CreatedUtc, DateTime ModifiedUtc, int Length);

/// <summary>A saved history version of a note, without its body. Times are UTC.</summary>
public sealed record NoteVersionInfo(Guid Id, Guid NoteId, string Title, DateTime CreatedUtc, int Length);

/// <summary>A note with its body.</summary>
public sealed record Note(Guid Id, string Title, string Body, DateTime CreatedUtc, DateTime ModifiedUtc);
