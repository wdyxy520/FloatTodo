using System.Text.Json;
using FloatTodo.Core.Models;

namespace FloatTodo.Core.Services;

/// <summary>Independent tasks; old documents are backed up before the first upgrade write.</summary>
public sealed class MemoService
{
    private readonly string _path;
    private List<Memo> _memos = [];
    public string FilePath => Path.GetFullPath(_path);
    public static string ExportJson(IEnumerable<Memo> memos) =>
        JsonSerializer.Serialize(new Document { Memos = memos.ToList() }, Options);

    public static string ExportMarkdown(IEnumerable<Memo> memos, string activeHeading, string archiveHeading)
    {
        var lines = new System.Text.StringBuilder("# FloatTodo\n");
        var items = memos.OrderBy(m => m.Order).ToList();
        foreach (var archived in new[] { false, true })
        {
            lines.Append("\n## ").AppendLine(archived ? archiveHeading : activeHeading);
            foreach (var item in items.Where(m => m.IsArchived == archived))
            {
                lines.Append(archived ? "- [x] " : "- [ ] ").Append(item.Text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\n  "));
                var date = item.DueAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm zzz") ?? item.DueDate?.ToString("yyyy-MM-dd");
                if (date is not null) lines.Append(" (").Append(date).Append(')');
                lines.AppendLine();
            }
        }
        return lines.ToString();
    }

    public static bool HasSameContent(Memo a, Memo b) => a.Text == b.Text && a.IsArchived == b.IsArchived
        && a.DueAt == b.DueAt && a.DueDate == b.DueDate && a.CountdownMinutes == b.CountdownMinutes
        && a.ArchivedAt == b.ArchivedAt && a.IsFocus == b.IsFocus && a.ReminderSent == b.ReminderSent && a.SnoozedUntil == b.SnoozedUntil;

    public bool NeedsUpgrade { get; private set; }
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public sealed class Document
    {
        public int Version { get; set; } = 3;
        public List<Memo> Memos { get; set; } = [];
    }

    public MemoService(string? path = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FloatTodo", "todos.json");
        if (!File.Exists(_path)) return;
        var json = File.ReadAllText(_path);
        using var parsed = JsonDocument.Parse(json);
        if (parsed.RootElement.ValueKind == JsonValueKind.Object && parsed.RootElement.EnumerateObject().Any(p => p.Name.Equals("Memos", StringComparison.OrdinalIgnoreCase)))
        {
            // Documents without an explicit version belonged to the memo format.
            var doc = JsonSerializer.Deserialize<Document>(json, Options) ?? throw new InvalidDataException("记事文件无效。");
            if (doc.Version is not (2 or 3)) throw new InvalidDataException("不支持此记事文件版本。");
            _memos = doc.Memos;
            Validate(_memos);
            NeedsUpgrade = doc.Version == 2 || _memos.Any(m => m.IsChecklist || m.Title.Length > 0);
        }
        else
        {
            var old = new TodoService(_path);
            _memos = old.GetItems().Select(i => new Memo
            {
                Id = i.Id, CreatedAt = i.CreatedAt, Text = i.Text, IsCompleted = i.IsCompleted
            }).Concat(old.GetNotes().Select(n => new Memo { Id = n.Id, CreatedAt = n.CreatedAt, Text = n.Text })).ToList();
            NeedsUpgrade = true;
        }
        if (NeedsUpgrade) _memos = MemoMigration.Flatten(_memos);
        NeedsUpgrade |= NormalizeArchiveState(_memos);
        Validate(_memos);
    }

    public List<Memo> GetMemos() => JsonSerializer.Deserialize<List<Memo>>(JsonSerializer.Serialize(_memos, Options), Options)!;

    public void Save(IEnumerable<Memo> memos)
    {
        var next = memos.ToList();
        Validate(next);
        if (next.Any(m => m.IsChecklist || m.Title.Length > 0)) next = MemoMigration.Flatten(next);
        NormalizeArchiveState(next);
        Validate(next);
        var json = ExportJson(next);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temporary = _path + ".tmp";
        try
        {
            if (NeedsUpgrade) File.Copy(_path, _path + ".pre-tasks-" + Guid.NewGuid().ToString("N") + ".bak");
            File.WriteAllText(temporary, json);
            File.Move(temporary, _path, overwrite: true);
            _memos = JsonSerializer.Deserialize<Document>(json, Options)!.Memos;
            NeedsUpgrade = false;
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool NormalizeArchiveState(IEnumerable<Memo> memos)
    {
        var changed = false;
        foreach (var memo in memos)
        {
            changed |= memo.IsCompleted != memo.IsArchived;
            memo.IsCompleted = memo.IsArchived = memo.IsCompleted || memo.IsArchived;
        }
        return changed;
    }

    private static void Validate(List<Memo>? memos)
    {
        if (memos is null || memos.Any(m => m is null || m.Id == Guid.Empty || m.Text is null || m.Title is null || m.Items is null) ||
            memos.Select(m => m.Id).Distinct().Count() != memos.Count)
            throw new InvalidDataException("记事包含无效或重复记录。");
        foreach (var memo in memos)
        {
            if (memo.Items.Any(i => i is null || i.Id == Guid.Empty || i.Text is null) || memo.Items.Select(i => i.Id).Distinct().Count() != memo.Items.Count)
                throw new InvalidDataException("清单包含无效或重复项目。");
            if (memo.SnoozedUntil is not null && memo.DueAt is null && memo.DueDate is null ||
                memo.DueAt is not null && memo.DueDate is not null || memo.DueDate == DateOnly.MaxValue ||
                memo.CountdownMinutes is { } minutes && (minutes <= 0 || memo.DueAt is null))
                throw new InvalidDataException("事项时间无效。");
        }
    }
}
