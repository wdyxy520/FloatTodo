using FloatTodo.WinUI.Views;
using Xunit;

namespace FloatTodo.Core.Tests;

public class ChecklistNavigationTests
{
    private static readonly CaretStop[] WrappedText =
    [
        new(0, 0, 0), new(1, 10, 0), new(2, 20, 0),
        new(3, 0, 20), new(4, 10, 20),
        new(5, 0, 40), new(6, 10, 40), new(7, 20, 40)
    ];

    [Fact]
    public void WrappedTextMovesToAdjacentDisplayLineBeforeLeavingItem()
    {
        Assert.Equal(4, ChecklistNavigation.FindAdjacentLine(WrappedText, 0, 20, 1));
        Assert.Equal(7, ChecklistNavigation.FindAdjacentLine(WrappedText, 20, 20, 1));
        Assert.Equal(2, ChecklistNavigation.FindAdjacentLine(WrappedText, 20, 20, -1));
        Assert.Null(ChecklistNavigation.FindAdjacentLine(WrappedText, 0, 20, -1));
        Assert.Null(ChecklistNavigation.FindAdjacentLine(WrappedText, 40, 20, 1));
    }

    [Fact]
    public void CrossingItemsUsesFirstLineGoingDownAndLastLineGoingUp()
    {
        Assert.Equal(2, ChecklistNavigation.FindEdgeLine(WrappedText, 20, 1));
        Assert.Equal(7, ChecklistNavigation.FindEdgeLine(WrappedText, 20, -1));
    }

    [Fact]
    public void EmptyItemStillHasAValidCaretDestination()
    {
        CaretStop[] empty = [new(0, 0, 0)];
        Assert.Null(ChecklistNavigation.FindAdjacentLine(empty, 0, 30, 1));
        Assert.Equal(0, ChecklistNavigation.FindEdgeLine(empty, 30, -1));
        Assert.Equal([0], ChecklistNavigation.GetCaretIndices(""));
    }

    [Fact]
    public void CaretDestinationsDoNotSplitEmojiOrCombiningCharacters()
    {
        Assert.Equal([0, 1, 3, 5, 10, 11], ChecklistNavigation.GetCaretIndices("A😀e\u0301👩‍💻中"));
        Assert.Equal(1, ChecklistNavigation.ClampCaretIndex("A😀e\u0301👩‍💻中", 2));
        Assert.Equal(5, ChecklistNavigation.ClampCaretIndex("A😀e\u0301👩‍💻中", 8));
        Assert.Equal(11, ChecklistNavigation.ClampCaretIndex("A😀e\u0301👩‍💻中", 99));
    }

    [Fact]
    public void NavigationUsesPhysicalXForMixedDirectionText()
    {
        CaretStop[] rtl = [new(0, 30, 0), new(1, 20, 0), new(2, 10, 0), new(3, 0, 0)];
        Assert.Equal(2, ChecklistNavigation.FindEdgeLine(rtl, 11, 1));
    }
}
