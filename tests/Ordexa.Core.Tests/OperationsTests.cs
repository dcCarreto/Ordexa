namespace Ordexa.Core.Tests;

public sealed class OperationsTests : IDisposable
{
    // Not under %TEMP%: that is inside AppData, which the critical-path guard (rightly) refuses to touch.
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OrdexaTests", Guid.NewGuid().ToString("N"));

    public OperationsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        // Fails while another test class running in parallel still has its folder there: it removes the parent then
        try { Directory.Delete(Path.GetDirectoryName(_root)!); } catch (IOException) { }
    }

    private string P(string relative) => Path.Combine(_root, relative);

    private string Touch(string relative, string content = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P(relative))!);
        File.WriteAllText(P(relative), content);
        return P(relative);
    }

    private static FileItem Item(string path) => FileItem.From(new FileInfo(path));

    [Fact]
    public void Move_and_copy_handle_conflicts_and_undo_restores_everything()
    {
        var a = Touch("a.txt", "new a");
        var b = Touch("b.txt", "b");
        Touch(@"Dest\a.txt", "old a");

        var move = FileOperations.Transfer([a, b], P("Dest"), copy: false, _ => ConflictChoice.Replace);
        Assert.Empty(move.Errors);
        Assert.Equal("new a", File.ReadAllText(P(@"Dest\a.txt")));
        Assert.False(File.Exists(a));

        var undo = FileOperations.Undo(new OperationBatch("move", DateTime.Now, move.Done));
        Assert.Empty(undo.Errors);
        Assert.Equal("new a", File.ReadAllText(a));
        Assert.Equal("b", File.ReadAllText(b));
        Assert.Equal("old a", File.ReadAllText(P(@"Dest\a.txt"))); // replaced file came back from the Recycle Bin
    }

    [Fact]
    public void Paths_over_260_characters_move_copy_and_undo()
    {
        var deep = string.Join('\\', Enumerable.Repeat("a folder name that is quite long", 6));
        var a = Touch($@"{deep}\src\a.txt", "a");
        var b = Touch($@"{deep}\src\b.txt", "b");
        Touch($@"{deep}\dest\b.txt", "old b");
        var dest = P($@"{deep}\dest");
        Assert.True(dest.Length > 260);

        var move = FileOperations.Transfer([a], dest, copy: false, _ => ConflictChoice.Replace);
        Assert.Empty(move.Errors);
        Assert.False(File.Exists(a));
        var copy = FileOperations.Transfer([b], dest, copy: true, _ => ConflictChoice.KeepBoth);
        Assert.Empty(copy.Errors);
        Assert.Equal("b", File.ReadAllText(Path.Combine(dest, "b (1).txt")));

        var undo = FileOperations.Undo(new OperationBatch("move", DateTime.Now, move.Done));
        Assert.Empty(undo.Errors);
        Assert.Equal("a", File.ReadAllText(a));
    }

    [Fact]
    public void KeepBoth_and_skip()
    {
        var a = Touch("a.txt", "new");
        Touch(@"Dest\a.txt", "old");

        var copy = FileOperations.Transfer([a], P("Dest"), copy: true, _ => ConflictChoice.KeepBoth);
        Assert.Equal("new", File.ReadAllText(P(@"Dest\a (1).txt")));

        var skip = FileOperations.Transfer([a], P("Dest"), copy: false, _ => ConflictChoice.Skip);
        Assert.Empty(skip.Done);
        Assert.True(File.Exists(a));

        FileOperations.Undo(new OperationBatch("copy", DateTime.Now, copy.Done));
        Assert.False(File.Exists(P(@"Dest\a (1).txt")));

        // undoing a copy recycles it; purge it so test runs don't fill the real Recycle Bin
        var stored = RecycleBin.FindStoredCopy(P(@"Dest\a (1).txt"));
        Assert.NotNull(stored);
        File.Delete(stored);
        File.Delete(Path.Combine(Path.GetDirectoryName(stored)!, "$I" + Path.GetFileName(stored)[2..]));
    }

    [Fact]
    public void Replace_never_discards_the_old_file_when_the_new_one_cannot_come_in()
    {
        var a = Touch("a.txt", "new");
        var old = Touch(@"Dest\a.txt", "old");

        // the file being replaced is open in another program: nothing changes
        using (File.Open(old, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var locked = FileOperations.Transfer([a], P("Dest"), copy: false, _ => ConflictChoice.Replace);
            Assert.Single(locked.Errors);
            Assert.Empty(locked.Done);
        }
        Assert.Equal("new", File.ReadAllText(a));
        Assert.Equal("old", File.ReadAllText(old));
        Assert.Single(Directory.GetFiles(P("Dest"))); // no temporary file left behind

        // the source vanished: the conflict is not even asked and the old file stays
        File.Delete(a);
        var missing = FileOperations.Transfer([a], P("Dest"), copy: false, _ => throw new InvalidOperationException("must not ask"));
        Assert.Single(missing.Errors);
        Assert.Equal("old", File.ReadAllText(old));
    }

    [Fact]
    public void Failed_undo_can_be_retried_with_what_was_left()
    {
        var a = Touch("a.txt", "mine");
        var b = Touch("b.txt", "b");
        var move = FileOperations.Transfer([a, b], P("Dest"), copy: false, _ => ConflictChoice.Skip);
        var batch = new OperationBatch("move", DateTime.Now, move.Done);

        File.WriteAllText(a, "someone else's"); // the original name is taken again
        var first = FileOperations.Undo(batch);
        Assert.Single(first.Errors);
        Assert.Equal("b", File.ReadAllText(b)); // the rest was undone
        Assert.Equal("someone else's", File.ReadAllText(a)); // nothing overwritten

        var left = FileOperations.NotUndone(batch, first);
        Assert.Equal(P(@"Dest\a.txt"), Assert.Single(left).Target);

        File.Delete(a);
        Assert.Empty(FileOperations.Undo(batch with { Operations = left }).Errors);
        Assert.Equal("mine", File.ReadAllText(a));
    }

    [Fact]
    public void Cancel_stops_between_files_and_keeps_what_was_done_undoable()
    {
        var files = Enumerable.Range(1, 5).Select(i => Touch($"f{i}.txt")).ToList();
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(n => { if (n == 2) cts.Cancel(); });

        var result = FileOperations.Transfer(files, P("Dest"), copy: true, _ => ConflictChoice.Skip, progress, cts.Token);
        Assert.True(result.Cancelled);
        Assert.Equal(2, result.Done.Count);
        Assert.Equal(2, Directory.GetFiles(P("Dest")).Length);

        FileOperations.Undo(new OperationBatch("copy", DateTime.Now, result.Done));
        Assert.Empty(Directory.GetFiles(P("Dest")));
        foreach (var op in result.Done) // purge the recycled copies (keep the real Recycle Bin clean)
        {
            var stored = RecycleBin.FindStoredCopy(op.Target!);
            if (stored is null) continue;
            File.Delete(stored);
            File.Delete(Path.Combine(Path.GetDirectoryName(stored)!, "$I" + Path.GetFileName(stored)[2..]));
        }
    }

    // Progress<T> posts to the thread pool; the test needs the callback to run inline.
    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    [Fact]
    public void Big_file_reports_progress_inside_it_and_cancel_stops_mid_file_without_leaving_half_a_file()
    {
        // Real data: a file grown with SetLength is unwritten space that Windows copies at once, with no progress in between.
        var big = P("big.bin");
        var chunk = new byte[4 * 1024 * 1024];
        new Random(1).NextBytes(chunk);
        using (var f = File.Create(big))
            for (var i = 0; i < 64; i++)
                f.Write(chunk);
        var small = Touch("small.txt");
        using var cts = new CancellationTokenSource();
        var reports = new List<double>();
        var progress = new SyncProgress(v => { reports.Add(v); if (v is > 1.0 and < 2.0) cts.Cancel(); });

        // small.txt first (one whole file), then cancel while big.bin is halfway
        var result = FileOperations.Transfer([small, big], P("Dest"), copy: true, _ => ConflictChoice.Skip, progress, cts.Token);

        Assert.True(result.Cancelled);
        Assert.Empty(result.Errors);
        Assert.Equal(P(@"Dest\small.txt"), Assert.Single(result.Done).Target);
        Assert.Contains(reports, v => v is > 1.0 and < 2.0);
        Assert.False(File.Exists(P(@"Dest\big.bin")));
        Assert.Equal(64L * chunk.Length, new FileInfo(big).Length);
        // shortcut: a cancelled move to another drive (same engine) is only checked in the sandbox (08-drives), which has a second drive.
    }

    [Fact]
    public void Unexpected_error_on_one_file_keeps_what_was_already_done()
    {
        var a = Touch("a.txt");
        var b = Touch("b.txt");
        Touch(@"Dest\b.txt");
        var result = FileOperations.Transfer([a, b], P("Dest"), copy: false, _ => throw new InvalidOperationException("dialog failed"));
        Assert.Equal(P(@"Dest\a.txt"), Assert.Single(result.Done).Target);
        Assert.Equal(b, Assert.Single(result.Errors).Path);
    }

    [Fact]
    public void History_follows_a_renamed_folder()
    {
        var batch = new OperationBatch("move", DateTime.Now,
        [
            new(OperationKind.Move, @"C:\in\a.txt", @"D:\Sorted\a.txt"),
            new(OperationKind.Move, @"C:\in\b.txt", @"D:\SortedOld\b.txt"), // same prefix, other folder: untouched
            new(OperationKind.Recycle, @"D:\sorted\c.txt", @"D:\$Recycle.Bin\S-1\$Rabc.txt"),
        ]);
        var renamed = batch.WithFolderRenamed(@"D:\Sorted\", @"D:\Done");
        Assert.Equal([@"D:\Done\a.txt", @"D:\SortedOld\b.txt", @"D:\$Recycle.Bin\S-1\$Rabc.txt"], renamed.Operations.Select(o => o.Target));
        Assert.Equal(@"D:\Done\c.txt", renamed.Operations[2].Source);
        Assert.Equal(@"C:\in\a.txt", renamed.Operations[0].Source);
    }

    [Theory]
    [InlineData("photo.dll")]
    [InlineData("link.lnk")]
    [InlineData("desktop.ini")]
    public void Rename_to_a_windows_file_name_is_refused_up_front(string name) =>
        Assert.NotNull(BatchRenamer.ValidateFileName(name));

    [Fact]
    public void Unusable_destination_reports_every_file()
    {
        var a = Touch("a.txt");
        var blocker = Touch("not-a-folder"); // a file where the folder should be
        var result = FileOperations.Transfer([a, P("b.txt")], blocker, copy: false, _ => ConflictChoice.Skip);
        Assert.Equal(2, result.Errors.Count);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void Missing_source_is_reported_without_stopping_the_batch()
    {
        var b = Touch("b.txt");
        var result = FileOperations.Transfer([P("missing.txt"), b], P("Dest"), copy: false, _ => ConflictChoice.Skip);
        Assert.Single(result.Errors);
        Assert.True(File.Exists(P(@"Dest\b.txt")));
    }

    [Fact]
    public void Rename_supports_swaps_and_undo()
    {
        var one = Touch("1.txt", "one");
        var two = Touch("2.txt", "two");

        var result = FileOperations.Rename([(one, "2.txt"), (two, "1.txt")]);
        Assert.Empty(result.Errors);
        Assert.Equal("one", File.ReadAllText(two));
        Assert.Equal("two", File.ReadAllText(one));

        FileOperations.Undo(new OperationBatch("rename", DateTime.Now, result.Done));
        Assert.Equal("one", File.ReadAllText(one));
    }

    [Fact]
    public void Recycle_then_undo_restores_the_file()
    {
        var a = Touch("a.txt", "keep me");
        var result = FileOperations.Recycle([a]);
        Assert.Equal(OperationKind.Recycle, Assert.Single(result.Done).Kind);
        Assert.False(File.Exists(a));

        var undo = FileOperations.Undo(new OperationBatch("delete", DateTime.Now, result.Done));
        Assert.Empty(undo.Errors);
        Assert.Equal("keep me", File.ReadAllText(a));
    }

    [Fact]
    public void Delete_permanently_cannot_be_undone()
    {
        var readOnly = Touch("a.txt");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var result = FileOperations.DeletePermanently([readOnly]);
        Assert.Empty(result.Errors);
        Assert.False(File.Exists(readOnly));
        Assert.False(new OperationBatch("delete", DateTime.Now, result.Done).CanUndo);
    }

    [Fact]
    public void Batch_rename_applies_tokens_and_options()
    {
        var a = Touch("Beach Day.JPG");
        var b = Touch("city.jpg");
        File.SetLastWriteTime(a, new DateTime(2024, 3, 9));
        File.SetLastWriteTime(b, new DateTime(2024, 3, 10));

        var preview = BatchRenamer.Preview([Item(a), Item(b)],
            new RenameOptions(Pattern: "Trip_{date}_{n:000}_{name}", Find: " ", Replace: "-", Case: TextCase.Lower, StartNumber: 7));

        Assert.Equal(["trip_2024-03-09_007_beach-day.JPG", "trip_2024-03-10_008_city.jpg"], preview.Select(p => p.NewName));
        Assert.All(preview, p => Assert.Null(p.Error));
    }

    [Fact]
    public void Batch_rename_flags_invalid_duplicate_and_existing_names()
    {
        var a = Touch("a.txt");
        var b = Touch("b.txt");
        Touch("taken.txt");

        Assert.All(BatchRenamer.Preview([Item(a), Item(b)], new RenameOptions(Pattern: "same")), p => Assert.Equal("Duplicate name.", p.Error));
        Assert.Equal("A file with this name already exists.", BatchRenamer.Preview([Item(a)], new RenameOptions(Pattern: "taken")).Single().Error);
        Assert.Equal("Contains invalid characters.", BatchRenamer.Preview([Item(a)], new RenameOptions(Pattern: "a?b")).Single().Error);
        Assert.Equal("Reserved name.", BatchRenamer.Preview([Item(a)], new RenameOptions(Pattern: "con")).Single().Error);
        Assert.Equal("Invalid regular expression.", BatchRenamer.Preview([Item(a)], new RenameOptions(Find: "(", UseRegex: true)).Single().Error);
        // renaming into a name another file in the same batch is giving up is fine
        Assert.All(BatchRenamer.Preview([Item(a), Item(b)], new RenameOptions(Pattern: "{name}x")), p => Assert.Null(p.Error));
        // half-typed format strings are reported, not thrown
        Assert.Equal("Invalid number or date format.", BatchRenamer.Preview([Item(a)], new RenameOptions(Pattern: "{date:%}")).Single().Error);
        // an unchanged ".env" (no base name) must not block the batch; an emptied pattern still does
        Assert.Null(BatchRenamer.Preview([Item(Touch(".env")), Item(a)], new RenameOptions()).First().Error);
        Assert.Equal("Name is empty.", BatchRenamer.Preview([Item(a)], new RenameOptions(Pattern: "")).Single().Error);
    }

    [Fact]
    public void Json_store_round_trips_and_survives_corruption()
    {
        var path = P(@"cfg\settings.json");
        JsonStore.Save(path, new AppSettings { ScanFolders = [@"D:\Stuff"] });
        Assert.Equal([@"D:\Stuff"], JsonStore.Load<AppSettings>(path).ScanFolders);

        // history survives a restart, so undo still works after reopening the app
        var historyPath = P(@"cfg\history.json");
        var batch = new OperationBatch("move", new DateTime(2026, 1, 2), [new FileOperation(OperationKind.Move, @"C:\a.txt", @"D:\a.txt")]);
        JsonStore.Save(historyPath, new List<OperationBatch> { batch });
        var loaded = Assert.Single(JsonStore.Load<List<OperationBatch>>(historyPath));
        Assert.Equal(batch.Description, loaded.Description);
        Assert.Equal(batch.Operations, loaded.Operations);

        File.WriteAllText(path, "{ not json");
        Assert.Empty(JsonStore.Load<AppSettings>(path).ScanFolders);
        Assert.True(File.Exists(path + ".bak"));

        // locked by another program: defaults instead of a crash
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Empty(JsonStore.Load<AppSettings>(path).ScanFolders);
    }

    [Fact]
    public void Hand_edited_history_entries_are_recognized_as_damaged()
    {
        var path = P("history.json");
        File.WriteAllText(path, """
            [null,
             {"Description": "ok", "Timestamp": "2026-01-01T00:00:00", "Operations": [{"Kind": 0, "Source": "C:\\a", "Target": "C:\\b"}]},
             {"Description": "no ops", "Timestamp": "2026-01-01T00:00:00", "Operations": null},
             {"Description": "null op", "Timestamp": "2026-01-01T00:00:00", "Operations": [null]},
             {"Description": "move without target", "Timestamp": "2026-01-01T00:00:00", "Operations": [{"Kind": 0, "Source": "C:\\a", "Target": null}]},
             {"Description": "unknown kind", "Timestamp": "2026-01-01T00:00:00", "Operations": [{"Kind": 99, "Source": "C:\\a", "Target": "C:\\b"}]}]
            """);
        var good = JsonStore.Load<List<OperationBatch?>>(path).Where(b => b?.IsWellFormed() == true).ToList();
        Assert.Equal("ok", Assert.Single(good)!.Description);
    }
}
