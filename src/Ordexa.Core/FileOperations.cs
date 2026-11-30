using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Ordexa.Core;

public enum OperationKind { Move, Copy, Recycle, DeletePermanently }

/// <param name="Target">Move/Copy: the new path. Recycle: the copy stored in the Recycle Bin.</param>
public sealed record FileOperation(OperationKind Kind, string Source, string? Target);

public sealed record OperationBatch(string Description, DateTime Timestamp, IReadOnlyList<FileOperation> Operations)
{
    public bool CanUndo => Operations.Any(o => o.Kind != OperationKind.DeletePermanently);

    /// <summary>False for batches loaded from a damaged or hand-edited history file (missing fields, unknown kinds).</summary>
    public bool IsWellFormed() =>
        Description is not null && Operations is not null && Operations.Count > 0
        && Operations.All(o => o is not null && o.Source is not null && Enum.IsDefined(o.Kind)
                               && (o.Kind == OperationKind.DeletePermanently || o.Target is not null));

    /// <summary>The same batch after a folder was renamed on disk (a destination renamed in Ordexa): paths inside it follow.</summary>
    public OperationBatch WithFolderRenamed(string oldFolder, string newFolder)
    {
        var prefix = oldFolder.TrimEnd('\\') + "\\";
        var replacement = newFolder.TrimEnd('\\') + "\\";
        string? Follow(string? path) =>
            path is not null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? replacement + path[prefix.Length..] : path;
        return this with { Operations = [.. Operations.Select(o => o with { Source = Follow(o.Source)!, Target = Follow(o.Target) })] };
    }
}

public sealed record OperationError(string Path, string Message);

public sealed class OperationResult
{
    public List<FileOperation> Done { get; } = [];
    public List<OperationError> Errors { get; } = [];
    public bool Cancelled { get; set; }
}

public enum ConflictChoice { Replace, KeepBoth, Skip }

/// <summary>
/// File operations that never lose data silently: errors are collected per file,
/// replaced files go to the Recycle Bin, and every change is recorded for undo.
/// </summary>
public static class FileOperations
{
    /// <summary>
    /// Several moves or copies as one operation (rules, sorting by date): each folder gets its own files, and the single
    /// result makes them one history entry, undone together.
    /// </summary>
    public static OperationResult TransferMany(IReadOnlyList<(string Folder, IReadOnlyList<string> Sources)> groups, bool copy,
        Func<string, ConflictChoice> onConflict, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var total = new OperationResult();
        var before = 0;
        foreach (var (folder, sources) in groups)
        {
            var part = Transfer(sources, folder, copy, onConflict, progress is null ? null : new Shifted(progress, before), ct);
            total.Done.AddRange(part.Done);
            total.Errors.AddRange(part.Errors);
            before += sources.Count;
            if (part.Cancelled)
            {
                total.Cancelled = true;
                break;
            }
        }
        return total;
    }

    // Progress of one group, counted after the files of the groups before it.
    private sealed class Shifted(IProgress<double> inner, int before) : IProgress<double>
    {
        public void Report(double value) => inner.Report(before + value);
    }

