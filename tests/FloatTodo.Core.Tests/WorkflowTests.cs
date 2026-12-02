using FloatTodo.Core.Models;
using FloatTodo.Core.Services;
using FloatTodo.ViewModels;
using Xunit;

namespace FloatTodo.Core.Tests;

public class WorkflowTests
{
    private static TodayViewModel Board(params string[] titles) => new(titles.Select(t => new Memo { Text = t }));

    [Fact]
    public void ArchiveUndoPreservesDatesAndUnknownLegacyArchiveTime()
    {
        var board = Board("one", "two");
        var task = board.Memos[0];
        task.SetDate(new DateOnly(2031, 5, 1));
        task.SetArchived(true);
        Assert.NotNull(task.ArchivedAt);
        Assert.Equal(UndoOperation.Archive, board.LastOperation);
        board.UndoCommand.Execute(null);
        Assert.Null(task.ArchivedAt);
        Assert.False(task.IsArchived);
        Assert.Equal(new DateOnly(2031, 5, 1), task.DueDate);
        var legacy = new TodayViewModel([new Memo { Text = "old", IsCompleted = true }]);
        legacy.Memos[0].SetArchived(false);
        legacy.UndoCommand.Execute(null);
        Assert.True(legacy.Memos[0].IsArchived);
        Assert.Null(legacy.Memos[0].ArchivedAt);
    }

    [Fact]
    public void UndoDeleteUsesSurvivingNeighborsAfterAnotherInsertion()
    {
        var board = Board("a", "b", "c");
        var removed = board.Memos[1];
        removed.SetCountdown(10, DateTimeOffset.Now);
        removed.DeleteCommand.Execute(null);
        board.NewMemoCommand.Execute(null);
        board.EditingMemo!.Text = "new";
        board.EditingMemo.SubmitEdit();
        board.UndoCommand.Execute(null);
        Assert.Equal(["new","a","b","c"], board.Snapshot().OrderBy(m => m.Order).Select(m => m.Text));
        Assert.Equal(removed.Id, board.Memos[2].Id);
        Assert.Equal(10, board.Memos[2].CountdownMinutes);
    }

    [Fact]
    public void QueryIsScopedAndMovingFilteredRowsCannotRewriteTheList()
    {
        var board = Board("Monday review","filed REVIEW","other");
        board.Memos[1].SetArchived(true);
        board.Query = "review";
        Assert.Single(board.VisibleMemos);
        board.SearchBoth = true;
        Assert.Equal(2, board.VisibleMemos.Count);
        board.MoveMemo(board.Memos[0], 1);
        board.SyncSavedMemosOrder();
        Assert.Equal(["Monday review","filed REVIEW","other"],board.Memos.Select(m => m.Text));
        board.ShowArchived = true;
        board.SearchBoth = false;
        Assert.Equal("filed REVIEW", Assert.Single(board.VisibleMemos).Text);
    }

    [Fact]
    public void NextViewCombinesOneFocusAndTwoDistinctDeadlinesInManualTieOrder()
    {
        var board = Board("later","focus","early A","early B","untimed");
        board.PreviewContent = PreviewContent.Next;
        Assert.Equal("later", Assert.Single(board.SavedMemos).Text);
        var now = DateTimeOffset.Now;
        board.Memos[0].SetDeadline(now.AddDays(2));
        board.Memos[2].SetDeadline(now);
        board.Memos[3].SetDeadline(now);
        board.Memos[1].FocusTaskCommand.Execute(null);
        Assert.Equal(["focus","early A","early B"],board.SavedMemos.Select(m => m.Text));
        board.Memos[2].FocusTaskCommand.Execute(null);
        Assert.Equal(["early A","early B","later"],board.SavedMemos.Select(m => m.Text));
        Assert.Equal(["later","focus","early A","early B","untimed"],board.Memos.Select(m => m.Text));
        var restored = new TodayViewModel(board.Snapshot()) { PreviewContent = PreviewContent.Next };
        Assert.Equal("early A", restored.SavedMemos[0].Text);
    }

