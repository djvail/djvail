using System.Buffers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace VailITOrganizeIT.Core;

/// <summary>Which copy of a set of duplicates is kept.</summary>
public enum KeepRule
{
    /// <summary>The copy without "(1)", "- Copy", "Copy of"...; ties go to the oldest.</summary>
    BestName,
    Oldest,
    Newest,
    ShortestPath,
}

/// <summary>Files with identical contents. <see cref="Delete"/> marks the copies to remove.</summary>
public sealed class DuplicateGroup
{
    public required string Hash { get; init; }
    public required long Size { get; init; }
    public required List<FileItem> Files { get; init; }
    public HashSet<FileItem> Delete { get; } = [];

    public long ReclaimableBytes => Size * (Files.Count - 1);

    /// <summary>Ticks every copy but the one the rule keeps.</summary>
    public void Select(KeepRule rule)
    {
        var keep = DuplicateFinder.ChooseKeeper(Files, rule);
        Delete.Clear();
        foreach (var file in Files.Where(f => f != keep))
            Delete.Add(file);
    }
}

public sealed partial class DuplicateFinder
{
    /// <summary>Bytes hashed in the quick first pass.</summary>
    public const int PartialBytes = 64 * 1024;

    public sealed record Progress(string Stage, int Done, int Total);

    /// <summary>
    /// Finds files with identical contents: same size, then same first 64 KB, then same SHA-256.
    /// Empty files and cloud-only files (whose contents would be downloaded) are ignored.
    /// </summary>
    public static List<DuplicateGroup> Find(IEnumerable<FileItem> files, IProgress<Progress>? progress = null,
        CancellationToken cancel = default)
    {
        var bySize = files.Where(f => f.Size > 0 && !f.IsCloudOnly)
                          .GroupBy(f => f.Size)
                          .Where(g => g.Count() > 1)
                          .ToList();

        // Pass 1: the first 64 KB. For small files this is the whole file.
        var candidates = bySize.SelectMany(g => g).ToList();
        var partial = new List<(string Hash, List<FileItem> Files)>();
        var done = 0;
        foreach (var sizeGroup in bySize)
        {
            var byStart = new Dictionary<string, List<FileItem>>();
            foreach (var file in sizeGroup)
            {
                cancel.ThrowIfCancellationRequested();
                var hash = TryHash(file.FullPath, PartialBytes);
                progress?.Report(new Progress("Comparing the start of each file", ++done, candidates.Count));
                if (hash is null)
                    continue;
                if (!byStart.TryGetValue(hash, out var list))
                    byStart[hash] = list = [];
                list.Add(file);
            }
            partial.AddRange(byStart.Where(kv => kv.Value.Count > 1).Select(kv => (kv.Key, kv.Value)));
        }

        // Pass 2: the whole file, only where pass 1 could not tell them apart.
        var groups = new List<DuplicateGroup>();
        var needFull = partial.Where(p => p.Files[0].Size > PartialBytes).Sum(p => p.Files.Count);
        done = 0;
        foreach (var (startHash, list) in partial)
        {
            if (list[0].Size <= PartialBytes)   // pass 1 already hashed the whole file
            {
                groups.Add(NewGroup(list, startHash));
                continue;
            }
            var byFull = new Dictionary<string, List<FileItem>>();
            foreach (var file in list)
            {
                cancel.ThrowIfCancellationRequested();
                var hash = TryHash(file.FullPath, long.MaxValue);
                progress?.Report(new Progress("Comparing whole files", ++done, needFull));
                if (hash is null)
                    continue;
                if (!byFull.TryGetValue(hash, out var same))
                    byFull[hash] = same = [];
                same.Add(file);
            }
            groups.AddRange(byFull.Where(kv => kv.Value.Count > 1).Select(kv => NewGroup(kv.Value, kv.Key)));
        }
        return [.. groups.OrderByDescending(g => g.ReclaimableBytes)];
    }

    private static DuplicateGroup NewGroup(List<FileItem> files, string hash) =>
        new() { Hash = hash, Size = files[0].Size, Files = [.. files.OrderBy(f => f.Modified)] };

