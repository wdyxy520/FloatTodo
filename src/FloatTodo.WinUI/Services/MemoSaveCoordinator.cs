using FloatTodo.Core.Services;
using FloatTodo.ViewModels;
using Microsoft.UI.Dispatching;
namespace FloatTodo.WinUI.Services;

public sealed class MemoSaveCoordinator
{
    private readonly MemoService _storage;
    private readonly TodayViewModel _viewModel;
    private readonly DispatcherQueueTimer _timer;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private long _revision, _saved;
    public MemoSaveCoordinator(MemoService storage, TodayViewModel viewModel, DispatcherQueue dispatcher)
    {
        _storage = storage; _viewModel = viewModel;
        _revision = storage.NeedsUpgrade ? 1 : 0;
        _timer = dispatcher.CreateTimer(); _timer.Interval = TimeSpan.FromMilliseconds(450); _timer.IsRepeating = false;
        _timer.Tick += async (_, _) => await FlushAsync();
        viewModel.SaveRequested += () => { viewModel.SavedToDisk = false; _revision++; _timer.Stop(); _timer.Start(); };
        if (_revision != 0) _timer.Start();
    }
    public async Task<bool> FlushAsync()
    {
        _timer.Stop();
        await _writeGate.WaitAsync();
        try
        {
            while (_saved != _revision)
            {
                var revision = _revision;
                var snapshot = _viewModel.Snapshot();
                await Task.Run(() => _storage.Save(snapshot));
                _saved = revision;
            }
            _viewModel.SavedToDisk = _saved > 0;
            _viewModel.SaveErrorMessage = "";
            return true;
        }
        catch (Exception e) { _viewModel.SaveErrorMessage = Shell.Loc.Get("SaveFailed") + e.Message; return false; }
        finally { _writeGate.Release(); }
    }

}
