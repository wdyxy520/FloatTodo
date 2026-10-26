using System.Text.Json;
using FloatTodo.Core.Models;
using FloatTodo.Core.Services;
using FloatTodo.ViewModels;
using Xunit;

namespace FloatTodo.Core.Tests;

public class TaskArchiveTests
{
    [Fact]
    public void CompleteAndRestoreHaveOneStateAndPreservePositionAcrossReload()
    {
        var today = new TodayViewModel([new() { Text = "a" }, new() { Text = "b" }, new() { Text = "c" }]);
        today.Memos[1].ToggleArchiveCommand.Execute(null);
        Assert.Equal(["a", "c"], today.VisibleMemos.Select(m => m.Text));
        Assert.Equal(["a", "b", "c"], today.Memos.Select(m => m.Text));
        var loaded = new TodayViewModel(today.Snapshot()) { ShowArchived = true };
        var archived = Assert.Single(loaded.VisibleMemos);
        archived.ToggleArchiveCommand.Execute(null);
        Assert.Empty(loaded.VisibleMemos);
        loaded.ShowArchived = false;
        Assert.Equal(["a", "b", "c"], loaded.VisibleMemos.Select(m => m.Text));
        Assert.False(loaded.Snapshot()[1].IsCompleted);
    }

    [Fact]
    public void AllNotesSupportTimeAndCompletionWithoutModes()
    {
        var today = new TodayViewModel([new() { Text = "note" }]);
        var note = today.Memos[0];
        note.SetCountdown(20, DateTimeOffset.UtcNow);
        note.ToggleArchiveCommand.Execute(null);
        Assert.True(note.IsArchived);
        Assert.True(note.HasTime);
        Assert.True(note.Snapshot().IsCompleted);
        note.ToggleArchiveCommand.Execute(null);
        Assert.Same(note, Assert.Single(today.VisibleMemos));
        Assert.True(note.HasTime);
    }

    [Fact]
    public void BlankNewCardCannotBeCompleted()
    {
        var today = new TodayViewModel([]);
        today.NewMemoCommand.Execute(null);
        var note = today.Memos[0];
        Assert.False(note.ToggleArchiveCommand.CanExecute(null));
        note.Text = "content";
        Assert.True(note.ToggleArchiveCommand.CanExecute(null));
        note.ToggleArchiveCommand.Execute(null);
        Assert.False(note.IsEditing);
        Assert.Empty(today.VisibleMemos);
        Assert.True(note.IsArchived);
    }

    [Fact]
    public void PreviewFiltersExcludeArchivedAndUpdateWhenTimeChanges()
    {
        var today = new TodayViewModel([
            new() { Text = "note" }, new() { Text = "old completed", IsCompleted = true },
            new() { Text = "archived", IsArchived = true, DueDate = new(2026, 10, 3) },
            new() { Text = "timed note", DueDate = new(2026, 10, 3) }
        ]);
        Assert.Equal(["note", "timed note"], today.SavedMemos.Select(m => m.Text));
        today.PreviewContent = PreviewContent.Timed;
        var note = Assert.Single(today.SavedMemos);
        note.ClearTime();
        Assert.Empty(today.SavedMemos);
        note.SetDate(new(2026, 10, 4));
        Assert.Same(note, Assert.Single(today.SavedMemos));
        note.SetArchived(true);
        Assert.Empty(today.SavedMemos);
        note.SetArchived(false);
        Assert.Same(note, Assert.Single(today.SavedMemos));
    }

    [Fact]
    public void ReorderingNotesPreservesHiddenArchiveSlots()
    {
        var today = new TodayViewModel([new() { Text = "a" }, new() { Text = "archived", IsArchived = true }, new() { Text = "b" }]);
        today.MoveMemo(today.VisibleMemos[0], 1);
        Assert.Equal(["b", "archived", "a"], today.Memos.Select(m => m.Text));
        today.Memos[1].SetArchived(false);
        Assert.Equal(["b", "archived", "a"], today.VisibleMemos.Select(m => m.Text));
        Assert.Equal(["b", "archived", "a"], new TodayViewModel(today.Snapshot()).VisibleMemos.Select(m => m.Text));
    }

    [Fact]
    public void ArchivedDueNoteDoesNotRemindUntilRestored()
    {
        var now = DateTimeOffset.UtcNow;
        var today = new TodayViewModel([new() { Text = "note", IsArchived = true, DueAt = now.AddMinutes(-1) }]);
        var note = today.Memos[0];
        Assert.False(note.TryTakeReminder(now));
        Assert.False(note.IsOverdue);
        note.SetArchived(false);
        Assert.True(note.TryTakeReminder(now));
        Assert.False(note.TryTakeReminder(now));
    }

