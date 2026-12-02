using FloatTodo.Core.Models;
using FloatTodo.Core.Services;
using FloatTodo.WinUI.Shell;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using Windows.System;

namespace FloatTodo.WinUI.Views;

public sealed partial class SettingsPage
{
    internal void FocusShortcut()
    {
        ShortcutBox.StartBringIntoView();
        ShortcutBox.Focus(FocusState.Programmatic);
        ShortcutBox.SelectAll();
    }

    private void ShortcutKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) { ApplyShortcut(sender, e); e.Handled = true; }
    }
    private void ApplyShortcut(object sender, RoutedEventArgs e)
    {
        if (!ShortcutChord.TryParse(ShortcutBox.Text, out var chord)) ShortcutStatus.Text = Loc.Get("ShortcutFormat");
        else if (App.CurrentWindow?.SetShortcut(chord) == true)
        {
            ShortcutBox.Text = chord.ToString();
            ShortcutStatus.Text = Loc.Get("ShortcutAvailable");
        }
        else ShortcutStatus.Text = _main?.Today.ShortcutUnavailable == false
            ? Loc.Format("ShortcutRetained", _main.Settings.GlobalShortcut) : Loc.Get("ShortcutInUse");
    }
    private void ShortcutBehaviorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _main is null || ShortcutBehavior.SelectedIndex < 0) return;
        _main.Settings.ShortcutStartsCapture = ShortcutBehavior.SelectedIndex == 1;
        App.CurrentWindow?.SaveSettings();
    }

    private void DataMessage(string message)
    {
        DataStatus.Text = message;
        DataStatus.Visibility = Visibility.Visible;
    }

    private async void ExportData(object sender, RoutedEventArgs e)
    {
        if (_main is null || App.CurrentWindow is not { IsDialogOpen: false } window || sender is not Button { Tag: string format }) return;
        _main.IsDialogOpen = true;
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = $"FloatTodo-{DateTime.Now:yyyy-MM-dd}", SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeChoices.Add(format == "md" ? "Markdown" : "JSON", ["." + format]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
            if (await picker.PickSaveFileAsync() is not { } file) return;
            var path = Path.GetFullPath(file.Path);
            var dir = Path.GetDirectoryName(window.MemoPath)!;
            var protectedPaths = new[] { window.MemoPath, window.MemoPath + ".tmp", Path.Combine(dir, "settings.json"), Path.Combine(dir, "settings.json.tmp") };
            if (protectedPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) { DataMessage(Loc.Get("ChooseBackupPath")); return; }
            var snapshot = _main.Today.Snapshot();
            var notesTitle = Loc.Get("TaskCurrentView");
            var archiveTitle = Loc.Get("TaskArchiveView");
            await Task.Run(() =>
            {
                var content = format == "md" ? MemoService.ExportMarkdown(snapshot, notesTitle, archiveTitle) : MemoService.ExportJson(snapshot);
                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.WriteAllText(temp, content); File.Move(temp, path, overwrite: true); }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            });
            DataMessage(Loc.Format("ExportedTo", path));
        }
        catch (Exception ex) { DataMessage(Loc.Format("DataError", ex.Message)); }
        finally { _main.IsDialogOpen = false; }
    }

    private async void RestoreData(object sender, RoutedEventArgs e)
    {
        if (_main is null || App.CurrentWindow is not { IsDialogOpen: false } window) return;
        _main.IsDialogOpen = true;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".json");
            picker.FileTypeFilter.Add(".bak");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
            if (await picker.PickSingleFileAsync() is not { } file) return;
            var imported = await Task.Run(() => new MemoService(file.Path).GetMemos());
            var existing = _main.Today.Snapshot().ToDictionary(m => m.Id);
            var duplicates = imported.Count(m => existing.ContainsKey(m.Id));
            var conflicts = imported.Count(m => existing.TryGetValue(m.Id, out var found) && !MemoService.HasSameContent(m, found));
            var summary = Loc.Format("RestoreSummary", imported.Count, imported.Count - duplicates, duplicates - conflicts, conflicts, window.MemoPath);
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = Loc.Get("RestoreTitle"), Content = summary,
                PrimaryButtonText = Loc.Get("RestoreMerge"), IsPrimaryButtonEnabled = imported.Count > duplicates,
                CloseButtonText = Loc.Get("BtnCancel"), DefaultButton = ContentDialogButton.Close
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
            var count = _main.Today.MergeBackup(imported);
            if (await window.RetrySaveAsync()) DataMessage(Loc.Format("RestoredCount", count));
            else DataMessage(_main.Today.SaveErrorMessage);
        }
        catch (Exception ex) { DataMessage(Loc.Format("DataError", ex.Message)); }
        finally { _main.IsDialogOpen = false; }
    }
}
