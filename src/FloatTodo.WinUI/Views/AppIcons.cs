namespace FloatTodo.WinUI.Views;

// Segoe Fluent Icons on Windows 11; SymbolThemeFontFamily supplies the system
// fallback on Windows 10. Keep glyph choices shared by buttons and their menus.
public static class AppIcons
{
    public const string Add = "\uE710";
    public const string ChevronDown = "\uE70D";
    public const string More = "\uE712";
    public const string Close = "\uE8BB";
    public const string Settings = "\uE713";
    public const string Pin = "\uE718";
    public const string Pinned = "\uE840";
    public const string Preview = "\uE890";
    public const string Back = "\uE72B";
    public const string Download = "\uE896";
    public const string Document = "\uE8A5";
    public const string Folder = "\uE8B7";
    public const string Display = "\uE7F4";
    public const string UpdateRestore = "\uE777";
    public const string Checklist = "\uE9D5";
    public const string Title = "\uE8E9";
    public const string Reorder = "\uE8CB";
    public const string DragHandle = "\uE784";
    public const string Delete = "\uE74D";
    public const string MoveUp = "\uE74A";
    public const string MoveDown = "\uE74B";
    public const string Archive = "\uE7B8"; // Package: a box representing the archive action.
    public const string Done = "\uE8FB"; // Accept: the full-size checkmark, rather than the smaller CheckMark glyph.
    public const string Save = "\uE74E";
    public const string Clock = "\uE823";
    public const string Copy = "\uE8C8";

    public static string ConvertTarget(bool isChecklist) => isChecklist ? Document : Checklist;

    public static FontIcon CreateArchiveAction(bool isArchived) => Create(isArchived ? Back : Archive);

    public static FontIcon Create(string glyph, double size = 16) => new()
    {
        Glyph = glyph,
        Style = (Style)Application.Current.Resources["AppIconStyle"],
        FontSize = size
    };
}