    [Fact]
    public void CompletingAnEditedDueNoteStopsReminderBeforeSaving()
    {
        var now = DateTimeOffset.UtcNow;
        var today = new TodayViewModel([new() { Text = "due note", DueAt = now.AddMinutes(-1) }]);
        var note = today.Memos[0];
        today.Edit(note);
        var reminders = 0;
        today.SaveRequested += () => { if (note.TryTakeReminder(now)) reminders++; };
        note.ToggleArchiveCommand.Execute(null);
        Assert.Equal(0, reminders);
        Assert.True(note.IsArchived);
        Assert.False(note.IsEditing);
    }

    [Fact]
    public void LegacyPreviewCurrentChoiceMapsToAllNotes()
    {
        var today = new TodayViewModel([new() { Text = "note" }, new() { Text = "completed", IsCompleted = true }]);
        var settings = new AppSettings();
        settings.Appearance.PreviewContent = (PreviewContent)1;
        var main = new MainViewModel(today, settings);
        Assert.Equal(PreviewContent.All, main.PreviewContent);
        Assert.Equal("note", Assert.Single(today.SavedMemos).Text);
        main.PreviewContent = PreviewContent.Timed;
        Assert.Empty(today.SavedMemos);
        today.Memos[0].SetCountdown(20, DateTimeOffset.UtcNow);
        Assert.Equal("note", Assert.Single(today.SavedMemos).Text);
    }

    [Fact]
    public void LegacyCompletedRecordsMoveToArchiveWithBackupAndContentIntact()
    {
        WithTemporaryDirectory(directory =>
        {
            var path = Path.Combine(directory, "todos.json");
            const string oldJson = """
                {"Version":3,"Memos":[
                  {"Id":"7732366b-e90f-43c1-87d8-cb3a20cbe2c8","Text":"done","Order":0,"IsCompleted":true,"IsArchived":false,"SupportsCompletion":true},
                  {"Id":"a7718d25-a530-4570-8a00-6e03d91b2158","Text":"note","Order":1,"IsCompleted":false,"SupportsCompletion":false}
                ]}
                """;
            File.WriteAllText(path, oldJson);
            var service = new MemoService(path);
            Assert.True(service.NeedsUpgrade);
            var today = new TodayViewModel(service.GetMemos());
            Assert.Equal("note", Assert.Single(today.VisibleMemos).Text);
            today.ShowArchived = true;
            Assert.Equal("done", Assert.Single(today.VisibleMemos).Text);
            service.Save(today.Snapshot());
            Assert.Equal(oldJson, File.ReadAllText(Assert.Single(Directory.GetFiles(directory, "*.bak"))));
            Assert.False(new MemoService(path).NeedsUpgrade);
            Assert.DoesNotContain("SupportsCompletion", File.ReadAllText(path));
        });
    }

    [Fact]
    public void ArchiveAndPreviewRoundTripWithoutRemovedSettings()
    {
        WithTemporaryDirectory(directory =>
        {
            var path = Path.Combine(directory, "todos.json");
            new MemoService(path).Save([new() { Text = "note", IsArchived = true }]);
            Assert.True(Assert.Single(new MemoService(path).GetMemos()).IsArchived);
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, """
                {"Tasks":{"AutoArchiveCompleted":false},"Appearance":{"PreviewContent":2}}
                """);
            using var settings = new StorageService(settingsPath);
            var values = settings.LoadSettings();
            Assert.Equal(PreviewContent.Timed, values.Appearance.PreviewContent);
            settings.SaveSettingsImmediately(values);
            Assert.DoesNotContain("AutoArchiveCompleted", File.ReadAllText(settingsPath));
            Assert.Equal(PreviewContent.Timed, settings.LoadSettings().Appearance.PreviewContent);
        });
    }

    [Fact]
    public void ClearArchivedRemovesOnlyArchivedMemos()
    {
        var today = new TodayViewModel([
            new() { Text = "active1" },
            new() { Text = "archived1", IsArchived = true },
            new() { Text = "active2" },
            new() { Text = "archived2", IsArchived = true }
        ]);

        var saved = false;
        today.SaveRequested += () => saved = true;

        Assert.Equal(4, today.Memos.Count);
        today.ClearArchived();

        Assert.Equal(2, today.Memos.Count);
        Assert.Equal(new[] { "active1", "active2" }, today.Memos.Select(m => m.Text));
        Assert.True(saved);

        today.ShowArchived = true;
        Assert.Empty(today.VisibleMemos);
        Assert.False(today.HasVisibleMemos);

        today.ShowArchived = false;
        Assert.Equal(2, today.VisibleMemos.Count);
        Assert.True(today.HasVisibleMemos);
    }

    private static void WithTemporaryDirectory(Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "FloatTodo-archive-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try { action(directory); }
        finally { Directory.Delete(directory, true); }
    }
}
