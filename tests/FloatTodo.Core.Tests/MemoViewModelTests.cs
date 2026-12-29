using FloatTodo.Core.Models;
using FloatTodo.ViewModels;
using Xunit;

namespace FloatTodo.Core.Tests;

public class MemoViewModelTests
{
    [Fact]
    public void SwitchingCardsPreservesMixedLineEndingsAndUnicode()
    {
        const string text = "一\r\n二\n\n📌 https://example.org 之后\r尾行";
        var today = new TodayViewModel([new() { Text = text }, new() { Text = "short" }]);
        var first = today.Memos[0];
        today.Edit(first);
        today.Edit(today.Memos[1]);
        Assert.Equal("一\r二\r\r📌 https://example.org 之后\r尾行", first.EditorText);
        var saved = today.Snapshot();
        Assert.Equal(text, saved[0].Text);
    }

    [Fact]
    public void CompletingArchivesWithoutReorderingAndRestoringKeepsOriginalPosition()
    {
        var today = new TodayViewModel([new() { Text = "a" }, new() { Text = "b" }, new() { Text = "c" }]);
        var first = today.Memos[0];
        var moves = 0;
        today.Memos.CollectionChanged += (_, e) => { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Move) moves++; };
        first.SetArchived(true);
        Assert.Equal(["b", "c"], today.VisibleMemos.Select(i => i.Text));
        Assert.Equal(0, moves);
        var reloaded = new TodayViewModel(today.Snapshot());
        reloaded.Memos.Single(i => i.Text == "a").SetArchived(false);
        Assert.Equal(["a", "b", "c"], reloaded.Memos.Select(i => i.Text));
    }
    [Fact]
    public void EditingOneCardClosesPreviousAndSnapshotIsDetached()
    {
        var today = new TodayViewModel([new() { Text = "original" }, new() { Text = "other" }]);
        today.Edit(today.Memos[0]);
        var snapshot = today.Snapshot();
        today.Memos[0].Text = "changed";
        today.Edit(today.Memos[1]);
        Assert.False(today.Memos[0].IsEditing);
        Assert.True(today.Memos[1].IsEditing);
        Assert.Equal("original", snapshot[0].Text);
    }
    [Fact]
    public void MoveMemoReordersAndPersistsOrder()
    {
        var today = new TodayViewModel([new() { Text = "1" }, new() { Text = "2" }, new() { Text = "3" }]);
        today.MoveMemo(today.Memos[0], 2);
        Assert.Equal(["2", "3", "1"], new TodayViewModel(today.Snapshot()).Memos.Select(m => m.Text));
    }
    [Fact]
    public void DraggingCanReorderArchiveAndPersistsOrder()
    {
        var today = new TodayViewModel([new() { Text = "a", IsArchived = true }, new() { Text = "b", IsArchived = true }, new() { Text = "done", IsArchived = true }]) { ShowArchived = true };
        today.VisibleMemos.Move(2, 0);
        today.SyncSavedMemosOrder();
        Assert.Equal(["done", "a", "b"], new TodayViewModel(today.Snapshot()).Memos.Select(m => m.Text));
    }
    [Fact]
    public void RestoringAfterDraggingKeepsHiddenArchiveSlot()
    {
        var today = new TodayViewModel([new() { Text = "a" }, new() { Text = "b", IsCompleted = true }, new() { Text = "c" }]);
        today.MoveMemo(today.Memos[0], 1);
        today.Memos.Single(m => m.Text == "b").SetArchived(false);
        Assert.Equal(["c", "b", "a"], today.Memos.Select(m => m.Text));
    }
    [Fact]
    public void NewMemoIsCreatedInEditingState()
    {
        var today = new TodayViewModel([]);
        today.NewMemoCommand.Execute(null);
        var memo = Assert.Single(today.Memos);
        Assert.True(memo.IsEditing);
        Assert.True(memo.IsEmptyNew);
    }

    [Fact]
    public void SnapshotsSkipOnlyEmptyNewDraftsAndNewRequestsIdentifyTheSameEditor()
    {
        var today = new TodayViewModel([new() { Text = "" }]);
        var requests = new List<MemoViewModel>();
        today.NewEditorRequested += requests.Add;
        today.NewMemoCommand.Execute(null);
        today.NewMemoCommand.Execute(null);
        Assert.Equal(2, requests.Count);
        Assert.Same(requests[0], requests[1]);
        Assert.Same(requests[0], today.EditingMemo);
        Assert.Equal(today.Memos[1].Id, Assert.Single(today.Snapshot()).Id);
        requests[0].EditorText = "a\rb";
        Assert.Equal("a\nb", today.Snapshot()[0].Text);
    }
    [Fact]
    public void ConsecutiveAddReusesEmptyMemoAndTriggersFeedback()
    {
        var today = new TodayViewModel([]);
        today.NewMemoCommand.Execute(null);
        var memo = today.Memos[0];
        var feedback = false;
        memo.ReuseFeedbackRequested += () => feedback = true;
        today.NewMemoCommand.Execute(null);
        Assert.Same(memo, Assert.Single(today.Memos));
        Assert.True(feedback);
    }
    [Theory]
    [InlineData("")]
    [InlineData(" \t\r\n　")]
    public void EmptyNewTaskIsDiscarded(string text)
    {
        var today = new TodayViewModel([]);
        today.NewMemoCommand.Execute(null);
        today.Memos[0].Text = text;
        today.FinishEditingExcept();
        Assert.Empty(today.Snapshot());
        Assert.False(today.IsEditing);
    }
    [Fact]
    public void ClearingExistingTaskDoesNotDeleteIt()
    {
        var today = new TodayViewModel([new() { Text = "old" }]);
        var task = today.Memos[0];
        today.Edit(task); task.Text = ""; task.FinishEdit();
        Assert.Same(task, Assert.Single(today.Memos));
    }
    [Fact]
    public void SaveAndAddAnotherCreatesSeparateTask()
    {
        var today = new TodayViewModel([]);
        today.NewMemoCommand.Execute(null);
        var first = today.Memos[0]; first.Text = "first";
        first.FinishEdit(); first.RequestNextTask();
        Assert.Equal(2, today.Memos.Count);
        Assert.True(today.Memos[0].IsEditing);
        Assert.False(first.IsEditing);
    }
    [Fact]
    public void TextBoxNewlineNormalizationDoesNotTriggerAnUnnecessarySave()
    {
        var today = new TodayViewModel([new() { Text = "title\nbody" }]);
        var saves = 0;
        today.SaveRequested += () => saves++;
        today.Memos[0].Text = "title\rbody";
        Assert.Equal(0, saves);
        Assert.Equal("title\nbody", today.Memos[0].Text);
    }
    [Theory]
    [InlineData("\rtitle")]
    [InlineData("ti\rtle")]
    [InlineData("title\r")]
    [InlineData("title\r\r")]
    [InlineData("title\rbody\rtail")]
    public void EditorNewlineRoundTripDoesNotReplaceTextOrRecreateEditingCard(string editorText)
    {
        var today = new TodayViewModel([new() { Text = "title" }]);
        var task = today.Memos[0];
        today.Edit(task);
        var collectionChanges = 0;
        today.VisibleMemos.CollectionChanged += (_, _) => collectionChanges++;

        task.EditorText = editorText;

        // The binding reads back the exact native TextBox value, so it has no
        // replacement to apply that would reset the insertion point.
        Assert.Equal(editorText, task.EditorText);
        Assert.Equal(editorText.Replace('\r', '\n'), task.Snapshot().Text);
        Assert.True(task.IsEditing);
        Assert.Same(task, Assert.Single(today.VisibleMemos));
        Assert.Equal(0, collectionChanges);
    }
    [Fact]
    public void StoredTextChangesNotifyTheEditorWithNativeNewlines()
    {
        var task = Task();
        var notifications = new List<string?>();
        task.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);
        task.Text = "first\r\nsecond\nthird";

        Assert.Equal("first\rsecond\rthird", task.EditorText);
        Assert.Equal("first\nsecond\nthird", task.Text);
        Assert.Contains(nameof(MemoViewModel.EditorText), notifications);
    }
    [Theory]
    [InlineData("first\nsecond")]
    [InlineData("first\rsecond")]
    [InlineData("first\r\nsecond")]
    public void ExistingLineEndingsDisplayAsOneEditorLineBreak(string storedText)
    {
        var today = new TodayViewModel([new() { Text = storedText }]);
        Assert.Equal("first\rsecond", today.Memos[0].EditorText);
    }
    [Fact]
    public void CountdownAndAbsoluteDeadlineUseSameDueInstantAndReplaceEachOther()
    {
        var start = DateTimeOffset.Parse("2026-10-02T12:00:00+08:00");
        var task = Task();
        task.SetCountdown(20, start);
        Assert.Equal(start.AddMinutes(20), task.Deadline);
        Assert.Equal(20, task.CountdownMinutes);
        task.SetDate(new(2026, 10, 3), start);
        Assert.Null(task.DueAt); Assert.Null(task.CountdownMinutes);
        task.SetDeadline(start.AddHours(1), start);
        Assert.Null(task.DueDate); Assert.Null(task.CountdownMinutes);
        Assert.Equal(start.AddHours(1), task.Deadline);
    }
    [Fact]
    public void DueReminderIsOnceAndPersistedAcrossRestart()
    {
        var start = DateTimeOffset.Parse("2026-10-02T12:00:00Z");
        var task = Task(); task.SetCountdown(20, start);
        Assert.False(task.TryTakeReminder(start.AddMinutes(19)));
        Assert.True(task.TryTakeReminder(start.AddMinutes(20)));
        Assert.False(task.TryTakeReminder(start.AddDays(1)));
        var reloaded = new TodayViewModel([task.Snapshot()]).Memos[0];
        Assert.False(reloaded.TryTakeReminder(start.AddDays(2)));
        reloaded.SetCountdown(20, start.AddDays(2));
        Assert.True(reloaded.TryTakeReminder(start.AddDays(2).AddMinutes(20)));
    }
    [Fact]
    public void CompletedAndClearedTasksDoNotRemind()
    {
        var now = DateTimeOffset.Parse("2026-10-02T12:00:00Z");
        var task = Task(); task.SetCountdown(1, now);
        task.SetArchived(true);
        Assert.False(task.TryTakeReminder(now.AddHours(1)));
        task.SetArchived(false);
        Assert.True(task.TryTakeReminder(now.AddHours(1)));
        task.SetCountdown(1, now); task.ClearTime();
        Assert.False(task.HasTime);
        Assert.False(task.TryTakeReminder(now.AddDays(1)));
    }
    [Fact]
    public void RefreshingClockDoesNotSaveOrReorderAndPreviewIncludesAllTasks()
    {
        var today = new TodayViewModel([new() { Text = "timed" }, new() { Text = "plain" }, new() { Text = "done", IsCompleted = true }]);
        var timed = today.Memos[0];
        var now = DateTimeOffset.Parse("2026-10-02T12:00:00Z");
        timed.SetCountdown(20, now);
        var saves = 0; today.SaveRequested += () => saves++;
        timed.RefreshTime(now.AddMinutes(1));
        timed.RefreshTime(now.AddMinutes(2));
        Assert.Equal(0, saves);
        Assert.Equal(["timed", "plain"], today.SavedMemos.Select(m => m.Text));
    }
    [Fact]
    public void SleepOrClosedAppCatchesUpWithoutResettingCountdown()
    {
        var now = DateTimeOffset.Parse("2026-10-02T12:00:00Z");
        var task = Task(); task.SetCountdown(20, now);
        var reloaded = new TodayViewModel([task.Snapshot()]).Memos[0];
        Assert.Equal(now.AddMinutes(20), reloaded.Deadline);
        Assert.True(reloaded.TryTakeReminder(now.AddHours(3)));
    }
    [Fact]
    public void TimeDisplayIsLocalizedAndMarksOverdue()
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var now = DateTimeOffset.Parse("2026-10-02T12:00:00Z");
            var task = Task(); task.SetCountdown(20, now);
            System.Globalization.CultureInfo.CurrentUICulture = new("zh-CN");
            task.RefreshTime(now);
            Assert.Equal("还剩 20 分钟", task.TimeText);
            task.RefreshTime(now.AddMinutes(21));
            Assert.True(task.IsOverdue);
            Assert.Equal("已逾期 1 分钟", task.TimeText);
            System.Globalization.CultureInfo.CurrentUICulture = new("en-US");
            task.RefreshTime(now);
            Assert.Equal("Remaining: 20 min", task.TimeText);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = previous; }
    }
    [Fact]
    public void DateOnlyShowsTodayUntilEndOfDay()
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new("zh-CN");
            var task = Task(); task.SetDate(new(2026, 10, 2));
            task.RefreshTime(DateTimeOffset.Parse("2026-10-02T23:59:59Z"), TimeZoneInfo.Utc);
            Assert.Equal("今天到期", task.TimeText); Assert.False(task.IsOverdue);
            task.RefreshTime(DateTimeOffset.Parse("2026-10-03T00:00:00Z"), TimeZoneInfo.Utc);
            Assert.True(task.IsOverdue); Assert.Equal("已到期", task.TimeText);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = previous; }
    }
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void InvalidCountdownDoesNotReplaceExistingTime(int minutes)
    {
        var task = Task(); var now = DateTimeOffset.UtcNow; task.SetCountdown(20, now);
        Assert.Throws<ArgumentOutOfRangeException>(() => task.SetCountdown(minutes, now));
        Assert.Equal(now.AddMinutes(20), task.Deadline);
    }
    [Fact]
    public void TextChangeOnlyTriggersSaveAndDoesNotTriggerScheduleRefresh()
    {
        var today = new TodayViewModel([new() { Text = "initial" }]);
        var saves = 0;
        var scheduleRefreshes = 0;
        today.SaveRequested += () => saves++;
        today.ScheduleRefreshRequested += () => scheduleRefreshes++;

        today.Edit(today.Memos[0]);
        today.Memos[0].Text = "updated";
        today.Memos[0].FinishEdit();
        Assert.Equal(1, saves);
        Assert.Equal(0, scheduleRefreshes);

        today.Memos[0].SetArchived(true);
        Assert.Equal(2, saves);
        Assert.Equal(1, scheduleRefreshes);
    }
    private static MemoViewModel Task() => new(new Memo { Text = "task" }, () => { }, _ => { }, _ => { });
}
