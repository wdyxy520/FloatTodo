using FloatTodo.Core.Models;

namespace FloatTodo.Core.Services;

public static class MemoMigration
{
    public static List<Memo> Flatten(IEnumerable<Memo> memos)
    {
        var result = new List<Memo>();
        var ids = new HashSet<Guid>();
        var input = memos.ToArray();
        var reserved = input.Select(m => m.Id).ToHashSet();
        foreach (var memo in input)
        {
            if (!memo.IsChecklist)
            {
                Add(memo.Id, Join(memo.Title, memo.Text), memo.IsCompleted, memo);
                continue;
            }

            var items = memo.Items.Where(i => !string.IsNullOrWhiteSpace(i.Text)).OrderBy(i => i.Order).ToArray();
            if (items.Length == 0)
            {
                var text = Join(memo.Title, memo.Text);
                if (!string.IsNullOrWhiteSpace(text)) Add(memo.Id, text, memo.IsCompleted, memo);
            }
            for (var i = 0; i < items.Length; i++)
                Add(i == 0 ? memo.Id : items[i].Id, Join(memo.Title, memo.Text, items[i].Text), items[i].IsCompleted, memo);
        }
        return result;

        void Add(Guid id, string text, bool completed, Memo source)
        {
            while (reserved.Contains(id) && id != source.Id) id = Guid.NewGuid();
            while (!ids.Add(id)) id = Guid.NewGuid();
            result.Add(new Memo
            {
                Id = id, CreatedAt = source.CreatedAt, Order = result.Count, Text = text,
                IsCompleted = completed || source.IsArchived, IsArchived = completed || source.IsArchived,
                DueAt = source.DueAt, DueDate = source.DueDate, ArchivedAt = source.ArchivedAt,
                SnoozedUntil = source.SnoozedUntil, ReminderToken = source.ReminderToken, IsFocus = id == source.Id && source.IsFocus,
                CountdownMinutes = source.CountdownMinutes, ReminderSent = source.ReminderSent
            });
        }
    }

    private static string Join(params string[] parts) => string.Join("\n", parts.Where(p => p.Length > 0));
}