    [Fact]
    public void SnoozeSurvivesRestartAndOnlyTheCurrentDeliveryCanComplete()
    {
        var board = Board("call");
        var task = board.Memos[0];
        var now = DateTimeOffset.Now;
        task.SetDeadline(now.AddHours(-2));
        Assert.True(task.TryTakeReminder(now));
        var oldToken = task.ReminderToken!.Value;
        Assert.True(task.SnoozeReminder(oldToken, now));
        Assert.False(task.SnoozeReminder(oldToken, now.AddSeconds(1)));
        var loaded = new TodayViewModel(board.Snapshot());
        task = loaded.Memos[0];
        Assert.Equal(now.AddHours(-2), task.DueAt);
        Assert.False(task.TryTakeReminder(now.AddMinutes(9)));
        Assert.True(task.TryTakeReminder(now.AddMinutes(10)));
        var token = task.ReminderToken!.Value;
        Assert.False(task.CompleteReminder(oldToken));
        Assert.True(task.CompleteReminder(token));
        loaded.UndoCommand.Execute(null);
        Assert.False(task.CompleteReminder(token));
        Assert.False(task.IsArchived);
    }

    [Fact]
    public void UndoScheduleRestoresThePreviousReminderClaim()
    {
        var board = Board("call");
        var now = DateTimeOffset.Now;
        var task = board.Memos[0];
        task.SetDeadline(now.AddMinutes(-1));
        task.TryTakeReminder(now);
        task.SnoozeReminder(task.ReminderToken!.Value, now);
        task.SetCountdown(30, now);
        board.UndoCommand.Execute(null);
        Assert.Equal(now.AddMinutes(10),task.ReminderAt);
        Assert.Equal(now.AddMinutes(-1),task.Deadline);
        Assert.Null(task.CountdownMinutes);
        Assert.False(task.TryTakeReminder(now));
    }

    [Theory]
    [InlineData("prefix:a\n b\n\nc",7,7,"prefix:","a","b","c")]
    [InlineData("a\nb\nc",0,5,"a","b","c")]
    public void ExplicitSplitIsOneUndoAndPreservesOtherText(string full, int start, int length, params string[] result)
    {
        var board = Board(full);
        var source = board.Memos[0];
        Assert.True(board.SplitPaste(source, full, start, length));
        Assert.Equal(result, board.Snapshot().Select(m => m.Text));
        board.UndoCommand.Execute(null);
        Assert.Same(source, Assert.Single(board.Memos));
        Assert.Equal(full, source.Text);
    }

    [Fact]
    public void StaleSplitDoesNotOverwriteLaterTyping()
    {
        var board = Board("a\nb");
        var source = board.Memos[0];
        source.Text += "!";
        Assert.False(board.SplitPaste(source, "a\nb", 0, 3));
        Assert.True(board.SplitPaste(source, "a\nb!", 0, 4));
        board.Memos[1].Text = "updated";
        Assert.False(board.UndoCommand.CanExecute(null));
    }

    [Fact]
    public void JsonBackupRoundTripsUnicodeAndMergeRetainsConflictingLocalEdits()
    {
        var board = Board("第一行\n第二行","📌");
        var due = DateTimeOffset.Now.AddDays(3);
        board.Memos[0].SetDeadline(due);
        board.Memos[0].FocusTaskCommand.Execute(null);
        board.Memos[1].SetArchived(true);
        var markdown = MemoService.ExportMarkdown(board.Snapshot(), "记事", "归档");
        Assert.Contains("- [ ] 第一行\n  第二行", markdown);
        Assert.Contains("- [x] 📌", markdown);
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, MemoService.ExportJson(board.Snapshot()));
            var imported = new MemoService(path).GetMemos();
            Assert.True(MemoService.HasSameContent(board.Snapshot()[0], imported[0]));
            board.Memos[0].Text = "local edit";
            Assert.False(MemoService.HasSameContent(board.Snapshot()[0], imported[0]));
            board.Memos[1].DeleteCommand.Execute(null);
            Assert.Equal(1, board.MergeBackup(imported));
            Assert.False(board.UndoCommand.CanExecute(null));
            Assert.Equal(0, board.MergeBackup(imported));
            Assert.Equal("local edit", board.Memos[0].Text);
            Assert.Equal(imported[1].ArchivedAt, board.Memos[1].ArchivedAt);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("alt + CTRL + n","Ctrl+Alt+N")]
    [InlineData("CTRL+SHIFT+9","Ctrl+Shift+9")]
    [InlineData("N",null)]
    [InlineData("Ctrl+Alt+",null)]
    [InlineData("Alt+Alt+Q",null)]
    [InlineData("Shift+A",null)]
    public void ShortcutValidationAndNormalization(string text, string? expected)
    {
        Assert.Equal(expected != null, ShortcutChord.TryParse(text,out var chord));
        if (expected != null) Assert.Equal(expected,chord.ToString());
    }
}