    /// <summary>Moves or copies files into a folder, asking <paramref name="onConflict"/> when a name is taken.</summary>
    public static OperationResult Transfer(IReadOnlyList<string> sources, string destinationFolder, bool copy,
        Func<string, ConflictChoice> onConflict, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var result = new OperationResult();
        if (CriticalPaths.IsCriticalFolder(destinationFolder))
        {
            result.Errors.AddRange(sources.Select(s => new OperationError(s, Text.Pick(
                $"\"{destinationFolder}\" is a protected Windows or program folder. Ordexa never puts files there.",
                $"\"{destinationFolder}\" é uma pasta protegida do Windows ou de programas. O Ordexa nunca coloca arquivos nela."))));
            return result;
        }
        try
        {
            Directory.CreateDirectory(destinationFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // drive removed, no permission, a file with that name…: nothing can go there
            result.Errors.AddRange(sources.Select(s => new OperationError(s, ex.Message)));
            return result;
        }

        for (var i = 0; i < sources.Count; i++)
        {
            if (ct.IsCancellationRequested)
            {
                result.Cancelled = true;
                break;
            }

            var source = sources[i];
            var reported = 0.0;
            // Inside a big file: how far it got, so the bar moves during a long copy (whole files are reported below).
            void Partial(double fraction)
            {
                if (fraction - reported < 0.01)
                    return;
                reported = fraction;
                progress?.Report(i + fraction);
            }
            try
            {
                var target = Path.Combine(destinationFolder, Path.GetFileName(source));
                EnsureNotCritical(source);
                EnsureNotCritical(target);
                if (SamePath(source, target))
                    continue;
                if (!File.Exists(source))
                    throw new FileNotFoundException(Text.Pick($"\"{Path.GetFileName(source)}\" no longer exists.", $"\"{Path.GetFileName(source)}\" não existe mais."));

                if (File.Exists(target))
                {
                    switch (onConflict(target))
                    {
                        case ConflictChoice.Skip:
                            continue;
                        case ConflictChoice.KeepBoth:
                            target = UniquePath(target);
                            break;
                        case ConflictChoice.Replace:
                            ReplaceInto(source, target, copy, result, Partial, ct);
                            continue;
                    }
                }

                Put(source, target, copy, Partial, ct);
                result.Done.Add(new(copy ? OperationKind.Copy : OperationKind.Move, source, target));
            }
            catch (OperationCanceledException)
            {
                result.Cancelled = true; // stopped inside this file: Windows removed the partial copy, the source is untouched
                break;
            }
            catch (Exception ex)
            {
                // Any failure (not only I/O) is reported for this file: what was already done must still reach the history.
                result.Errors.Add(new(source, ex.Message));
            }
            finally
            {
                progress?.Report(i + 1);
            }
        }
        return result;
    }

    /// <summary>Renames files in place. Safe for swaps and chains (a→b, b→c) because it goes through temporary names.</summary>
    public static OperationResult Rename(IReadOnlyList<(string Source, string NewName)> renames)
    {
        var result = new OperationResult();
        var moves = renames
            .Select(r => (From: r.Source, To: Path.Combine(Path.GetDirectoryName(r.Source)!, r.NewName)))
            .Where(m => !string.Equals(m.From, m.To, StringComparison.Ordinal))
            .ToList();
        MoveMany(moves, result);
        return result;
    }

    public static OperationResult Recycle(IReadOnlyList<string> paths, IProgress<double>? progress = null, CancellationToken ct = default) =>
        ForEach(paths, path =>
        {
            EnsureNotCritical(path);
            return RecycleOne(path);
        }, progress, ct);

    public static OperationResult DeletePermanently(IReadOnlyList<string> paths, IProgress<double>? progress = null, CancellationToken ct = default) =>
        ForEach(paths, path =>
        {
            EnsureNotCritical(path);
            // The user confirmed a permanent delete: a read-only flag must not block it (Explorer behaves the same).
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReadOnly))
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            File.Delete(path);
            return new FileOperation(OperationKind.DeletePermanently, path, null);
        }, progress, ct);

    /// <summary>Reverts a batch: moves go back, copies go to the Recycle Bin, recycled files are restored.</summary>
    public static OperationResult Undo(OperationBatch batch)
    {
        var result = new OperationResult();
        var ops = batch.Operations.Reverse().ToList();

        MoveMany(ops.Where(o => o.Kind == OperationKind.Move).Select(o => (From: o.Target!, To: o.Source)).ToList(), result);

        foreach (var op in ops)
        {
            try
            {
                switch (op.Kind)
                {
                    case OperationKind.Copy:
                        EnsureNotCritical(op.Target!);
                        if (File.Exists(op.Target))
                            RecycleBin.Recycle(op.Target!);
                        result.Done.Add(op); // a copy already deleted by the user is undone too
                        break;
                    case OperationKind.Recycle:
                        EnsureNotCritical(op.Source); // the stored copy lives in $Recycle.Bin; only where it goes back matters
                        RecycleBin.Restore(op.Target!, op.Source);
                        result.Done.Add(op);
                        break;
                }
            }
            catch (Exception ex)
            {
                result.Errors.Add(new(op.Source, ex.Message));
            }
        }
        return result;
    }

    /// <summary>The operations of <paramref name="batch"/> that an undo attempt did not revert (to retry later).</summary>
    public static IReadOnlyList<FileOperation> NotUndone(OperationBatch batch, OperationResult undo)
    {
        // Undo records reverted moves reversed (Target → Source); flip them back to compare with the batch.
        var undone = undo.Done.Select(d => d.Kind == OperationKind.Move ? d with { Source = d.Target!, Target = d.Source } : d).ToHashSet();
        return batch.Operations.Where(o => o.Kind != OperationKind.DeletePermanently && !undone.Contains(o)).ToList();
    }

    /// <summary>"photo.jpg" → "photo (1).jpg", "photo (2).jpg"… until the name is free.</summary>
    public static string UniquePath(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(folder, $"{name} ({n}){ext}");
            if (!File.Exists(candidate))
                return candidate;
        }
    }

    // Windows' own copy engine (what File.Copy and File.Move use), called directly to report progress inside a file and to stop
    // mid-file when cancelled: Windows then deletes the partial copy, and a cancelled move leaves the source where it was.
    private static void Put(string source, string target, bool copy, Action<double>? partial = null, CancellationToken ct = default)
    {
        CopyProgress routine = (total, done, _, _, _, _, _, _, _) =>
        {
            if (ct.IsCancellationRequested)
                return ProgressCancel;
            if (done > 0 && done < total)
                partial?.Invoke((double)done / total);
            return ProgressContinue;
        };
        var ok = copy
            ? CopyFileEx(LongPath(source), LongPath(target), routine, IntPtr.Zero, IntPtr.Zero, CopyFileFailIfExists)
            : MoveFileWithProgress(LongPath(source), LongPath(target), routine, IntPtr.Zero, MoveFileCopyAllowed);
        var error = Marshal.GetLastPInvokeError();
        GC.KeepAlive(routine);
        if (ok)
            return;
        if (error == ErrorRequestAborted)
            throw new OperationCanceledException(ct);
        var message = new Win32Exception(error).Message;
        throw error == ErrorAccessDenied ? new UnauthorizedAccessException(message) : new IOException(message, error);
    }

    // The raw Win32 calls need the \\?\ form for paths over 260 characters (the .NET file APIs add it themselves).
    private static string LongPath(string path)
    {
        var full = Path.GetFullPath(path);
        return full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full
            : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..]
            : @"\\?\" + full;
    }

    private delegate uint CopyProgress(long total, long transferred, long streamSize, long streamTransferred, uint stream, uint reason,
        IntPtr source, IntPtr destination, IntPtr data);

    private const uint ProgressContinue = 0, ProgressCancel = 1, CopyFileFailIfExists = 0x1, MoveFileCopyAllowed = 0x2;
    private const int ErrorAccessDenied = 5, ErrorRequestAborted = 1235;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CopyFileEx(string existing, string target, CopyProgress progress, IntPtr data, IntPtr cancel, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileWithProgress(string existing, string target, CopyProgress progress, IntPtr data, uint flags);

    // The new file comes in under a temporary name first; the old one is only recycled once the new one is safely there.
    private static void ReplaceInto(string source, string target, bool copy, OperationResult result, Action<double> partial, CancellationToken ct)
    {
        var temp = target + ".ordexa-" + Guid.NewGuid().ToString("N")[..8];
        Put(source, temp, copy, partial, ct);
        FileOperation recycled;
        try
        {
            recycled = RecycleOne(target);
        }
        catch
        {
            if (copy) File.Delete(temp); else File.Move(temp, source); // old file kept: take the new one back
            throw;
        }
        result.Done.Add(recycled);
        File.Move(temp, target);
        result.Done.Add(new(copy ? OperationKind.Copy : OperationKind.Move, source, target));
    }

    private static FileOperation RecycleOne(string path)
    {
        var stored = RecycleBin.Recycle(path);
        return stored is null
            ? new(OperationKind.DeletePermanently, path, null)
            : new(OperationKind.Recycle, path, stored);
    }

    private static OperationResult ForEach(IReadOnlyList<string> paths, Func<string, FileOperation> action, IProgress<double>? progress, CancellationToken ct)
    {
        var result = new OperationResult();
        for (var i = 0; i < paths.Count; i++)
        {
            if (ct.IsCancellationRequested)
            {
                result.Cancelled = true;
                break;
            }
            try
            {
                result.Done.Add(action(paths[i]));
            }
            catch (Exception ex)
            {
                result.Errors.Add(new(paths[i], ex.Message));
            }
            progress?.Report(i + 1);
        }
        return result;
    }

    // Two phases (all → temporary names, then temporary → final) so targets freed within the batch can be reused.
    private static void MoveMany(List<(string From, string To)> moves, OperationResult result)
    {
        var staged = new List<(string From, string Temp, string To)>();
        foreach (var (from, to) in moves)
        {
            try
            {
                EnsureNotCritical(from);
                EnsureNotCritical(to);
                var temp = from + ".ordexa-" + Guid.NewGuid().ToString("N")[..8];
                File.Move(from, temp);
                staged.Add((from, temp, to));
            }
            catch (Exception ex)
            {
                result.Errors.Add(new(from, ex.Message));
            }
        }

        foreach (var (from, temp, to) in staged)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Move(temp, to);
                result.Done.Add(new(OperationKind.Move, from, to));
            }
            catch (Exception ex)
            {
                result.Errors.Add(new(from, ex.Message));
                try
                {
                    File.Move(temp, from); // put it back under its original name
                }
                catch (Exception rollback)
                {
                    result.Errors.Add(new(from, $"File kept as \"{temp}\": {rollback.Message}"));
                }
            }
        }
    }

    // Last line of defense: whatever path reaches an operation (a bug, drag and drop, a hand-edited history.json),
    // files Windows and programs need are refused here. The error is reported like any other failed file.
    private static void EnsureNotCritical(string path)
    {
        if (CriticalPaths.IsCritical(path))
            throw new UnauthorizedAccessException(Text.Pick($"\"{Path.GetFileName(path)}\" is a protected Windows or program file. Ordexa never changes it.",
                $"\"{Path.GetFileName(path)}\" é um arquivo protegido do Windows ou de programas. O Ordexa nunca o altera."));
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
