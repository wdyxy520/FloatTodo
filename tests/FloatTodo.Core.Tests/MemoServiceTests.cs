using System.Text.Json;
using FloatTodo.Core.Models;
using FloatTodo.Core.Services;
using Xunit;

namespace FloatTodo.Core.Tests;

public sealed class MemoServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FloatTodoTests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "todos.json");
    [Fact]
    public void LegacyMigrationPreservesIdentityCompletionAndBacksUpBeforeWrite()
    {
        var legacy = new TodoService(FilePath);
        legacy.Add("带电脑");
        var id = legacy.GetItems()[0].Id;
        legacy.SetCompleted(id, true);
        legacy.AddNote("集合地点\n公司门口");
        var original = File.ReadAllText(FilePath);
        var service = new MemoService(FilePath);
        var memos = service.GetMemos();
        Assert.Equal(2, memos.Count);
        Assert.Equal(id, memos[0].Id);
        Assert.True(memos[0].IsCompleted);
        Assert.False(memos[0].IsChecklist);
        Assert.Equal("集合地点\n公司门口", memos[1].Text);
        Assert.Equal(original, File.ReadAllText(FilePath));
        service.Save(memos);
        Assert.Equal(original, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "*.bak"))));
        Assert.Equal(id, new MemoService(FilePath).GetMemos()[0].Id);
        Assert.False(new MemoService(FilePath).NeedsUpgrade);
        service.Save(memos);
        Assert.Single(Directory.GetFiles(_dir, "*.bak"));
    }
    [Fact]
    public void LegacyArrayIsMigrated()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new[] { new TodoItem { Text = "旧版", IsCompleted = true } }));
        var memo = Assert.Single(new MemoService(FilePath).GetMemos());
        Assert.True(memo.IsCompleted); Assert.Equal("旧版", memo.Text);
    }
    [Fact]
    public void VersionTwoChecklistSplitsAndPreservesTitleStateAndIds()
    {
        var original = new Memo { Title = "出行", IsChecklist = true, Items = [
            new() { Text = "电脑", Order = 0, IsCompleted = true },
            new() { Text = " \t　", Order = 1 }, new() { Text = "充电器", Order = 2 }
        ] };
        Directory.CreateDirectory(_dir);
        var oldJson = JsonSerializer.Serialize(new MemoService.Document { Version = 2, Memos = [original, new() { Title = "地点", Text = "公司\n楼下" }] });
        File.WriteAllText(FilePath, oldJson);
        var service = new MemoService(FilePath);
        var tasks = service.GetMemos();
        Assert.True(service.NeedsUpgrade);
        Assert.Equal(["出行\n电脑", "出行\n充电器", "地点\n公司\n楼下"], tasks.Select(m => m.Text));
        Assert.Equal(original.Id, tasks[0].Id);
        Assert.Equal(original.Items[2].Id, tasks[1].Id);
        Assert.True(tasks[0].IsCompleted); Assert.False(tasks[1].IsCompleted);
        Assert.All(tasks, t => { Assert.False(t.IsChecklist); Assert.Empty(t.Items); Assert.Empty(t.Title); });
        Assert.Equal(oldJson, File.ReadAllText(FilePath));
        service.Save(tasks);
        Assert.Equal(oldJson, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "*.bak"))));
        Assert.Equal(3, JsonDocument.Parse(File.ReadAllText(FilePath)).RootElement.GetProperty("Version").GetInt32());
        Assert.Equal(tasks.Select(t => t.Id), new MemoService(FilePath).GetMemos().Select(t => t.Id));
    }
    [Fact]
    public void EmptyChecklistWithTitleAndHiddenBodyPreservesItsContent()
    {
        var tasks = MemoMigration.Flatten([new Memo { Title = "title", Text = "context", IsChecklist = true, Items = [new() { Text = " " }] }]);
        Assert.Equal("title\ncontext", Assert.Single(tasks).Text);
    }
    [Fact]
    public void MigrationDoesNotModifyOriginalModelAndKeepsBlankLines()
    {
        var original = new Memo { Title = "title", Text = "a\n\nb" };
        var tasks = MemoMigration.Flatten([original]);
        Assert.Equal("title\na\n\nb", Assert.Single(tasks).Text);
        Assert.Equal("title", original.Title);
        Assert.Equal("a\n\nb", original.Text);
    }
    [Fact]
    public void CollidingChildIdsDoNotLoseTasks()
    {
        var id = Guid.NewGuid();
        var tasks = MemoMigration.Flatten([
            new() { IsChecklist = true, Items = [new() { Text = "a" }, new() { Id = id, Text = "b", Order = 1 }] },
            new() { Id = id, Text = "c" }
        ]);
        Assert.Equal(3, tasks.Count);
        Assert.Equal(3, tasks.Select(t => t.Id).Distinct().Count());
        Assert.Equal(id, tasks.Single(t => t.Text == "c").Id);
    }
    [Fact]
    public void SchedulesAndReminderDeliveryRoundTrip()
    {
        var service = new MemoService(FilePath);
        var instant = DateTimeOffset.Parse("2026-10-02T12:20:00+08:00");
        service.Save([
            new() { Text = "countdown", DueAt = instant, CountdownMinutes = 20, ReminderSent = true },
            new() { Text = "day", DueDate = new(2026, 10, 3), Order = 1, IsCompleted = true }
        ]);
        var tasks = new MemoService(FilePath).GetMemos();
        Assert.Equal(instant, tasks[0].DueAt); Assert.Equal(20, tasks[0].CountdownMinutes); Assert.True(tasks[0].ReminderSent);
        Assert.Equal(new DateOnly(2026, 10, 3), tasks[1].DueDate); Assert.True(tasks[1].IsCompleted);
    }
    [Fact]
    public void DateOnlyDeadlineUsesNextLocalMidnight()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("TestUTC8", TimeSpan.FromHours(8), "TestUTC8", "TestUTC8");
        var deadline = MemoSchedule.Deadline(new Memo { DueDate = new(2026, 10, 2) }, zone);
        Assert.Equal(DateTimeOffset.Parse("2026-10-02T16:00:00Z"), deadline);
    }
    [Fact]
    public void DateOnlyDeadlineAccountsForDaylightSavingInsteadOfAdding24Hours()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday);
        var end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new(2026, 1, 1), new(2026, 12, 31), TimeSpan.FromHours(1), start, end);
        var zone = TimeZoneInfo.CreateCustomTimeZone("TestDST", TimeSpan.FromHours(-5), "TestDST", "Standard", "Daylight", [rule]);
        Assert.Equal(DateTimeOffset.Parse("2026-03-09T04:00:00Z"), MemoSchedule.Deadline(new Memo { DueDate = new(2026, 3, 8) }, zone));
        Assert.Equal(DateTimeOffset.Parse("2026-11-02T05:00:00Z"), MemoSchedule.Deadline(new Memo { DueDate = new(2026, 11, 1) }, zone));
    }
    [Fact]
    public void FailedSaveLeavesDiskAndSnapshotUntouched()
    {
        var service = new MemoService(FilePath); service.Save([new() { Text = "Saved" }]);
        var draft = service.GetMemos(); draft[0].Text = "Unsaved";
        Directory.CreateDirectory(FilePath + ".tmp");
        var error = Record.Exception(() => service.Save(draft));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Equal("Saved", service.GetMemos()[0].Text);
        Assert.Equal("Saved", new MemoService(FilePath).GetMemos()[0].Text);
    }
    [Fact]
    public void InvalidDocumentIsRejectedWithoutOverwriting()
    {
        Directory.CreateDirectory(_dir);
        const string invalid = "{\"Version\":2,\"Memos\":null}";
        File.WriteAllText(FilePath, invalid);
        Assert.Throws<InvalidDataException>(() => new MemoService(FilePath));
        Assert.Equal(invalid, File.ReadAllText(FilePath));
    }
    [Fact]
    public void InvalidScheduleIsRejectedBeforeWrite()
    {
        var service = new MemoService(FilePath); service.Save([new() { Text = "saved" }]);
        var original = File.ReadAllText(FilePath);
        Assert.Throws<InvalidDataException>(() => service.Save([new() { Text = "invalid", DueAt = DateTimeOffset.UtcNow, DueDate = new(2026, 10, 2) }]));
        Assert.Equal(original, File.ReadAllText(FilePath));
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
}