    /// <summary>SHA-256 of the first <paramref name="maxBytes"/> bytes; null when the file can't be read.</summary>
    internal static string? TryHash(string path, long maxBytes)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                                              bufferSize: 1, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            int read;
            while (total < maxBytes &&
                   (read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, maxBytes - total))) > 0)
            {
                sha.AppendData(buffer, 0, read);
                total += read;
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static FileItem ChooseKeeper(IReadOnlyList<FileItem> files, KeepRule rule) => rule switch
    {
        KeepRule.Oldest => files.MinBy(f => f.Modified)!,
        KeepRule.Newest => files.MaxBy(f => f.Modified)!,
        KeepRule.ShortestPath => files.OrderBy(f => f.FullPath.Length).ThenBy(f => f.Modified).First(),
        _ => files.OrderBy(f => CopyPenalty(f.Name)).ThenBy(f => f.Modified).ThenBy(f => f.FullPath.Length).First(),
    };

    /// <summary>0 for a plain name, higher for names that look like copies ("report (2).pdf").</summary>
    public static int CopyPenalty(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var penalty = 0;
        if (NumberedCopy().IsMatch(stem)) penalty += 2;
        if (CopyWord().IsMatch(stem)) penalty += 3;
        return penalty;
    }

    [GeneratedRegex(@"[\s_-]*[\(\[]\d{1,3}[\)\]]$")]                     // "name (1)", "name[2]", "name_(3)"
    private static partial Regex NumberedCopy();

    [GeneratedRegex(@"(^copy of\s)|([\s_-]+copy(\s*\(\d+\))?$)|(\s-\s\w*\s*copy$)", RegexOptions.IgnoreCase)]   // "Copy of x", "x - Copy", "x_copy"
    private static partial Regex CopyWord();
}

/// <summary>Removes files. The window supplies a Recycle Bin version; this one deletes outright.</summary>
public interface IFileRemover
{
    /// <summary>Removes the file, or throws IOException / UnauthorizedAccessException.</summary>
    void Remove(string path);
    string Description { get; }
}

public sealed class PermanentRemover : IFileRemover
{
    public void Remove(string path) => File.Delete(path);
    public string Description => "permanently deleted";
}

public sealed class RemoveResult
{
    public int Removed { get; set; }
    public long Bytes { get; set; }
    public List<MoveFailure> Failures { get; } = [];
}

public static class FileRemoval
{
    /// <summary>Removes the ticked copies, refusing any group where every copy is ticked.</summary>
    public static RemoveResult RemoveDuplicates(IEnumerable<DuplicateGroup> groups, IFileRemover remover,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default)
    {
        var result = new RemoveResult();
        var work = new List<FileItem>();
        foreach (var group in groups)
        {
            if (group.Delete.Count >= group.Files.Count)
            {
                result.Failures.Add(new MoveFailure { Source = group.Files[0].FullPath,
                    Reason = "Every copy in this group was ticked. At least one copy is always kept, so this group was skipped." });
                continue;
            }
            work.AddRange(group.Delete);
        }
        RemoveFiles(work, remover, result, progress, cancel);
        return result;
    }

    public static RemoveResult RemoveFiles(IEnumerable<FileItem> files, IFileRemover remover,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default)
    {
        var result = new RemoveResult();
        RemoveFiles([.. files], remover, result, progress, cancel);
        return result;
    }

    private static void RemoveFiles(List<FileItem> files, IFileRemover remover, RemoveResult result,
        IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        for (var i = 0; i < files.Count; i++)
        {
            if (cancel.IsCancellationRequested)
                break;
            try
            {
                remover.Remove(files[i].FullPath);
                result.Removed++;
                result.Bytes += files[i].Size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                result.Failures.Add(new MoveFailure { Source = files[i].FullPath, Reason = OrganizeExecutor.FriendlyReason(ex) });
            }
            progress?.Report((i + 1, files.Count));
        }
    }

    /// <summary>Removes empty folders (only if still empty).</summary>
    public static RemoveResult RemoveEmptyFolders(IEnumerable<string> folders)
    {
        var result = new RemoveResult();
        foreach (var folder in folders.OrderByDescending(f => f.Length))
        {
            try
            {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    Directory.Delete(folder);
                    result.Removed++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Failures.Add(new MoveFailure { Source = folder, Reason = OrganizeExecutor.FriendlyReason(ex) });
            }
        }
        return result;
    }
}
